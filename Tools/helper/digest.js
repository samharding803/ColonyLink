'use strict';

// Select fields rather than truncating JSON. Omitted details are still available via colony_look.
const pick = (r, keys) => Object.fromEntries(keys.filter(k => r[k] != null).map(k => [k, r[k]]));

function digest(cmd, r) {
  switch (cmd) {
    case 'food':
      if (!Number.isFinite(r.days) || !(r.eatenADay?.people > 0)) return;
      return pick(r, ['verdict', 'days', 'storedDays', 'sharedDays', 'daysIfSpoilageLost', 'unmatchedDiets', 'eatenADay', 'spoilsInTwoDays', 'cropsCover%', 'tooColdToGrowIn', 'wildRipe']);
    case 'checkup':
      if (!r.worstFirst?.length) return;
      return { topRisksEstimate: r.worstFirst.slice(0, 3).map(x => pick(x, ['what', 'danger', 'facts'])),
        otherCategories: Math.max(0, r.worstFirst.length - 3) };
    case 'power':
      if (!Array.isArray(r) || !r.length || r.some(g => !g || typeof g.at !== 'string' ||
        ![g.making, g.using, g.stored].every(Number.isFinite))) return;
      return r.map(g => ({ at: g.at, spareW: Math.round(g.making - g.using), storedWd: Math.round(g.stored),
        off: g.off?.length || 0, emptyIn: g.emptyIn }));
    case 'construction-plan': {
      const ready = digest('ready', r);
      if (!ready) return;
      if (r.training) ready.training = { ...pick(r.training, ['person','level','goal','xpNeeded','workHours','xpToday','note']), bestFirst: r.training.bestFirst };
      if (r.trainingUnavailable) ready.trainingUnavailable = r.trainingUnavailable;
      return ready;
    }
    case 'ready':
      if (!Array.isArray(r.parts) || typeof r.ready !== 'boolean' || (!r.ready && !r.missing?.length)) return;
      return { ...pick(r, ['ready', 'missing', 'parts', 'skillNeeded', 'power', 'note']), builder: r.builders?.[0] };
    case 'care':
      return { condition: r.condition, doctors: r.doctors?.slice(0, 4), medicine: r.medicine, total: r.patients.length,
        patients: r.patients.slice(0, 5).map(p => pick(p, ['id','name','state','wounds','bleeding','medicine','bed','treatments'])) };
    case 'training': {
      if (!r.bestFirst?.rows?.length || !r.materialTarget) return;
      const { cols, rows } = r.bestFirst;
      const keys = ['what', 'cost', 'xpEach', 'targetUnits', 'xpPerTargetUnit', 'neededForGoal', 'stockFor'];
      if (!keys.every(k => cols.includes(k))) return;
      return { ...pick(r, ['person', 'level', 'goal', 'xpNeeded', 'xpToday', 'success%', 'materialTarget']),
        estimate: 'Build and dismantle at current rate, gross input before refunds. No travel or failure time.',
        cols: keys, best: rows.slice(0, 3).map(row => keys.map(k => row[cols.indexOf(k)])) };
    }
  }
}

module.exports = { digest };
