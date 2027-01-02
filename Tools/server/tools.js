// The tools the assistant sees. Few tools with short descriptions keep every chat cheaper.
'use strict';
const { spawn } = require('child_process');
const { send, tailLog, readPicture } = require('./link');
const reference = require('./reference');
const { validate } = require('./validate');
// Each helper connector has a single immutable map scope. Once rejected, it cannot recover in this turn.
let stale=false;
async function scopedSend(body) {
  if (stale) throw Error('Map changed. Stop and request a fresh player turn.');
  const text=await send(body);
  if (process.env.COLONYLINK_SCOPE && text.includes('colony or map changed')) {
    const response=JSON.parse(text);
    stale=[response,...(response.results || [])].some(r=>r.error?.includes('colony or map changed'));
    if (stale) throw Error('Map changed. Stop, check for partial effects before retrying, and request a fresh player turn.');
  }
  return text;
}
const dispatch = require('./batch').batcher(scopedSend);

const call = {
  type: 'object',
  properties: {
    cmd: { type: 'string', description: 'command name' },
    args: { type: 'object', description: 'its arguments' },
    cmds: {
      type: 'array', maxItems: 100, description: 'several at once, instead of cmd',
      items: { type: 'object', properties: { cmd: { type: 'string' }, args: { type: 'object' } }, required: ['cmd'] },
    },
  },
};

const LOOK = `Read the RimWorld game without changing it. Use {cmd,args} or {cmds:[{cmd,args}]}. Use the smallest relevant query. Exact arguments: colony_help.
Plans: starter-base-plan {}, stage-plan {stage}, freezer-plan {stage?}, training-plan {id?,skill?,level?}, resource-plan {what,need?}. In game propose-plan {steps:[{cmd,args}]} previews a pending plan. Only the player can execute it.
Prefer compact reads: mechanics (live def), resource-report, train-skill, construction-plan, prepare-for-winter, diagnose-pawn, diagnose-production, diagnose-power, temperature-report, emergency-report, optimize-storage, haul-to-storage (plan only), order-status (receipt).
Commands: checkup (how the colony is doing, worst first) food (stock, use, crops) ready (can this be built now) training (construction experience for least material) gear-best (stock against what people have) usage (tokens of the game chat) memory (your notes about this colony) standing (orders the mod carries out by itself) goal crew (best spread of work, gaps) stations (saved battle stations) trade-list (what to sell and buy with every trader) story (the history book and its facts) | designs (the open design and saved ones) design-spot (free places for a building) stages (the growing base plan) | overview status changes events letters deaths alert-info | pawns pawn care animals social mood gear | map cell things thing rooms heat (does a room hold heat, forecast with fires) power soil zones orders plans | stock bills recipes settings work schedule assign surgeries | combat aim sight cover (compare shooting spots: range, cover, hit chance) raid-plan (who attacks, how, and where to stand) raid-review (after a fight) raid-replay (who stood where, and what went wrong) raid-routes (where attackers would come in) menu gizmos | research factions quests quest-people ideo | buildable defs def | traders trade load-list | world world-tile world-find world-object world-info caravans | start new-game-options (new games) | windows panel (any open window or side panel as text) | wait (until something happens) | storyteller saves selected errors | mods (running, or installed) mod (one mod and what it adds) mod-search mod-info (Steam Workshop) mod-downloads mod-lists (of each colony, with changes) save-mods (does a save still fit) mod-errors (which mod is behind an error); these work at the main menu too
Positions are x,z; north is larger z. Everything the player cannot see is left out.`;

