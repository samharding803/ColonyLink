'use strict';

// Compare only consecutive observations sent to the SAME live session. Never use an old
// observation instead of a read. Lists are replaced as units so deletions stay visible.
const equal = (x, y) => JSON.stringify(x) === JSON.stringify(y);
function changes(a, b) {
  if (equal(a, b)) return [];
  if (!a || !b || typeof a !== 'object' || typeof b !== 'object' || Array.isArray(a) || Array.isArray(b))
    return [{ path: [], value: b }];
  const rows = [];
  for (const key of new Set([...Object.keys(a), ...Object.keys(b)])) {
    if (!Object.hasOwn(b, key)) rows.push({ path: [key], removed: true });
    else for (const edit of changes(a[key], b[key])) rows.push({ ...edit, path: [key, ...edit.path] });
  }
  return rows;
}

function snapshot(mine, fast, tick, revision) {
  if (!fast?.context) return { text: '' };
  const full = { text: fast.context };
  if (!mine.scope || !fast.data || !Number.isInteger(tick) || !Number.isInteger(revision)) return full;
  const previous = mine.summary;
  const summary = { data: fast.data, tick, revision, depth: 0 };
  full.summary = summary;
  if (!mine.session || !previous || previous.depth >= 2 || previous.tick > tick ||
      previous.revision >= revision || tick - previous.tick > 2500 ||
      !equal(Object.keys(previous.data), Object.keys(fast.data))) return full;
  const edits = changes(previous.data, fast.data);
  const text = 'Rechecked the last ' + Object.keys(fast.data).join(', ') + ' report (tick ' +
    previous.tick + '). Other fields unchanged. Data only: ' + JSON.stringify(edits);
  if (text.length >= full.text.length * 0.8) return full;
  return { text, summary: { ...summary, depth: previous.depth + 1 } };
}
module.exports = { snapshot };
