'use strict';

// Fixed reads only. A slash shortcut never starts a model or executes an order.
const commands = {
  '/winter': 'prepare-for-winter', '/temperature': 'temperature-report', '/risks': 'emergency-report',
  '/medical': 'care', '/storage': 'optimize-storage', '/production': 'diagnose-production',
  '/orders': 'order-status', '/usage': 'usage',
};
const shortcut = q => Object.hasOwn(commands, q) || ['/brief', '/food', '/power'].includes(q);

function report(cmd, r) {
  const each = (rows, render) => rows.slice(0, 6).map(render).join('\n') +
    (rows.length > 6 ? '\n' + (rows.length - 6) + ' more.' : '');
  switch (cmd) {
    case 'usage': return r.summary.join('\n') || 'No tracked turns yet.';
    case 'order-status': return each(r, x => x.id + ' ' + x.cmd + ': ' + x.state + (x.detail ? ' — ' + x.detail : '')) ||
      'No recent tracked orders on this map.';
    case 'emergency-report':
      return 'Visible enemies: ' + r.enemies + ', home fires: ' + r.homeFires + ' of ' + r.fires +
        ', mobile defenders: ' + r.mobileDefenders + ' (' + r.armed + ' armed). Urgent patients: ' + r.urgent +
        '\n' + each(r.patients, x => x.name + ' at ' + x.at + (x.bleeding ? ', bleeding' : '') +
          (x.bloodLossDeathEstimate ? ', blood loss estimate ' + x.bloodLossDeathEstimate : '') + ' ' + x.critical.join(', '));
    case 'diagnose-production':
      return r.total + ' bills. Showing up to six. Checks may miss variable ingredients and path issues.\n' +
        each(r.bills, b => b.recipe + ' at ' + b.at + ': ' + (b.checks.join(', ') || 'no issue detected'));
    case 'temperature-report':
      return 'Outside ' + r.outdoorC + ' °C. ' + r.total + ' rooms, most extreme first.\n' +
        each(r.rooms, x => '#' + x.id + ' ' + x.role + ' ' + x.tempC + ' °C, ' + x.openRoof + ' roof gaps');
    case 'optimize-storage':
      return each(r.zones, x => x.name + ' ' + x.zone + ': ' + x.unoccupied + ' empty cells, ' +
        x.rejected + ' rejected. ' + (x.suggest || '')) + (r.more ? '\nMore zones omitted.' : '') || 'No zones reported.';
    case 'care':
      return each(r.patients, p => p.name + ' ' + (p.state || '') + ': ' +
        (p.wounds || []).join(', ') + (p.bleeding ? ' bleeding ' + p.bleeding : '')) || 'No patients on the care list.';
    case 'prepare-for-winter':
      return 'Planning for ' + r.days + ' days. Estimated food gap: ' + r.nutritionGap +
        ' nutrition before spoilage. ' + (r.priorities.join('. ') || 'No shortfall detected by these checks.') +
        ' Check the forecast before relying on this.';
  }
}

const products = { potatoes: 'Plant_Potato', 'potato plants': 'Plant_Potato', rice: 'Plant_Rice',
  'rice plants': 'Plant_Rice', corn: 'Plant_Corn', 'corn plants': 'Plant_Corn',
  'solar panels': 'SolarGenerator', 'solar generators': 'SolarGenerator', walls: 'Wall' };
function mechanic(q) {
  const wind = /^(?:do|does|can|will|would) (.+?) (?:block|obstruct) (?:a |the )?wind turbines?$/.exec(q);
  if (wind && Object.hasOwn(products, wind[1])) return { what: products[wind[1]], mode: 'wind' };
  const match = /^(what construction level does|how much (?:steel|wood) does|how many components does|what does) (?:a |an )?([a-z0-9 -]{2,45}) (cost|require|need)$/.exec(q);
  if (!match) return;
  const mode = match[1].startsWith('what construction') ? 'level' : match[1].split(' ')[2] || 'cost';
  return { what: match[2], mode };
}

function answerMechanic({ mode }, r) {
  const source = ' (loaded definition' + (r.source ? ', ' + r.source : '') + ')';
  if (mode === 'wind' && typeof r.blocksWind === 'boolean')
    return (r.blocksWind ? 'Yes. ' : 'No. ') + r.label + (r.blocksWind ? ' blocks wind' : ' leaves wind clearance open') + source + '.';
  if (mode === 'level' && Number.isInteger(r.skill))
    return r.label + ' requires Construction ' + r.skill + source + '.';
  if (r.needsStuff || !Array.isArray(r.cost) || !r.cost.length) return;
  const selected = mode === 'cost' ? r.cost : r.cost.filter(x => x.item ===
    ({ steel: 'Steel', wood: 'WoodLog', components: 'ComponentIndustrial' })[mode]);
  if (selected.length) return r.label + ': ' + selected.map(x => x.units + ' ' + x.name).join(', ') + source + '.';
}

// Summaries aid reasoning only. No free text is executed or treated as confirmation.
function prefetch(q) {
  if (/\b(?:winter|cold snap)\b/.test(q)) return ['prepare-for-winter'];
  if (/\b(?:emergency|under attack|on fire|raid incoming|bleeding out)\b/.test(q)) return ['emergency-report'];
  if (/\b(?:haul|grab|carry|put)\b/.test(q) && /\b(?:stockpile|storage|freezer)\b/.test(q)) {
    const item = /\b(potatoes|corn|rice|meals|steel|wood|components|medicine)\b/.exec(q);
    if (item) return ['haul-to-storage', { find: item[1], frozen: q.includes('freezer') }];
    return ['optimize-storage'];
  }
  if (/\b(?:baby|infant)\b/.test(q)) return ['diagnose-pawn', { baby: true }];
  if (/\b(?:paraiste|parasites?)\b/.test(q)) return ['care', { condition: 'parasit' }];
  if (/\b(?:illness|wounds?|medical|sickness|sick|disease)\b/.test(q)) return ['care'];
  if (/\b(?:production|bill|bills|workbench|crafting table)\b/.test(q)) return ['diagnose-production', { limit: 4 }];
  if (/\b(?:battery|batteries|grid|electricity|power)\b/.test(q)) return ['diagnose-power', { limit: 6 }];
  if (/\b(?:room temperature|too cold|too hot|heating|freezing|freezer)\b/.test(q)) return ['temperature-report', { limit: 5 }];
  if (/\b(?:cooler|solar generator|wind turbine)\b/.test(q) && /\b(?:level|build|place|construct|need|skill)\b/.test(q))
    return ['construction-plan', { what: q.match(/cooler|solar generator|wind turbine/)[0] }];
  const worker = /^why (?:is|isn't|isnt|won't|wont) ([a-z'-]+) (?:not |unable to )?(?:work|working|haul|hauling|idle|build|building)\b/.exec(q);
  if (worker && !['my','the','he','she','it'].includes(worker[1])) return ['diagnose-pawn', { id: worker[1] }];
  if (/^(?:did (?:it|that) work|try again|order status|is it done)$/.test(q)) return ['order-status'];
}

module.exports = { commands, shortcut, report, mechanic, answerMechanic, prefetch };