const ORDER = `Give orders in the RimWorld game, only what a player could do by hand. Exact arguments: colony_help.
Use {cmd,args}. Send harvest-nearest previews here with preview:true. A receipt is not proof of completion. Use order-status before retry. haul-confirm {plan} only after explicit confirmation of a haul-to-storage plan.
Commands: remember forget (notes about this colony for later sessions) speak-up (warnings on or off) link-settings (the mod's settings) goal-set | story-set story-add (the history book of the colony) | design (draw a room with cost and tips first) design-edit design-build design-save design-drop stage-add stage-open stage-remove (a base plan that grows in stages) | standing-set standing-remove (work the mod does by itself: keep a stock, chop, mine, hunt, cut blight, allow drops, warn) crew-set (spreads the work, also by itself) weapons-best | station-set station-go station-end station-clear station-remove raid-replay-show | pause play tick (runs, then pauses; until:[...] stops earlier) hold look-at select map-switch tab | harvest-nearest (finds and orders ripe plants) designate undo build build-area copy-area floor install zone-create zone-edit zone-set area-edit plan-set | draft move attack stop order (right-click menu) equip wear drop | gizmo target world-target | work-set schedule-set assign-set pawn-set policy-set owner-set prisoner surgery-set rename banish | bill-set bill-copy bill-move bill-remove storage-set storage-link slaughter-set | research-set quest-accept letter dialog | trade-list-set trade-fill trade-set trade-accept trade-cancel | caravan-form load-set caravan-menu caravan-go | role-set ritual | windows: press window-set window-close menu-choose | new-game new-game-set start-people world-pick load-game save storyteller-set quit | mod-install mod-remove mod-set save-delete (the player clicks yes for these) mod-list-save | practice (exact copy of the colony to try things on; the player clicks yes) practice-raid practice-keep practice-end | only while the player has testing tools on (status shows testing): test-event test-spawn test-person test-research test-build
Confirm with the player first when something cannot be undone. Use preview:true where a command has it, and undo when a batch went wrong.`;

// The in-game helper already sends topic-specific guidance. Keep the complete command
// index and safety instructions, and leave longer examples for standalone clients.
function description(text) {
  if (!process.env.COLONYLINK_SCOPE) return text;
  return text.replace(/^Commands: .+$/m, line => line.replace(/ \([^()]*\)/g, ''));
}

const tools = [
  { name: 'colony_look', title: 'Look at the colony', description: description(LOOK), inputSchema: call, annotations: { readOnlyHint: true, openWorldHint: false } },
  { name: 'colony_order', title: 'Give orders in the colony', description: description(ORDER), inputSchema: { ...call, properties: { ...call.properties, stopOnError: { type: 'boolean', description: 'stop a list at the first problem, default true' } } }, annotations: { readOnlyHint: false, destructiveHint: true, openWorldHint: false } },
  { name: 'colony_help', title: 'Command help', description: 'Exact arguments of the game commands. Give name for one command, names for several at once, or find for a word such as "zone".', inputSchema: { type: 'object', properties: { name: { type: 'string' }, names: { type: 'array', items: { type: 'string' } }, find: { type: 'string' } } }, annotations: { readOnlyHint: true, openWorldHint: false } },
  { name: 'colony_reference', title: 'RimWorld reference', description: 'RimWorld 1.7 stats and how things work, with all five DLCs: gear, buildings, drugs, body_parts, genes, abilities (psycasts), mechs_and_entities, ideology, permits, health_conditions and more. Works with the game closed. Look here before guessing or searching the web. find: names such as ["cow","rifle"]; topic: wind turbine clearance, mods (choosing and changing mods), standing orders, practice copies, battle stations, raid replay, work spread, trade list, colony goals, base design, growing base, veteran (tactics and priorities checked in the game code), raid size, kill boxes, cover, fire, infestations, roofs, temperature, rooms, mood, prisoners, disease, cooking, quality, animals, trade, titles, anomaly, mechanitors, children, genes, gravships, psycasts, ideoligions. With nothing it lists the tables and topics. If the running game (command def) says otherwise, trust the game.', inputSchema: { type: 'object', properties: { find: { type: 'array', items: { type: 'string' } }, topic: { type: 'string' }, table: { type: 'string', description: 'search one table only' }, all: { type: 'boolean', description: 'the whole table' }, dlc: { type: 'string', enum: ['Core', 'Royalty', 'Ideology', 'Biotech', 'Anomaly', 'Odyssey'] }, sort: { type: 'string', description: 'a column name' }, high: { type: 'boolean', description: 'highest first' }, limit: { type: 'integer', minimum: 1, maximum: 200 } } }, annotations: { readOnlyHint: true, openWorldHint: false } },
  { name: 'colony_chat', title: 'In-game chat', description: 'The chat window inside RimWorld. Give say to write to the player, wait (1-50 seconds) to wait for what they write, or both. Only wait in a loop when the player asked you to listen in the game.', inputSchema: { type: 'object', properties: { say: { type: 'string' }, wait: { type: 'integer', minimum: 1, maximum: 50 } } }, annotations: { readOnlyHint: true, openWorldHint: false } },
  { name: 'colony_picture', title: 'Picture of the game', description: 'A picture of the game window. Costs more than text, so use it only when text is not enough.', inputSchema: { type: 'object', properties: {} }, annotations: { readOnlyHint: true, openWorldHint: false } },
  { name: 'colony_health', title: 'Mod health', description: 'Read local mod versions, action permissions and grouped error and lag counts. Log counts cover this process, not necessarily the current save.', inputSchema: {type:'object',properties:{},additionalProperties:false}, annotations:{readOnlyHint:true,openWorldHint:false} },
  { name: 'colony_log', title: 'Game log', description: 'The end of the game log file, also after a crash. While the game runs, the errors command is shorter.', inputSchema: { type: 'object', properties: { lines: { type: 'integer', minimum: 1, maximum: 300 }, find: { type: 'string' } } }, annotations: { readOnlyHint: true, openWorldHint: false } },
  { name: 'colony_start', title: 'Start RimWorld', description: 'Start RimWorld through Steam. It then stops at the main menu; use saves and load-game.', inputSchema: { type: 'object', properties: {} }, annotations: { readOnlyHint: false, destructiveHint: false, openWorldHint: false } },
];

