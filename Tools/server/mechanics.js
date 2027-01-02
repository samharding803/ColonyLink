'use strict';

// Base-game rules. Keep the direct answers and the searchable reference together.
// https://rimworldwiki.com/wiki/Wind_turbine
const clear = 'In vanilla RimWorld, potatoes, corn, rice and solar generators leave turbine clearance open.';
const blocked = 'Trees, roofs and walls in the wind zone reduce output.';
const topics = { 'wind turbine clearance': clear + ' ' + blocked + ' For aligned turbines facing each other in vanilla, leave 10 open tiles between footprints (placement coordinates 13 tiles apart). Share wind paths only. Select the turbine to see the zone. Mods may change these rules.' };

function turbine(q) {
  const m = /^(?:do|does|can|will|would) (potatoes|potato plants|rice|rice plants|corn|corn plants|solar panels|solar generators|trees|walls|roofs) (?:block|obstruct) (?:a |the )?wind turbines?$/.exec(q);
  if (!m) return;
  return (/^(trees|walls|roofs)$/.test(m[1]) ? 'Yes. ' : 'No. ') + topics['wind turbine clearance'];
}

module.exports = { turbine, topics };
