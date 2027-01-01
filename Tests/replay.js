'use strict';

// Offline route replay. Pass a local JSON array to test recorded questions and read snapshots.
// Never opens a link, launches a model, issues an order or logs the text of a question.
const assert = require('node:assert/strict');
const { readFileSync } = require('node:fs');
const { performance } = require('node:perf_hooks');
const { quick } = require('../Tools/helper/quick');
const { category } = require('../Tools/helper/intent');
const { validate } = require('../Tools/server/validate');

const cases = [
  { question: 'Are you connected?', route: 'local' },
  { question: 'Do corn plants block a wind turbine?', reads: { mechanics: { label: 'corn', blocksWind: false } }, route: 'local', contains: 'No.' },
  { question: 'Can we build a cooler?', reads: { 'construction-plan': { ready: false, parts: ['Cooler'], missing: ['steel'], skillNeeded: 5 } }, route: 'assisted', contains: 'steel' },
  { question: 'How long will our batteries last?', reads: { 'diagnose-power': { total: 1, deficits: 1, off: 0, grids: [
    { at: '3,4', spareW: -200, storedWd: 100, hoursEstimate: 12, withoutWindSolarW: -500, off: 0 }] } }, route: 'local', contains: '12 h' },
  { question: 'Can you haul the rice into the freezer?', reads: { 'haul-to-storage': { visibleStacks: 4, reason: 'no available awake hauler' } }, route: 'assisted', contains: 'no available' },
  { question: 'Do it', route: 'model' },
  { question: 'How is my colony doing?', reads: { checkup: { worstFirst: [{ danger: 80, what: 'food', facts: 'low' }] },
    food: { days: 2, eatenADay: { people: 1 } }, 'diagnose-power': { total: 0, deficits: 0, off: 0, grids: [] } }, route: 'assisted' },
  { question: 'Build a wall', readOnly: true, route: 'local', contains: 'No orders' },
  { question: 'How much steel do I have?', reads: { 'resource-report': { stored: 55, available: 42, outsideStorage: 8 } }, route: 'local', contains: '42' },
  { question: 'When will our baby become a child?', reads: { 'diagnose-pawn': { name: 'Example', growth: { nextStage: 'child', daysEstimate: 5.5 } } }, route: 'local', contains: '5.5' },
  { question: 'Why is the production bill stuck?', reads: { 'diagnose-production': { bills: [{ checks: ['no fuel'] }] } }, route: 'assisted' },
  { question: 'How is our colony doing?', reads: {}, route: 'model' }
];

async function replay(samples) {
  const rows = [];
  for (const [index, s] of samples.entries()) {
    const start = performance.now();
    let requests = 0, reads = 0, bytes = 0;
    const wire = [];
    const fast = await quick({ messages: [s.question], now: 'playing', scope: 'fixture', readOnly: s.readOnly,
      trouble: s.trouble || [] }, async req => {
      wire.push(req);
      requests++;
      const one = ({ cmd }) => {
        reads++;
        const result = s.reads?.[cmd];
        return { cmd, ok: result !== undefined, result };
      };
      const reply = JSON.stringify(req.cmds ? { ok: true, results: req.cmds.map(one) } : one(req));
      bytes += Buffer.byteLength(reply);
      return reply;
    });
    for (const { scope, lookOnly, noNews, ...req } of wire) {
      assert.ok(lookOnly && noNews && scope === 'fixture');
      validate(req, true);
    }
    const route = fast?.answer ? 'local' : fast?.context ? 'assisted' : 'model';
    if (s.route) assert.equal(route, s.route, 'route mismatch at case ' + index);
    if (s.contains) assert.ok((fast?.answer || fast?.context || '').includes(s.contains), 'missing fact at case ' + index);
    rows.push({ index, category: category(s.question), route, requests, reads, bytes, modelSummaryChars: fast?.context?.length || 0,
      routeMs: +(performance.now() - start).toFixed(3) });
  }
  return rows;
}

if (require.main === module) {
  replay(process.argv[2] ? JSON.parse(readFileSync(process.argv[2], 'utf8')) : cases).then(rows => {
    console.table(rows);
    console.log('Simulated reads. Timing excludes game and model latency.');
  });
}
module.exports = { replay, cases };
