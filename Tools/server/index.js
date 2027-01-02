#!/usr/bin/env node
// Colony Link connector: an MCP server over standard input and output. Works with Claude and with ChatGPT/Codex.
'use strict';
const readline = require('readline');
const { tools, run } = require('./tools');
const { record } = require('./metrics');

const VERSION = '1.10.4';
const KNOWN = ['2025-06-18', '2025-03-26', '2024-11-05'];
const reply = (id, result) => process.stdout.write(JSON.stringify({ jsonrpc: '2.0', id, result }) + '\n');
const fail = (id, code, message) => process.stdout.write(JSON.stringify({ jsonrpc: '2.0', id, error: { code, message } }) + '\n');

async function callTool(id, params) {
  const tool = params && Object.prototype.hasOwnProperty.call(run, params.name) ? run[params.name] : null;
  if (!tool) return fail(id, -32602, 'No such tool.');
  try {
    const text = await tool(params.arguments || {});
    record(process.env.COLONYLINK_METRICS, params.name, params.arguments, text);
    if (text && text.image) return reply(id, { content: [{ type: 'image', ...text.image }] });
    let bad = false;
    try { bad = JSON.parse(text).ok === false; } catch { /* plain text */ }
    reply(id, { content: [{ type: 'text', text }], isError: bad });
  } catch (e) {
    record(process.env.COLONYLINK_METRICS, params.name, params.arguments, null, e);
    reply(id, { content: [{ type: 'text', text: e.message }], isError: true });
  }
}

let open = 0, ended = false;
const maybeExit = () => { if (ended && open === 0) process.exit(0); };

readline.createInterface({ input: process.stdin }).on('line', async (line) => {
  if (!line.trim()) return;
  let m;
  try { m = JSON.parse(line); } catch { return fail(null, -32700, 'Not JSON.'); }
  if (m.id === undefined) return; // a notification
  open++;
  switch (m.method) {
    case 'initialize': {
      const asked = m.params && m.params.protocolVersion;
      reply(m.id, { protocolVersion: KNOWN.includes(asked) ? asked : KNOWN[0], capabilities: { tools: {} }, serverInfo: { name: 'colony-link', version: VERSION } });
      break;
    }
    case 'ping': reply(m.id, {}); break;
    case 'tools/list': reply(m.id, { tools }); break;
    case 'tools/call': await callTool(m.id, m.params); break;
    default: fail(m.id, -32601, 'Not supported.');
  }
  open--;
  maybeExit();
}).on('close', () => { ended = true; maybeExit(); });
