'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const { validate } = require('../Tools/server/validate');
const { quick } = require('../Tools/helper/quick');
const { commands, report } = require('../Tools/helper/reports');
const { hints } = require('../Tools/helper/intent');
const { snapshot } = require('../Tools/helper/snapshot');

const ask = (q, result, opts = {}) => quick({ messages: [q], scope: 'game-1:map2', mapId: 2, now: 'running', ...opts },
  async req => {
    if (req.scope !== 'game-1:map2' || req.lookOnly !== true || req.noNews !== true) throw Error('incorrect request flags');
    return JSON.stringify({ ok: true, result, mapId: 2 });
  });

test('repairs flat read-only forms without relaxing order validation', () => {
  const fixed = validate({ cmds: [{ cmd: 'things', group: 'items', find: 'potatoes' }] }, true);
  assert.deepEqual(fixed.cmds[0], { cmd: 'things', args: { group: 'items', find: 'potatoes' } });
  assert.equal(fixed.lookOnly, true);
  for (const bad of [{ cmd: 'move', x: 0 }, { cmd: 'haul-confirm', args: {} },
    { cmd: 'ready', args: [] }, { cmd: 'training', args: { level: '3' } },
    { cmds: [{ cmd: 'draft' }, { cmd: 'move', args: null }] },
    { cmd: 'harvest-nearest', args: { id: 'A', x: 0, z: 1 } },
    { cmd: 'harvest-nearest', args: { preview: 'false' } },
    { cmd: 'status', cmds: [{ cmd: 'status' }] }, { cmds: [] }])
    assert.throws(() => validate(bad, false));
  assert.throws(() => validate({ cmd: 'things', args: {}, group: 'items' }, true));
});
test('bad targets and duplicate request IDs are rejected before submitting a batch', () => {
  const draft = { cmd: 'draft', args: { ids: ['A','B'], on: true, requestId: 'group-1' } };
  const move = { cmd: 'move', args: { moves: [{ id: 'A', x: 0, z: 22 }], requestId: 'move-A' } };
  const order = { cmd: 'order', args: { id: 'A', on: 'Item', choose: 'pick up' } };
  assert.deepEqual(validate({ cmds: [draft, move, order] }, false).cmds, [draft, move, order]);
  for (const bad of [draft, { cmd: 'draft', args: { ids: [] } }, { cmd: 'move', args: { moves: [{ id: 'A', x: 1 }] } },
    { cmd: 'order', args: { id: 'A', choose: 'rescue' } }, { cmd: 'draft', args: { id: 'A', on: 'true' } },
    { cmd: 'move', args: { ...move.args, requestId: 'two words' } }])
    assert.throws(() => validate({ cmds: [draft, bad] }, false));
  assert.throws(() => validate({ cmd: 'haul-confirm', plan: 'one' }, true));
});
test('a treated infection retains visible treatment progress in the prefetched summary', async () => {
  const patients = [{ name: 'Sam', treatments: [{ condition: 'Muscle parasites', progress: 'example-progress', tendableNow: false }] }];
  const r = await quick({ messages: ['Who has parasites?'], now: 'playing', scope: 'session' }, async req => {
    assert.deepEqual(req.args, { condition: 'parasit' });
    assert.equal(req.cmd, 'care');
    return JSON.stringify({ ok: true, result: { condition: 'parasit', patients } });
  });
  assert.match(r.context, /example-progress/);
  assert.match(r.context, /tendableNow":false/);
});
test('local facts prefer loaded mods over vanilla rules', async () => {
  const r = await ask('Would potatoes block a wind turbine?', { label: 'potato', blocksWind: true, source: 'Example mod' });
  assert.match(r.answer, /^Yes.*Example mod/);
  assert.equal(await ask('Would potatoes block a wind turbine?', null), undefined);
  assert.match((await ask('How much steel does a cooler cost?', {
    label: 'cooler', cost: [{ item: 'Steel', name: 'steel', units: 125 }] })).answer, /125 steel/);
  assert.match((await ask('What construction level does a cooler require?', { label: 'cooler', skill: 6 })).answer, /Construction 6/);
  assert.match((await ask('How much XP does Sam need for level 5 in construction?', { person: 'Sam', xpNeeded: 125, goal: 5, level: 4 })).answer, /125 XP/);
  assert.match((await ask('When will my baby turn 3?', { name: 'Example', growth: { nextStage: 'child', thresholdYears: 3, daysEstimate: 4.5 } })).answer, /4.5 in-game/);
});
test('a simple XP question avoids ranking every available building', async () => {
  let request;
  const r = await quick({ messages: ['How much XP does Sam need for level 5 construction?'], now: 'playing', scope: 'map' },
    async req => {
      request = req;
      return JSON.stringify({ ok: true, result: { person: 'Sam', level: 4, goal: 5, xpNeeded: 900 } });
    });
  const { cmd, args } = request;
  assert.equal(validate({ cmd, args }, true).args.progressOnly, true);
  assert.match(r.answer, /900 XP/);
});
test('prefetch keeps unrelated alerts, old maps are refused', async () => {
  const training = { materialTarget: 'WoodLog', bestFirst: { cols: ['what','cost','xpEach','targetUnits','xpPerTargetUnit','neededForGoal','stockFor'],
    rows: [['Example','1 wood',10,1,10,1,1]] } };
  const r = await ask('What gives the best construction exp for wood cost?', training, { trouble: ['Medicine low'] });
  assert.match(r.context, /WoodLog/);
  assert.equal(await ask('How many components do we have?', { stored: 1, available: 1 }, { mapId: 3 }), undefined);
  assert.match((await ask('How much steel do we have?', { stored: 60, available: 40, outsideStorage: 12 })).answer, /40 outside reserved/);
});
test('large power grids keep deficits and omitted counts', async () => {
  const grids = Array.from({length: 15}, (_, i) => ({ at: String(i), spareW: i === 14 ? -100 : 50, storedWd: 0, off: 0 }));
  const r = await ask('/power', { grids, total: 15, deficits: 1, off: 0 });
  assert.match(r.answer, /14: 100 W deficit/);
  assert.match(r.answer, /7 other grids omitted/);
  const f = await ask('/food', { days: 5, sharedDays: 3, daysIfSpoilageLost: 2, unmatchedDiets: ['Example'], eatenADay: { people: 3 } });
  assert.match(f.answer, /Example.*3 days.*2 days/);
});
test('only relevant help is sent and only once per model session', () => {
  const help = { 'diagnose-power': 'power help', 'raid-plan': 'raid help' };
  const a = hints('why is my battery draining?', help, [], {}, false);
  assert.match(a.text, /power help/);
  assert.doesNotMatch(a.text, /raid/);
  assert.equal(hints('why is my battery draining?', help, a.keys, {}, false).text, '');
});
test('delta reports require fresh reads, explicitly remove fields and periodically reset', () => {
  const mine = { scope: 'a', session: '123' };
  const data = { ready: { parts: Array(60).fill('wall'), ready: false, missing: ['steel'] } };
  const full = snapshot(mine, { data, context: JSON.stringify(data) }, 10, 1);
  mine.summary = full.summary;
  const next = { ready: { parts: data.ready.parts, ready: true } };
  const fast = { data: next, context: JSON.stringify(next) };
  const patch = snapshot(mine, fast, 11, 2);
  assert.match(patch.text, /removed/);
  assert.ok(patch.text.length < fast.context.length);
  assert.equal(snapshot(mine, fast, 1, 3).text, fast.context);
  assert.equal(snapshot(mine, fast, 4000, 3).text, fast.context);
  assert.equal(snapshot(mine, null, 11, 2).text, '');
  assert.equal(snapshot({ ...mine, session: null }, fast, 11, 2).text, fast.context);
});
test('each additional dashboard shortcut handles an empty colony', () => {
  const samples = {
    '/winter': { days: 15, nutritionGap: 0, priorities: [] },
    '/temperature': { outdoorC: 3, rooms: [], total: 0 },
    '/production': { total: 0, bills: [] },
    '/medical': { patients: [] }, '/usage': { summary: [] },
    '/orders': [], '/storage': { zones: [] },
    '/risks': { enemies: 0, homeFires: 0, fires: 0, mobileDefenders: 0, armed: 0, urgent: 0, patients: [] }
  };
  for (const [name, cmd] of Object.entries(commands)) assert.doesNotMatch(report(cmd, samples[name]), /undefined|NaN/);
});
