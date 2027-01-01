// RimWorld stats and mechanics kept with the connector. Looking here needs no running game and costs far less than the web.
'use strict';
const fs = require('fs');
const path = require('path');

const folder = path.join(__dirname, 'reference');
const tables = {}; // read once, when first needed

function names() { return fs.readdirSync(folder).filter((f) => f.endsWith('.tsv')).map((f) => f.slice(0, -4)).sort(); }

function table(name) {
  if (tables[name]) return tables[name];
  const lines = fs.readFileSync(path.join(folder, name + '.tsv'), 'utf8').split(/\r?\n/).filter(Boolean);
  const cols = lines[0].split('\t');
  return (tables[name] = { cols, rows: lines.slice(1).map((l) => l.split('\t')) });
}

function sections() {
  const all = { ...require('./mechanics').topics };
  for (const part of fs.readFileSync(path.join(folder, 'concepts.md'), 'utf8').split(/^## /m).slice(1)) {
    const title = /^\[?([^\]\n]+)/.exec(part)[1].trim();
    all[title] = '## ' + part.trim();
  }
  return all;
}

/** Rows as "col=value", leaving out empty ones. An empty value means the game's default applies. */
const show = (name, cols, row) => `[${name}] ` + cols.map((c, i) => (row[i] ? `${c}=${row[i]}` : null)).filter(Boolean).join(' | ');

function find({ find: words, table: only, sort, high, all, topic, dlc, limit }) {
  if (topic) {
    const s = sections();
    const t = String(topic).toLowerCase();
    const hits = Object.keys(s).filter((k) => k.toLowerCase().includes(t));
    if (!hits.length) throw new Error('Topics: ' + Object.keys(s).join(', '));
    return hits.slice(0, 10).map((k) => s[k]).join('\n\n');
  }
  const list = names();
  if (only && !list.includes(only)) throw new Error('Tables: ' + list.join(', '));
  const wanted = (Array.isArray(words) ? words : words ? [words] : []).map((w) => String(w).toLowerCase().trim()).filter(Boolean);
  if (!wanted.length && !(only && all)) {
    return 'Tables:\n' + list.map((n) => `${n} (${table(n).rows.length}): ${table(n).cols.join(', ')}`).join('\n') + '\n\nTopics: ' + Object.keys(sections()).join(', ');
  }
  const max = Math.min(Math.max(limit || 25, 1), 200);
  const out = [];
  let more = 0;
  for (const name of only ? [only] : list) {
    const { cols, rows } = table(name);
    const at = (c) => cols.indexOf(c);
    const cell = (r, c) => (at(c) < 0 ? '' : r[at(c)] || '');
    // Mood thoughts have no label, so their stage texts are searched too.
    const text = (r) => [cell(r, 'defName'), cell(r, 'label'), cell(r, 'stages(label,mood)')].join(' ').toLowerCase();
    let hits = all ? rows : rows.filter((r) => wanted.some((w) => text(r).includes(w)));
    const exact = hits.filter((r) => wanted.includes(cell(r, 'defName').toLowerCase()) || wanted.includes(cell(r, 'label').toLowerCase()));
    if (dlc) hits = hits.filter((r) => cell(r, 'dlc').toLowerCase() === String(dlc).toLowerCase());
    if (!all && exact.length && hits.length > 12) hits = exact;
    if (sort) {
      if (at(sort) < 0) { if (only) throw new Error('Columns: ' + cols.join(', ')); } else {
        const number = (r) => (cell(r, sort) === '' ? NaN : Number(cell(r, sort)));
        hits = [...hits].sort((a, b) => {
          const x = number(a), y = number(b);
          if (Number.isNaN(x) || Number.isNaN(y)) return Number.isNaN(x) - Number.isNaN(y); // no number goes last
          return high ? y - x : x - y;
        });
      }
    }
    for (const r of hits) if (out.length < max) out.push(show(name, cols, r)); else more++;
  }
  if (!out.length) return 'Nothing fits. Try part of a name, or call it with nothing to see the tables and topics.';
  return out.join('\n') + (more ? `\n(${more} more; raise limit or narrow it)` : '');
}

module.exports = { find };
