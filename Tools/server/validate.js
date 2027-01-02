'use strict';

const object = x => x !== null && typeof x === 'object' && !Array.isArray(x);
const schema = {
  'layout-plan': 'kind w h wind x z',
  'crop-plan': 'plant x z',
  'starter-base-plan': 'progressOnly',
  'stage-plan': 'stage name',
  'freezer-plan': 'stage x z progressOnly',
  'training-plan': 'id skill level material by progressOnly',
  'resource-plan': 'what need x z',
  'propose-plan': 'steps',
  draft: 'id ids on fire requestId',
  move: 'id moves x z draft near queue requestId',
  order: 'id ids on x z choose queue requestId',
  care: 'condition',
  things: 'group find x z x2 z2 forbidden count near limit',
  'harvest-nearest': 'find count want id x z radius nearBase preview requestId',
  training: 'id level material by what limit',
  'train-skill': 'id skill level material by what limit progressOnly',
  'resource-report': 'what need',
  mechanics: 'what stuff',
  'optimize-storage': 'limit',
  'emergency-report': 'limit',
  food: 'summary',
  'haul-to-storage': 'find to id limit frozen',
  'haul-confirm': 'plan requestId',
  'order-status': 'receipt',
  'construction-plan': 'what list stuff count x z',
  ready: 'what list stuff count x z',
  'diagnose-pawn': 'id work baby',
  'diagnose-production': 'find limit',
  'diagnose-power': 'limit',
  'temperature-report': 'id x z limit',
  'prepare-for-winter': 'days',
};
const required = {
  'crop-plan': 'plant', def: 'def',
  'stage-open': 'name', 'stage-add': 'stage', remember: 'text', designate: 'order', 'area-edit': 'area',
  mechanics: 'what', 'train-skill': 'skill', 'resource-report': 'what',
  'haul-to-storage': 'find', 'haul-confirm': 'plan', order: 'choose',
};
const actions = new Set(['draft','move','order','harvest-nearest','haul-confirm']);
const nonempty = s => typeof s === 'string' && !!s.trim();
const cell = x => Number.isInteger(x.x) && Number.isInteger(x.z);
function checkAction(cmd, args) {
  if (cmd === 'draft' || cmd === 'order') {
    const ids = args.ids ?? args.id;
    if ((args.ids !== undefined && args.id !== undefined) ||
        !(nonempty(ids) || (Array.isArray(ids) && ids.length && ids.every(nonempty))))
      throw Error(cmd + ' needs one id or a nonempty list of ids');
  }
  if (cmd === 'order' && (!nonempty(args.choose) || (args.on !== undefined ?
      !nonempty(args.on) || args.x !== undefined || args.z !== undefined : !cell(args))))
    throw Error('order needs choose and a target (on or x and z)');
  if (cmd === 'move') {
    const list = args.moves ?? [args];
    if ((args.moves !== undefined && (args.id !== undefined || args.x !== undefined || args.z !== undefined)) ||
        !Array.isArray(list) || !list.length || list.some(x => !object(x) || !nonempty(x.id) || !cell(x)))
      throw Error('move needs id, x and z for each move');
  }
  for (const key of cmd === 'draft' ? ['on','fire'] : ['queue','draft','near']) {
    if (args[key] !== undefined && typeof args[key] !== 'boolean') throw Error(key + ' must be boolean');
  }
}
// Generated from help on connection. The mod remains authoritative for permissions.
function catalog(raw) {
  const flags = new Map();
  if (!raw) return flags;
  for (const [i, group] of raw.split('|').entries())
    for (const name of group.split(' ').filter(Boolean)) flags.set(name, i === 1);
  return flags;
}
const registry = catalog(process.env.COLONYLINK_COMMANDS);
const aliases = { people: 'pawns', colonists: 'pawns', 'growing-zones': 'zones' };
const supportsPreview = new Set(['harvest-nearest','designate','build','build-area','copy-area','floor','install','undo','slaughter-set','mod-set']);
function one(x, reading) {
  if (!object(x) || typeof x.cmd !== 'string' || !x.cmd.trim()) throw Error('Each command needs a cmd string.');
  const alias = reading && Object.hasOwn(aliases,x.cmd) && !registry.has(x.cmd);
  const cmd = alias ? aliases[x.cmd] : x.cmd;
  if (cmd === 'execute-plan') throw Error('Only the in-game player can confirm the displayed proposal.');
  if (registry.size && !registry.has(cmd) && !cmd.startsWith('test-'))
    throw Error(cmd === 'grow' ? 'Use zones to inspect growing zones. Use zone-create to create one.' : 'Unknown command. Use colony_help with find.');
  if (reading && (actions.has(cmd) || registry.get(cmd))) throw Error(cmd + ' is an order. Use colony_order even for preview:true.');
  const extra = Object.keys(x).filter(k => !['cmd','args'].includes(k));
  const allowed = Object.hasOwn(schema, cmd) ? schema[cmd].split(' ') : null;
  // Only repair flat arguments for explicitly listed reads. Never rewrite a mutation.
  if (extra.length && (!reading || x.args !== undefined || !allowed || !extra.every(k => allowed.includes(k))))
    throw Error('Put command fields inside args, for example {"cmd":"things","args":{"group":"items"}}.');
  let args = extra.length ? Object.fromEntries(extra.map(k => [k, x[k]])) : x.args === undefined ? {} : x.args;
  if (!object(args)) throw Error(cmd + ' needs an args object.');
  if (alias && x.cmd === 'colonists') {
    if (args.who !== undefined && args.who !== 'colonists') throw Error('Conflicting colonist filter');
    args = { ...args, who:'colonists' };
  }
  if (reading && cmd==='def' && args.thing!==undefined && args.def===undefined) {
    const {thing,...rest}=args;
    args={...rest,def:thing};
  }
  if (cmd==='zone-create') {
    for (const flag of ['sow','cut']) if (args[flag]!==undefined && (args.type!=='grow' || typeof args[flag]!=='boolean'))
      throw Error('sow and cut require booleans on a growing zone');
    if (args.preview) throw Error('Use crop-plan for site checks. zone-create places a zone directly.');
  }
  if (args.preview !== undefined && typeof args.preview !== 'boolean') throw Error('preview must be boolean');
  if (args.preview && !supportsPreview.has(cmd)) throw Error(cmd + ' does not support preview');
  if (cmd === 'propose-plan') {
    if (!reading || !Array.isArray(args.steps) || !args.steps.length || args.steps.length > 6)
      throw Error('Use colony_look propose-plan with 1–6 steps');
    for (const step of args.steps) {
      if (!['harvest-nearest','designate','area-edit','build','design-build'].includes(step?.cmd) ||
          !object(step.args) || Object.keys(step).some(k=>!['cmd','args'].includes(k)) ||
          'preview' in step.args || 'requestId' in step.args) throw Error('Invalid plan step. Use {cmd,args} without preview or requestId.');
    }
  }
  if (cmd==='layout-plan') {
    if (!['pair','quad'].includes(args.kind) || ['w','h'].some(k=>args[k]!==undefined &&
        (!Number.isInteger(args[k]) || args[k]<4 || args[k]>9)) ||
        (args.wind!==undefined && typeof args.wind!=='boolean') || (args.wind && args.kind!=='quad') ||
        (args.x===undefined)!==(args.z===undefined)) throw Error('Use pair or quad, w and h 4-9, optional x,z and wind for quad');
  }
  if (cmd === 'build') {
    if ('layout' in args) throw Error('Only the player can confirm a generated layout in chat.');
    const items = args.items === undefined ? [args] : args.items;
    if (!Array.isArray(items) || !items.length || items.some(i=>!object(i) || !nonempty(i.def) || !cell(i)))
      throw Error('Each building requires def, x and z');
  }
  if (['crop-plan','resource-plan','freezer-plan','construction-plan','ready','temperature-report'].includes(cmd) &&
      (args.x === undefined) !== (args.z === undefined)) throw Error('Supply both x and z');
  if (args.requestId !== undefined && (!nonempty(args.requestId) || !/^[a-z0-9_-]{1,64}$/i.test(args.requestId)))
    throw Error('requestId needs 1 to 64 letters, digits, underscores or dashes');
  if (actions.has(cmd)) checkAction(cmd, args);
  if (allowed) {
    for (const [k, v] of Object.entries(args)) {
      if (!allowed.includes(k)) throw Error(cmd + ' accepts ' + allowed.join(', '));
      if (['x','z','x2','z2','level','limit','need','stage'].includes(k) && !Number.isInteger(v)) throw Error(k + ' must be an integer');
      if (['preview','baby','forbidden','frozen','summary','progressOnly','nearBase'].includes(k) && typeof v !== 'boolean') throw Error(k + ' must be boolean');
      if (['what','material','stuff','by','skill','group','requestId','plan','receipt','condition'].includes(k) &&
          (typeof v !== 'string' || !v.trim())) throw Error(k + ' must be a nonempty string');
    }
    if (args.count !== undefined && (cmd === 'things' ? typeof args.count !== 'boolean' : !(Number.isInteger(args.count) && args.count > 0)))
      throw Error('count must be ' + (cmd === 'things' ? 'boolean' : 'a positive integer'));
  }
  if (Object.hasOwn(required, cmd) && !args[required[cmd]]) throw Error(cmd + ' requires ' + required[cmd]);
  if (['ready','construction-plan'].includes(cmd) && !args.what && !(Array.isArray(args.list) && args.list.length))
    throw Error(cmd + ' requires what or a nonempty list');
  if (cmd === 'harvest-nearest' && ((args.x === undefined) !== (args.z === undefined) || (args.x !== undefined && args.id !== undefined)))
    throw Error('harvest-nearest accepts id or both x and z, never both forms');
  return { cmd, args };
}
function validate(input, reading) {
  if (!object(input)) throw Error('Expected a command object.');
  const { stopOnError, ...request } = input;
  if (stopOnError !== undefined && typeof stopOnError !== 'boolean') throw Error('stopOnError must be boolean');
  if (request.cmds === undefined) return { ...one(request, reading), lookOnly: reading };
  if (Object.keys(request).length !== 1 || !Array.isArray(request.cmds) || !request.cmds.length || request.cmds.length > 100)
    throw Error('Use cmds alone with 1–100 commands. Each entry is {cmd, args}.');
  const cmds = request.cmds.map(x => one(x, reading));
  const ids = cmds.map(x => x.args.requestId).filter(Boolean);
  if (new Set(ids).size !== ids.length) throw Error('duplicate requestId within batch');
  return { cmds, lookOnly: reading, stopOnError: !reading && stopOnError !== false };
}
module.exports = { validate, catalog };
