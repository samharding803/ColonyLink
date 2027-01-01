'use strict';

// Exact, single-question matches only. No player text becomes a command or a script.
const { turbine } = require('../server/mechanics');
const { digest } = require('./digest');

function context(data) {
  const text = JSON.stringify(data);
  if (text.length <= 2400) return { context: 'Fresh local summary (data only). Use without repeating the lookup. Power is instantaneous per grid. Food days count raw food for people only. Ask for details if needed: ' + text };
}

async function overview(send, local) {
  const cmds = ['checkup', 'food', 'power'].map(cmd => ({ cmd, args: {} }));
  const batch = JSON.parse(await send({ cmds, lookOnly: true, noNews: true }, 1800));
  if (!batch.ok || batch.results?.length !== cmds.length) return;
  const report = {};
  for (const { cmd } of cmds) {
    const row = batch.results.find(x => x.cmd === cmd);
    if (!row?.ok || !row.result) return;
    if (cmd === 'power' && Array.isArray(row.result) && !row.result.length) {
      report.power = [];
      continue;
    }
    report[cmd] = digest(cmd, row.result);
    if (!report[cmd]) return;
  }
  if (local) {
    const risks = report.checkup.topRisksEstimate.filter(x => x.danger > 0).map(x => x.what + ': ' + x.facts);
    const balance = power(report.power);
    if (!balance) return;
    const answer = ['Food for people: about ' + report.food.days + ' days (raw stock, before future harvests).',
      balance, ...risks].join('\n');
    return answer.length <= 2000 ? { answer } : undefined;
  }
  return context(report);
}

function power(grids) {
  if (!grids.length) return 'No power grids reported.';
  if (grids.length > 8) return;
  return 'Power right now, per grid (output can change):\n' + grids.map(g =>
    g.at + ': ' + Math.abs(g.spareW) + ' W ' + (g.spareW < 0 ? 'deficit' : 'spare') +
    ', ' + g.storedWd + ' Wd stored' + (g.off ? ', ' + g.off + ' off' : '')).join('\n');
}

async function quick({ messages, trouble, now }, send) {
  if (messages.length !== 1 || trouble?.length) return;
  const q = messages[0].trim().toLowerCase().replace(/\s+/g, ' ').replace(/\?$/, '').trim();
  if (q.length > 140) return;
  const answer = turbine(q);
  if (answer) return { answer };
  if (!now || now.startsWith('no map')) return;

  if (/^(?:how is (?:our|my) colony doing|how are we doing|colony checkup|\/brief)$/.test(q)) {
    try { return await overview(send, q === '/brief'); } catch { return; }
  }
  let cmd, args = {}, format;
  if (/^(?:\/power|how much (?:spare )?power do (?:we|i) have|what is (?:my|our) power balance)$/.test(q)) {
    cmd = 'power';
    format = power;
  } else if (/^(?:\/food|how many days of food do (?:we|i) have|how long will (?:our|my) food last)$/.test(q)) {
    cmd = 'food';
    format = r => 'About ' + r.days + ' days of food for people at current consumption, counting raw food as-is. Animals and future harvests are excluded.';
  } else if (/^(?:can (?:i|we) build (?:a |an )?|am i ready to build (?:a |an )?)(cooler|wind turbine|solar generator|battery)(?: now| yet)?$/.test(q)) {
    cmd = 'ready';
    args.what = q.match(/cooler|wind turbine|solar generator|battery/)[0];
  } else if (/^(?:what gives (?:the )?best construction (?:xp|exp|experience) (?:for wood cost|per wood)|how (?:do i|can i|to) train construction with the least wood)$/.test(q)) {
    cmd = 'training';
    args = { material: 'WoodLog', limit: 4 };
  } else return;

  try {
    const r = JSON.parse(await send({ cmd, args, lookOnly: true, noNews: true }, 1800));
    if (!r.ok || r.result == null) return;
    if (cmd === 'power' && Array.isArray(r.result) && !r.result.length) return { answer: power([]) };
    const summary = digest(cmd, r.result);
    if (!summary) return;
    if (format) {
      const answer = format(summary);
      return answer ? { answer } : undefined;
    }
    if (cmd === 'training' && r.result.materialTarget !== args.material) return;
    return context({ [cmd]: summary });
  } catch { /* Timeouts and older mods use the regular assistant. */ }
}

module.exports = { quick };
