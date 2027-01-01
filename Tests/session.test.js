'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const path = require('node:path');
const fs = require('node:fs');
const os = require('node:os');
const { commands } = require('../Tools/helper/intent');
const { commands: shortcuts } = require('../Tools/helper/reports');

test('all prefetched signatures and shortcut names exist in the C# registry', () => {
  const root = path.resolve(__dirname, '../Source');
  const defs = new Set();
  for (const f of fs.readdirSync(root, { recursive: true }).filter(f => f.endsWith('.cs'))) {
    for (const [, cmd] of fs.readFileSync(path.join(root, f), 'utf8').matchAll(/\[Command\("([^"]+)"/g)) {
      assert.ok(!defs.has(cmd), 'duplicate ' + cmd);
      defs.add(cmd);
    }
  }
  for (const cmd of [...commands, ...Object.values(shortcuts)]) assert.ok(defs.has(cmd), cmd);
});

test('the polling loop isolates maps, assistants and reloads and reports counts without chat text', async t => {
  const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'colony-scope-'));
  t.after(() => fs.rmSync(folder, { recursive: true, force: true }));
  const home = path.join(folder, 'chat');
  fs.mkdirSync(home);
  fs.writeFileSync(path.join(home, 'usage.json'), JSON.stringify([{ at: Date.now(), who: 'Local',
    kind: 'question', text: 'legacy-secret', seconds: 1, calls: 0 }]));
  const turns = [
    ['ping', { trouble: ['Fire visible'] }],
    ['/correct'],
    ['/usage'],
    ['alpha-private'],
    ['other assistant', { to: 'Claude' }],
    ['other map', { scope: 'A:1:2', mapId: 2 }],
    ['back here'],
    ['rewound', { tick: 1 }],
    ['also rewound', { to: 'Claude', tick: 2 }],
    ['reloaded', { scope: 'A:2:1' }],
    ['another colony', { scope: 'B:1:1', colony: 'B' }],
    ['/wrong', { scope: 'C:1:1', colony: 'C' }],
  ];
  const done = Promise.withResolvers();
  const replies = [], prompts = [], reports = [];
  const ok = result => JSON.stringify({ ok: true, result });
  let revision = 0;
  const send = async req => {
    switch (req.cmd) {
      case 'listen': {
        if (!turns.length) { done.resolve(); return new Promise(() => {}); }
        const [message, more] = turns.shift();
        return ok({ messages: [message], colony: 'A', scope: 'A:1:1', mapId: 1,
          tick: 100 + revision, revision: ++revision, to: 'ChatGPT', now: 'running', ...more });
      }
      case 'help': return ok({});
      case 'usage-report': reports.push(req.args); return ok({});
      case 'usage': return ok({ summary: reports.at(-1).lines });
      case 'say': replies.push(req); return ok({});
      default: throw Error('Unexpected read ' + req.cmd);
    }
  };
  require.cache[require.resolve('../Tools/server/link')] = { loaded: true, exports: { folder, send } };
  const metrics = require('../Tools/server/metrics');
  const ask = async (prompt, state) => {
    prompts.push({ prompt, session: state.session, scope: state.scope });
    state.session ||= 's' + prompts.length;
    state.used = { calls: 2, fresh: 111, reread: 123, out: 12 };
    metrics.record(state.metrics, 'colony_look', { cmd: 'care' }, ok({}));
    metrics.record(state.metrics, 'colony_look', { cmd: 'care' }, JSON.stringify({ ok: false }));
    metrics.record(state.metrics, 'colony_order', {}, JSON.stringify({ ok: true, receipt: { id: 'sample', state: 'submitted' } }));
    return 'reply ' + prompts.length;
  };
  require.cache[require.resolve('../Tools/helper/assistants')] = { loaded: true, exports: { codex: { ask }, claude: { ask } } };
  require('../Tools/helper/chat');
  await done.promise;
  assert.equal(replies.length, 12);
  assert.match(replies[0].args.text, /Fire visible/);
  assert.match(replies[1].args.text, /Feedback recorded/);
  assert.match(replies[2].args.text, /1 of 1 rated correct/);
  assert.match(replies.at(-1).args.text, /No question/);
  assert.match(prompts[1].prompt, /alpha-private/);
  assert.match(prompts[3].prompt, /other assistant/);
  for (const i of [2,4,5,6,7]) assert.doesNotMatch(prompts[i].prompt, /alpha-private|other assistant|ping/);
  assert.deepEqual(prompts.map(x => x.session), [undefined, undefined, undefined, 's1', undefined, undefined, undefined, undefined]);
  assert.equal(replies.at(-1).scope, 'C:1:1');
  assert.doesNotMatch(JSON.stringify(reports), /legacy-secret|alpha-private|A:1:1/);
  const usage = JSON.parse(fs.readFileSync(path.join(home, 'usage.json'), 'utf8'));
  assert.equal(usage[1].correct, true);
  assert.ok(usage.slice(1).every(x => !Object.hasOwn(x, 'text')));
  const last = usage.at(-1);
  assert.deepEqual([last.calls, last.tools, last.failures, last.repeats], [2,3,1,1]);
  assert.deepEqual(last.receipts, [{ id: 'sample', state: 'submitted' }]);
  assert.ok(!fs.readdirSync(home).some(f => f.startsWith('metrics-')));
});
