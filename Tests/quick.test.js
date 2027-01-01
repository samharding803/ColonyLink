'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const { quick } = require('../Tools/helper/quick');
const { find } = require('../Tools/server/reference');
const ask = (text, send, extra = {}) => quick({ messages: [text], now: 'map, paused', ...extra }, send);
const food = { days: 2.5, eatenADay: { people: 3, animals: 1 }, verdict: 'urgent', crops: { rice: '8 days' } };
const power = [
  { at: '1,2', making: 1500, using: 500, stored: 40, sources: ['wind turbine'], users: ['stove'], off: [] },
  { at: '8,9', making: 0, using: 200, stored: 0, users: ['cooler'], sources: [], off: ['heater'] }
];
const checkup = { worstFirst: ['food','health','defense','skills','clothes'].map((what, i) =>
  ({ what, danger: 80 - 10*i, facts: 'Example ' + what + ' conditions', fixes: ['inspect further before acting'] })) };
const batch = { ok: true, results: Object.entries({ food, power, checkup }).map(([cmd, result]) => ({ cmd, ok: true, result })) };
const reply = result => async () => JSON.stringify({ ok: true, result });

test('mechanics answer needs no game lookup, same data as reference', async () => {
  let calls = 0;
  const r = await ask('Would potatoes block a wind turbine?', () => calls++);
  assert.equal(calls, 0);
  assert.equal(r.answer, 'No. ' + find({ topic: 'wind turbine clearance' }));
  assert.match((await ask('Do trees block wind turbines?')).answer, /^Yes/);
});
test('orders, mixed questions, mods, warnings and followups take the normal path', async () => {
  let calls = 0;
  for (const q of ['harvest berries', 'try again', 'Do potatoes block wind turbines in my mod?', 'Build a cooler', 'Can we build a cooler and a battery?', 'Is my turbine blocked?'])
    assert.equal(await ask(q, () => calls++), undefined);
  for (const extra of [{ trouble: ['fire'] }, { messages: [] }, { messages: ['/power','attack'] }, { now: 'no map is open' }])
    assert.equal(await ask('/power', () => calls++, extra), undefined);
  assert.equal(calls, 0);
});
test('local reports never pool power or count animal consumption as human', async () => {
  const text = (await ask('/power', reply(power))).answer;
  assert.match(text, /1000 W spare/);
  assert.match(text, /200 W deficit/);
  assert.match((await ask('/food', reply(food))).answer, /2.5 days/);
  assert.equal(await ask('/food', reply({ days: 99, eatenADay: { people: 0 } })), undefined);
});
test('three reads in one batch, compact model context or local brief', async () => {
  let calls = 0;
  const send = async req => {
    calls++;
    assert.equal(req.lookOnly, true);
    assert.equal(req.noNews, true);
    assert.deepEqual(req.cmds.map(x => x.cmd), ['checkup','food','power']);
    return JSON.stringify(batch);
  };
  const text = (await ask('How is my colony doing?', send)).context;
  assert.equal(calls, 1);
  assert.match(text, /"spareW":-200/);
  assert.match(text, /"otherCategories":2/);
  assert.doesNotMatch(text, /fixes|heater/);
  console.log('Synthetic overview, raw JSON vs full summary characters:', JSON.stringify(batch).length, text.length);
  assert.ok(text.length < JSON.stringify(batch).length);
  assert.match((await ask('/brief', send)).answer, /food: Example food/);
  assert.equal(calls, 2);
});
test('training requests wood, selects fields by column name, rejects old responses', async () => {
  const q = 'what gives the best construction exp for wood cost';
  const r = await ask(q, async req => {
    assert.equal(req.lookOnly, true);
    assert.equal(req.args.material, 'WoodLog');
    return reply({ materialTarget: 'WoodLog', bestFirst: {
      cols: ['cost','stockFor','what','targetUnits','xpPerTargetUnit','xpEach','neededForGoal'],
      rows: [['10 wood',2,'Example',10,50,500,3]] } })();
  });
  assert.match(r.context, /"Example","10 wood",500,10,50,3,2/);
  assert.equal(await ask(q, reply({ bestFirst: {} })), undefined);
});
test('readiness preserves power uncertainty, missing items and skill', async () => {
  const r = await ask('Can we build a cooler?', reply({ parts: ['Cooler'], ready: false,
    skillNeeded: 5, missing: ['2 more components'], power: 'supply unverified', material: { ignored: 1 } }));
  assert.match(r.context, /2 more components/);
  assert.match(r.context, /supply unverified/);
  assert.match(r.context, /skillNeeded/);
  assert.doesNotMatch(r.context, /ignored/);
});
test('missing or oversized data falls back without partial claims', async () => {
  for (const send of [async () => { throw Error('timeout'); }, async () => '{', reply({}), reply({ ready: true, parts: ['x'.repeat(3000)] })])
    assert.equal(await ask('Can we build a cooler?', send), undefined);
  assert.equal(await ask('/brief', async () => JSON.stringify({ ...batch, ok: false })), undefined);
});
