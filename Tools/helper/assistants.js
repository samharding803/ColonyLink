// How to ask each assistant app a question from a script. Both keep one ongoing chat and may only use the RimWorld connector.
'use strict';
const { spawn } = require('child_process');
const crypto = require('crypto');
const fs = require('fs');
const os = require('os');
const path = require('path');

const connector = path.join(__dirname, '..', 'server', 'index.js');
const node = process.execPath;

const missing = (command) => command === 'claude'
  ? 'Claude Code is not installed on this computer. Get it from claude.com/claude-code, then open a command window, type claude and sign in.'
  : 'Codex is not installed on this computer. Install it, then open a command window, type codex and sign in.';

/**
 * Finds a program on Windows. Programs installed with npm are small .cmd files that Node will not start safely,
 * so the script or program they point at is started directly instead.
 */
function locate(command) {
  if (process.platform !== 'win32') return { file: command, first: [] };
  // The game may have started before the program was installed, so the usual places are checked as well.
  const usual = [path.join(os.homedir(), '.local', 'bin'), path.join(process.env.APPDATA || '', 'npm')].filter(path.isAbsolute);
  for (const dir of [...(process.env.PATH || '').split(path.delimiter).filter(Boolean), ...usual]) {
    const exe = path.join(dir, command + '.exe');
    if (fs.existsSync(exe)) return { file: exe, first: [] };
    const shim = path.join(dir, command + '.cmd');
    if (!fs.existsSync(shim)) continue;
    // The file also names a node.exe that may sit beside it, which is not the program itself.
    const full = [...fs.readFileSync(shim, 'utf8').matchAll(/"%(?:~dp0|dp0%)\\?([^"%]+\.(?:js|mjs|cjs|exe))"/gi)]
      .map((m) => path.join(dir, m[1])).find((p) => !/^node\.exe$/i.test(path.basename(p)) && fs.existsSync(p));
    if (!full) continue;
    return /\.exe$/i.test(full) ? { file: full, first: [] } : { file: node, first: [full] };
  }
  throw new Error(missing(command));
}

/** Runs a program with the question on its input, never on the command line, and returns what it printed. */
function ask(command, args, question, cwd, minutes = 10) {
  return new Promise((resolve, reject) => {
    const { file, first } = locate(command);
    const child = spawn(file, [...first, ...args], { cwd, windowsHide: true, env: { ...process.env } });
    const out = [], err = [];
    const timer = setTimeout(() => child.kill(), minutes * 60000);
    child.stdout.on('data', (d) => out.push(d));
    child.stderr.on('data', (d) => err.push(d));
    child.on('error', (e) => { clearTimeout(timer); reject(e.code === 'ENOENT' ? new Error(missing(command)) : e); });
    child.on('close', (code) => { clearTimeout(timer); resolve({ code, out: Buffer.concat(out).toString('utf8'), err: Buffer.concat(err).toString('utf8') }); });
    child.stdin.on('error', () => {});
    child.stdin.end(question);
  });
}

function connectorEnv(state, onlyLook) {
  const env = {};
  if (onlyLook) env.COLONYLINK_ONLY_LOOK = '1';
  if (state.scope) env.COLONYLINK_SCOPE = state.scope;
  if (state.catalog) env.COLONYLINK_COMMANDS = state.catalog;
  if (state.metrics) env.COLONYLINK_METRICS = state.metrics;
  return env;
}

const claude = {
  name: 'Claude', command: 'claude',
  // onlyLook: a turn the player did not ask for, where the connector refuses every order.
  async ask(question, state, folder, rules, onlyLook) {
    const config = path.join(folder, 'mcp.json');
    fs.writeFileSync(config, JSON.stringify({ mcpServers: { colony: { command: node, args: [connector], env: connectorEnv(state, onlyLook) } } }));
    const rulesFile = path.join(folder, 'rules.txt');
    fs.writeFileSync(rulesFile, rules);
    // --tools "" takes away every built-in tool, so it cannot touch files or run programs.
    const args = ['-p', '--output-format', 'json', '--tools', '', '--strict-mcp-config', '--mcp-config', config, '--allowedTools', 'mcp__colony', '--append-system-prompt-file', rulesFile];
    if (state.session) args.push('--resume', state.session);
    const r = await ask(this.command, args, question, folder);
    let j;
    try { j = JSON.parse(r.out); } catch { throw new Error((r.err || r.out || 'Claude gave no answer.').trim().slice(0, 400)); }
    if (j.session_id) state.session = j.session_id;
    // The usage covers every step of the turn, so one step of it is about how long the chat is now.
    const u = j.usage || {};
    state.size = Math.round(((u.input_tokens || 0) + (u.cache_read_input_tokens || 0) + (u.cache_creation_input_tokens || 0)) / Math.max(1, j.num_turns || 1));
    state.used = { calls: j.num_turns || 1, fresh: (u.input_tokens || 0) + (u.cache_creation_input_tokens || 0), reread: u.cache_read_input_tokens || 0, out: u.output_tokens || 0 };
    if (j.is_error) throw new Error(String(j.result || 'Claude reported a problem.').slice(0, 400));
    return j.result;
  },
};