// Set for a turn the player did not ask for: the assistant may look and take notes, nothing else.
const onlyLook = process.env.COLONYLINK_ONLY_LOOK === '1';
const NOTES = ['remember', 'forget'];

const need = (ok, message) => { if (!ok) throw new Error(message); };

async function game(a, lookOnly) {
  a = validate(a, lookOnly);
  need(!onlyLook || lookOnly || (a.cmds ? a.cmds.map((c) => c && c.cmd) : [a.cmd]).every((c) => NOTES.includes(c)), 'The player has not asked for anything yet, so no orders now. Offer it, and do it when they say yes.');
  const list = a.cmds || [a];
  if (list.some(x => x.cmd === 'propose-plan'))
    need(!onlyLook && !!process.env.COLONYLINK_METRICS && !!process.env.COLONYLINK_SCOPE && !a.cmds,
      'Propose a single plan outside a batch, in a player-initiated chat turn.');
  return dispatch(a);
}

const run = {
  colony_look: (a) => game(a, true),
  colony_order: (a) => game(a, false),
  colony_help: (a) => {
    const name=k=>k==='people'||k==='colonists'?'pawns':k;
    const args={...a};
    if (args.name) args.name=name(args.name);
    if (Array.isArray(args.names)) args.names=[...new Set(args.names.map(name))];
    return scopedSend({cmd:'help',args,noNews:true});
  },
  async colony_reference(a) { return reference.find(a); },
  async colony_chat(a) {
    need(!onlyLook, 'Just answer; your answer is shown in the game.');
    need(a.say || a.wait, 'Give say or wait.');
    const cmds = [];
    if (a.say) cmds.push({ cmd: 'say', args: { text: a.say } });
    if (a.wait) cmds.push({ cmd: 'listen', args: { seconds: a.wait } });
    return send({ cmds });
  },
  async colony_picture() {
    const answer = JSON.parse(await send({ cmd: 'picture', noNews: true }));
    if (!answer.ok) throw new Error(answer.error);
    return { image: readPicture(answer.result.file) };
  },
  async colony_health() { return require('./monitor').report('/health'); },
  async colony_log(a) { return tailLog(Math.min(Math.max(a.lines || 60, 1), 300), a.find) || 'Nothing found.'; },
  async colony_start() {
    need(!onlyLook, 'Not now.');
    try { await send({ cmd: 'status' }, 3000); return '{"ok":true,"result":"RimWorld is already running."}'; } catch { /* not running */ }
    need(process.platform === 'win32', 'This can only start RimWorld on Windows.');
    spawn('explorer.exe', ['steam://rungameid/294100'], { detached: true, stdio: 'ignore' }).unref();
    return '{"ok":true,"result":"Steam was asked to start RimWorld. Try status in about a minute."}';
  },
};

module.exports = { tools, run };
