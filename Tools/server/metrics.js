'use strict';
// One temporary file per assistant turn. Record counts and opaque receipts, never prompts or tool payloads.
const fs = require('fs');
const path = require('path');
const crypto = require('crypto');

function file(id) {
  if (!/^[a-f0-9]{32}$/.test(id)) throw Error('Invalid metrics ID');
  return path.join(require('./link').folder, 'chat', 'metrics-' + id + '.jsonl');
}
const begin = () => crypto.randomBytes(16).toString('hex');
const hash = data => crypto.createHash('sha256').update(JSON.stringify(data)).digest('hex').slice(0, 24);

function record(id, name, args, response, error) {
  if (!id) return;
  try {
    let parsed;
    try { if (typeof response === 'string') parsed = JSON.parse(response); } catch { /* reference text */ }
    const rows = Array.isArray(parsed?.results) ? parsed.results : [parsed];
    const receipts = rows.map(x => x?.receipt).filter(Boolean).map(({ id, state }) => ({ id, state }));
    const row = { failed: !!error || parsed?.ok === false, receipts };
    if (name === 'colony_look' || name === 'colony_help' || name === 'colony_reference')
      row.read = hash([name, args]);
    fs.appendFileSync(file(id), JSON.stringify(row) + '\n');
  } catch { /* measurement must never change a result */ }
}
function finish(id) {
  const result = { tools: 0, failures: 0, repeats: 0 };
  const seen = new Set(), receipts = [];
  if (!id) return result;
  try {
    for (const line of fs.readFileSync(file(id), 'utf8').split('\n').filter(Boolean)) {
      const r = JSON.parse(line);
      result.tools++;
      if (r.failed) result.failures++;
      if (r.read && seen.has(r.read)) result.repeats++;
      if (r.read) seen.add(r.read);
      receipts.push(...r.receipts);
    }
  } catch { /* no connector calls, or incomplete diagnostics */ }
  finally { try { fs.unlinkSync(file(id)); } catch { /* no file */ } }
  if (receipts.length) result.receipts = receipts.slice(-12);
  return result;
}
module.exports = { begin, record, finish };
