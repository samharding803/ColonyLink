'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const path = require('node:path');
const fs = require('node:fs');
const os = require('node:os');

// Run the real polling loop against a finite, in-memory game. Never start an AI CLI.
test('local answers bypass the model, preserve alerts and reach the next follow-up', async t => {
  const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'colony-test-'));
  t.after(() => fs.rmSync(folder, { recursive: true, force: true }));
  const replies = [], calls = [];
  const questions = [
    { messages: ['Would potatoes block a wind turbine?'] },
    { messages: ['/food'], trouble: ['Fire!'] },
    { messages: ['/power'] },
    { messages: ['Why?'] },
    { messages: ['Can I build a cooler?'] },
    { messages: ['Harvest berries near Peter'] }
  ];
  const finished = Promise.withResolvers();
  const ok = result => JSON.stringify({ ok: true, result });
  const send = async req => {
    switch (req.cmd) {
      case 'listen':
        if (!questions.length) {
          finished.resolve();
          return new Promise(() => {});
        }
        return ok({ colony: 'test', to: 'ChatGPT', now: 'test map', ...questions.shift() });
      case 'help': return ok({});
      case 'usage-report': return ok({});
      case 'say': replies.push(req.args.text); return ok({});
      case 'food': return ok({ days: 3, eatenADay: { people: 2 } });
      case 'power': throw Error('offline');
      case 'ready': return ok({ ready: false, missing: ['steel'], parts: ['Cooler'], skillNeeded: 5 });
      default: throw Error('Unexpected command');
    }
  };
  const ask = async (q, state) => {
    calls.push(q);
    state.used = { calls: 1 };
    return 'model reply';
  };
  require.cache[require.resolve('../Tools/server/link')] = { loaded: true, exports: { folder, send } };
  require.cache[require.resolve('../Tools/helper/assistants')] = { loaded: true, exports: { codex: { ask } } };
  require('../Tools/helper/chat');
  await finished.promise;
  assert.equal(replies.length, 6);
  assert.equal(calls.length, 3);
  assert.match(replies[0], /^Local: No/);
  assert.match(replies[1], /3 days.*\nFire!/);
  assert.match(replies[2], /No complete report/);
  assert.match(calls[0], /potatoes/);
  assert.match(calls[1], /steel/);
  assert.doesNotMatch(calls[1], /potatoes/);
  assert.match(calls[2], /Harvest berries/);
  const usage = JSON.parse(fs.readFileSync(path.join(folder, 'chat', 'usage.json'), 'utf8'));
  assert.deepEqual(usage.map(x => x.calls), [0,0,0,1,1,1]);
});
