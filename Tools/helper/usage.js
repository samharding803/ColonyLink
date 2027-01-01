// Counts what each answer in the game chat used of the player's plan. Kept only on this computer, for the last weeks.
'use strict';
const fs = require('fs');
const path = require('path');
const { folder } = require('../server/link');

const file = path.join(folder, 'chat', 'usage.json');
const MOST = 2000, SHOWN = 20, DAY = 86400000;

let list = (() => { try { const l = JSON.parse(fs.readFileSync(file, 'utf8')); return Array.isArray(l) ? l : []; } catch { return []; } })();

/** x: who, kind (question, warning or story), seconds, calls, fresh, reread, out; guess when the tokens are not known. */
function rate(scope, correct) {
  const last = list.findLast(x => x.scope === scope && x.kind === 'question' && x.category !== 'usage');
  if (!last) return false;
  last.correct = correct;
  fs.writeFileSync(file, JSON.stringify(list));
  return true;
}

function add(x) {
  list = [...list, { at: Date.now(), ...x }].slice(-MOST);
  fs.writeFileSync(file, JSON.stringify(list));
}

const short = (n) => (n >= 1e6 ? (n / 1e6).toFixed(1) + 'M' : n >= 1000 ? Math.round(n / 1000) + 'k' : String(n));
const sum = (l, key) => l.reduce((n, x) => n + (x[key] || 0), 0);
const many = (n, one) => n + ' ' + one + (n === 1 ? '' : 's');
const tokens = (l) => short(sum(l, 'fresh') + sum(l, 'out')) + ' new, ' + short(sum(l, 'reread')) + ' reread';

/** The lines for the chat window, and the last answers one by one for the usage command. */
function report() {
  if (!list.length) return { lines: [], answers: [] };
  const last = list[list.length - 1], midnight = new Date().setHours(0, 0, 0, 0);
  const today = list.filter((x) => x.at >= midnight), week = list.filter((x) => x.at >= Date.now() - 7 * DAY), alone = today.filter((x) => x.kind !== 'question');
  const lines = ['Last answer: ' + many(last.calls || 0, 'model call') + ', ' + last.seconds + ' s' + (last.fresh === undefined ? '' : '; ' + tokens([last]))];
  if (today.length) {
    lines.push('Today: ' + many(today.length, 'answer') + ', ' + many(sum(today, 'calls'), 'model call') + ' (' + alone.length + ' without asking)');
    lines.push('Today, tokens: ' + tokens(today));
    lines.push('Average: ' + (sum(today, 'calls') / today.length).toFixed(1) + ' calls and ' + Math.round(sum(today, 'seconds') / today.length) + ' s an answer');
  }
  lines.push('7 days: ' + many(week.length, 'answer') + '; ' + tokens(week));
  if (today.length) {
    const rated = today.filter(x => typeof x.correct === 'boolean');
    lines.push('Local: ' + today.filter(x => x.route === 'local').length + ', assisted: ' + today.filter(x => x.route === 'assisted').length +
      ', failed reads/tools: ' + sum(today, 'failures') + ', repeated reads: ' + sum(today, 'repeats'));
    lines.push('Last: ' + (last.category || last.kind) + ', ' + (last.ms ?? last.seconds * 1000) + ' ms, local reads ' +
      (last.localReads ?? '?') + ', tools ' + (last.tools ?? '?'));
    if (rated.length) lines.push('Player feedback: ' + rated.filter(x => x.correct).length + ' of ' + rated.length + ' rated correct');
  }
  return { lines, answers: list.slice(-SHOWN).reverse().map(({ at, scope, text, ...x }) => ({ at: new Date(at).toLocaleString('en-US'), ...x })) };
}

module.exports = { add, rate, report };
