'use strict';

// Routing is for read-only enrichment. It never grants permission to act.
const groups = {
  mods: ['mods mod-info mod-search mod-errors', /\b(?:mods?|workshop|modpack|modlist)\b/],
  saves: ['saves save-mods', /\b(?:save|reload|load game|practice|backup)\b/],
  emergency: ['emergency-report raid-plan raid-routes combat care', /\b(?:emergency|attack|raids?|fire|defen[cs]e|battle|fight|hostiles?|bleeding|siege)\b/],
  medicine: ['diagnose-pawn care pawn', /\b(?:baby|babies|child|infant|growth|parasi?t?e?s?|paraiste|sick|medicine|hospital|patient|disease|illness|tend|health|injur\w*)\b/],
  logistics: ['haul-to-storage optimize-storage settings zones things order', /\b(?:haul\w*|grab|store|storage|stockpiles?|carry|pick up|move .+ to|put .+ in)\b/],
  farming: ['crop-plan zone-create zone-set soil food harvest-nearest things zones', /\b(?:food|harvest\w*|potato(?:es)?|fertile|healroot|crops?|plant\w*|berr\w*|farming|nutrition|sow|farm|winter|starv\w*)\b/],
  power: ['diagnose-power power temperature-report', /\b(?:wind|batter\w*|power|solar|electric\w*|grid|temperatur\w*|heat\w*|cold|hot|freez\w*)\b/],
  skills: ['training-plan train-skill training pawn', /\b(?:xp|exp|experience|skill\w*|level|train\w*)\b/],
  building: ['layout-plan starter-base-plan stage-plan freezer-plan stage-open stage-add stages design-spot design-build construction-plan ready build build-area design research', /\b(?:stages?|build\w*|construction|coolers?|walls?|floor\w*|base|room\w*|hospital|design|place|research|blueprints?)\b/],
  production: ['diagnose-production bills recipes bill-set work-set diagnose-pawn', /\b(?:bills?|production|craft\w*|work\w*|job\w*|idle|priorit\w*|trade|sell|make)\b/],
  supplies: ['resource-plan resource-report stock gear-best', /\b(?:stock|resources?|steel|wood|components?|supplies|gear|armor|weapons?)\b/],
  colony: ['checkup food power', /\b(?:overview|checkup|colony|how are we|goal|standing orders?|story|alert)\b/],
};

function classify(text) {
  const q = text.toLowerCase();
  return Object.keys(groups).filter(k => groups[k][1].test(q));
}
function category(text) {
  const q = text.toLowerCase().trim();
  if (/^(yes|approved?|confirm|go ahead|do it)[.!]?$/.test(q)) return 'approval';
  if (/^\/(power|food|brief|winter|medical|risks|storage|temperature|production|orders|usage)$/.test(q)) return q.slice(1);
  if (/^(are you there|are you connected|ping)\??$/.test(q)) return 'connection';
  return classify(q)[0] || 'general';
}

const commands = [...new Set(Object.values(groups).flatMap(([s]) => s.split(' ')).concat(
  ['propose-plan', 'order-status', 'haul-confirm', 'mechanics', 'prepare-for-winter', 'status', 'pawns', 'overview']))];

// Command help is fetched locally at connection. Send relevant signatures once per assistant session.
function hints(text, directory, sent, modules, prefetched) {
  const topics = classify(text);

  if (topics.includes('farming') && !/\b(?:build|room|walls?|construction|design|blueprints?)\b/i.test(text)) {
    const idx=topics.indexOf('building');
    if (idx>=0) topics.splice(idx,1);
  }
  const multiplayer=!!modules.multiplayerBuilding && modules.building===modules.multiplayerBuilding;
  const names = [...new Set(topics.flatMap(k => groups[k][0].split(' ')))].filter(k=>!multiplayer || !/^(stage|design)/.test(k));
  if (topics.includes('logistics')) names.push('haul-confirm');
  if (topics.includes('farming')) names.push('prepare-for-winter');
  if (/\b(?:again|done|succeed|finished|status)\b/i.test(text)) names.unshift('order-status');

  const lines = [], keys = [];
  const add = (key, line) => {
    if (!line || sent.includes(key) || keys.includes(key)) return;
    if (lines.join('\n').length + line.length > 2600) return;
    lines.push(line);
    keys.push(key);
  };
  for (const topic of topics) add('@' + topic, modules[topic]);
  if (topics.includes('building') || topics.includes('farming') || topics.includes('supplies'))
    add('@preview', 'For wood or berries use colony_order harvest-nearest {find,want,x,z,preview:true}. Never send that through colony_look. Use pawns {who:"colonists"}, zones for growing zones, resource-plan {what:"WoodLog"} for open needs.');
  if (!multiplayer && (topics.includes('building') || topics.includes('supplies') || topics.includes('power'))) add('propose-plan', directory['propose-plan']);
  if (topics.includes('building') && !multiplayer) add('@stage', 'Use stage-plan {stage:2} for current status, stage-open {name} to inspect, design-build to order an approved layout.');
  if (!prefetched) for (const name of names) if (Object.hasOwn(directory, name)) add(name, name + ': ' + directory[name]);
  return { text: lines.length ? 'Relevant command guidance:\n' + lines.join('\n') + '\n' : '', keys };
}

module.exports = { category, commands, hints };