// Codex writes each model call with its tokens into a log of its own for every chat. Only the numbers of our own chat are read.
const codexLog = {
  files: {},
  find(session) {
    if (!session || !/^[\w-]+$/.test(session)) return null;
    if (this.files[session]) return this.files[session];
    const walk = (dir, deep) => {
      let list;
      try { list = fs.readdirSync(dir, { withFileTypes: true }); } catch { return null; }
      // The newest day first.
      for (const x of list.sort((a, b) => (a.name < b.name ? 1 : -1))) {
        if (x.isDirectory() && deep < 3) { const f = walk(path.join(dir, x.name), deep + 1); if (f) return f; }
        if (x.isFile() && x.name.endsWith(session + '.jsonl')) return path.join(dir, x.name);
      }
      return null;
    };
    const file = walk(path.join(process.env.CODEX_HOME || path.join(os.homedir(), '.codex'), 'sessions'), 0);
    if (file) this.files[session] = file;
    return file;
  },
  size(session) { try { return fs.statSync(this.find(session)).size; } catch { return 0; } },
  /** What was used since the log had that size, or null when the log is not there or looks different. */
  read(session, from) {
    try {
      const file = this.find(session);
      const end = fs.statSync(file).size;
      if (end <= from) return null;
      const fd = fs.openSync(file, 'r');
      let text;
      try {
        const bytes = Buffer.alloc(end - from);
        let read = 0;
        while (read < bytes.length) {
          const n = fs.readSync(fd, bytes, read, bytes.length - read, from + read);
          if (!n) break;
          read += n;
        }
        text = bytes.toString('utf8', 0, read);
      } finally { fs.closeSync(fd); }
      const used = { calls: 0, fresh: 0, reread: 0, out: 0 };
      let size = 0, total = -1;
      for (const line of text.split('\n')) {
        if (!line.includes('"token_count"')) continue;
        let info;
        try { info = JSON.parse(line).payload.info; } catch { continue; }
        // The same numbers are written again when only the plan's limits changed.
        if (!info || !info.last_token_usage || info.total_token_usage.total_tokens === total) continue;
        total = info.total_token_usage.total_tokens;
        const u = info.last_token_usage, cached = u.cached_input_tokens || 0;
        used.calls++;
        used.fresh += (u.input_tokens || 0) - cached;
        used.reread += cached;
        used.out += u.output_tokens || 0;
        size = u.input_tokens || 0;
      }
      return used.calls ? { used, size } : null;
    } catch { return null; }
  },
};

const codex = {
  name: 'ChatGPT', command: 'codex',
  async ask(question, state, folder, rules, onlyLook) {
    // Codex gets the rules only as text, so an ongoing chat needs them again when they changed.
    const told = crypto.createHash('sha1').update(rules).digest('hex'), tell = !state.session || state.rules !== told;
    const quoted = (s) => JSON.stringify(s); // JSON strings are valid TOML strings
    // The player's own Codex settings are left out, so other connectors and wider permissions do not reach the game chat.
    // There is nobody to click an approval here, so the game's own tools are approved in advance; running programs is switched off.
    const common = ['exec', '--sandbox', 'read-only', '--ignore-user-config', '--disable', 'shell_tool', '--json', '--skip-git-repo-check',
      '-c', 'approval_policy="never"', '-c', `mcp_servers.colony.command=${quoted(node)}`, '-c', `mcp_servers.colony.args=[${quoted(connector)}]`,
      '-c', `mcp_servers.colony.env={${Object.entries(connectorEnv(state, onlyLook)).map(([k,v]) => k + '=' + quoted(v)).join(',')}}`,
      '-c', 'mcp_servers.colony.default_tools_approval_mode="approve"',
      // chat.js starts long chats fresh between answers; this keeps one very long answer in check as well.
      '-c', 'model_auto_compact_token_limit=100000'];
    const args = state.session ? [...common, 'resume', state.session, '-'] : [...common, '-'];
    const before = codexLog.size(state.session);
    const r = await ask(this.command, args, tell ? rules + '\n\n' + question : question, folder);
    if (r.code === 0) state.rules = told;
    // What was asked, looked up and answered stays in the chat; a token is about four characters. Pictures count for little.
    state.size = (Number.isFinite(state.size) ? state.size : state.session ? 30000 : 10000) + Math.round((question.length + r.out.replace(/[A-Za-z0-9+/=]{2000,}/g, '').length) / 4);
    let answer = null, problem = null, calls = 1, busy = 0;
    for (const line of r.out.split('\n')) {
      let e;
      try { e = JSON.parse(line); } catch { continue; }
      if (e.type === 'thread.started' && e.thread_id) state.session = e.thread_id;
      // Tools started together belong to one step. This count is used when Codex's own log cannot be read.
      if (e.type === 'item.started' && e.item && e.item.type === 'mcp_tool_call' && busy++ === 0) calls++;
      if (e.type === 'item.completed' && e.item && e.item.type === 'mcp_tool_call' && busy > 0) busy--;
      if (e.type === 'item.completed' && e.item && e.item.type === 'agent_message') answer = e.item.text;
      if (e.type === 'turn.failed' || e.type === 'error') problem = (e.error && e.error.message) || e.message;
    }
    const counted = codexLog.read(state.session, before);
    state.used = counted ? counted.used : { calls, guess: true };
    if (counted) state.size = counted.size; // how long the chat really is, instead of the guess above
    if (answer === null) throw new Error(String(problem || r.err || 'ChatGPT gave no answer.').trim().slice(0, 400));
    return answer;
  },
};

module.exports = { claude, codex };
