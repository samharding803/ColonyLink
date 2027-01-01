# Colony Link

A RimWorld 1.7 mod that lets an AI helper, Claude or ChatGPT, see your colony and help you run it from a chat window inside the game.

It is a home-made mod that has had little testing. Try it on a throwaway colony first, and back up saves you care about.

## What it does

- **Chat in the game.** Ask how the colony is doing, what to build next, or have it give orders: building, zones, bills, work, drafting and more.
- **Plays by your rules.** It can only do what you could do by hand, and it cannot see what you cannot see. A "look only" switch takes away its orders.
- **Warns you by itself.** The mod watches for trouble such as fires, low food and bleeding. This uses nothing of your AI plan.
- **Does routine work.** Standing orders, work spread, battle stations, practice copies for raids, and room designs on the map.
- **Shows what it uses.** The Usage button shows model calls, tokens and answer times.
- **Multiplayer.** With the Multiplayer mod it gives orders for your own colony only. This part is new and has not been proven in a real two-player game.

## Local reports (source build only)

The 1.10.0 download below predates these changes. Use a build of the current source with its matching Tools folder. The shortcuts run in the local helper without calling the model or issuing game orders. Missing data is reported in chat.

| Shortcut | What you get |
| --- | --- |
| `/brief` | Food, power and up to three leading risks in one batch |
| `/food` | Pooled food days for people, dietary gaps, animal sharing and spoilage scenarios |
| `/power` | Separate grids, deficits, unpowered loads and battery hours at current draw |
| `/winter` | Food for the next 15 days, clothing, beds and heaters |
| `/medical` | Patients on the urgent care and immunity list |
| `/risks` | Visible enemies, home fires, available defenders and urgent patients |
| `/temperature` | Room temperatures and roof gaps, sorted by distance from 21 °C |
| `/production` | Sample of bills with bench, worker and ingredient checks |
| `/storage` | Stockpile space and rejected items |
| `/orders` | Recent tracked orders on this map and their status |
| `/usage` | Calls, token counts, timings and local versus assisted answers |
| `/correct` and `/wrong` | Rate the last question in this loaded map, skipping usage reports |

### How the helper answers

- Short questions such as “Would potatoes block a wind turbine?” can use the loaded game definitions. These include definition patches. Mods that change behavior at runtime can still affect the result. The separate vanilla reference remains available for general rules.
- For “How is our colony doing?” the helper collects three reports in one local request. More complex questions can go to the assistant with a compact report already attached. The full tools remain available. Lists can be sampled, and omitted counts or report totals show the limits.
- Reports use new reads. For consecutive reports in the same assistant session the helper can send just the changes twice before sending a full report again. It resets the comparison after a map or save change, a rewind, a new chat or a long gap. Up to three recent local replies can accompany a follow-up. Pending warnings stay visible.
- Food days use current consumption and reachable food allowed for at least one resident. They exclude future harvests, nursing and cooking gains. A pooled estimate cannot guarantee enough food for every diet. The food report, checkup, winter plan and food warnings share the same calculation within a game frame and tick.

### Command details for tool authors

- `mechanics` reads costs, construction requirements and wind obstruction. `resource-report` separates stored, reserved, forbidden and loose units. It excludes whole reserved stacks from the available count.
- `diagnose-pawn` checks health, treatment, work restrictions and age milestones. Specify an ID for ambiguous names. `care` with a `condition` filter also finds treated illnesses. `diagnose-production`, `diagnose-power`, `temperature-report`, `emergency-report`, `prepare-for-winter` and `optimize-storage` are read-only.
- `train-skill` accepts a skill, pawn ID and target level. Use `progressOnly: true` to skip ranking construction jobs. `training` accepts `material` such as `WoodLog` and a ranking method in `by`. Choose `material` for XP per gross unit, `silver` for XP per expected net silver lost, `hour` for XP per work hour, or `least` and `fastest` for whole cycles to the requested level. Estimates omit walking, failures and future changes in learning speed.
- `construction-plan` combines `ready` with training suggestions when skill is missing. Pass a planned connection cell `x,z` for the whole request. Check separate sites individually. Grid margins include a scenario excluding current solar and wind output. They cannot guarantee placement or future generation.
- `harvest-nearest` accepts a colonist `id` or an `x,z` pair as the search center. It does not assign a worker.
- `haul-to-storage` inspects loose stacks. Give a specific worker `id` and destination `to` such as `zone#7` to request a single-use plan. Use `frozen: true` for cells at or below 0 °C. Only send `haul-confirm` with that plan after the player agrees. The game checks the plan again, including its 1,800-tick lifetime. This queues at most one whole stack in single-player with orders enabled.
- Tracked in-game orders accept an optional `args.requestId` of 1–64 ASCII letters, digits, dashes or underscores. Reuse is rejected within the last 128 tracked orders of the loaded game. Check `order-status` with `receipt` before retrying. Submitted and accepted orders can still fail. Exact single moves, drafting and identifiable deliveries have completion checks. Other outcomes can remain unverified. A batch can have partial effects.

### Usage and offline tests

The helper keeps up to 2,000 usage records in `chat/usage.json` under the Colony Link data folder. New usage entries omit question text. The assistant session and chat history are separate. The usage report combines activity across maps and omits chat text and scope IDs. Ratings are manual. Call counts can be estimates when the assistant log is unavailable. Repeated reads count matching tool requests within one turn.

Run `pwsh -NoProfile -File Tests/run.ps1` from the repository root with Node 24 and PowerShell 7. The offline suite checks JavaScript, routing, summaries, request parsing, calculations and simulated order outcomes. It launches neither RimWorld nor an AI client.

Run `node Tests/replay.js` for the bundled questions, or pass a local JSON file with an array of cases. Each case has a `question`, optional `reads` keyed by command name, and optional expected `route` (`local`, `assisted` or `model`) and `contains` text. Replay measures simulated routing and payload sizes. Live response time, multiplayer synchronization and game behavior still need in-game testing.

## Install (Windows)

1. Download [ColonyLink-1.10.0.zip](https://github.com/samharding803/ColonyLink/raw/main/Download/ColonyLink-1.10.0.zip) and close RimWorld. Its newest parts have only been checked outside the game so far.
2. Copy the `ColonyLink` folder from the zip into RimWorld's `Mods` folder. In Steam: right-click RimWorld > Manage > Browse local files.
3. Subscribe to [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077). In the game, turn on Harmony first, then Colony Link, and restart.
4. For the chat, install [Node.js](https://nodejs.org) and either Claude Code or Codex, and sign in with your own account.
5. Press **Chat** in the bottom bar and write something.

Use that zip and not "Code > Download ZIP" on this page, which is the source and does not run by itself.

More is in [Tools/SETUP.txt](Tools/SETUP.txt).

## What gets sent

The mod itself talks only to this computer. When you write in the chat, your question and what the helper looks up in the game go to Claude or ChatGPT through your own account. Nothing is sent before you write for the first time. Searching for mods uses the Steam Workshop.

## Build it yourself

Needs the .NET 10 SDK and your own copy of RimWorld 1.7.

```
cd Source
dotnet build -c Release -o ../1.7/Assemblies -p:RimWorldDir="C:\Program Files (x86)\Steam\steamapps\common\RimWorld"
```

## License

The code is under the [MIT license](LICENSE). RimWorld, its names and its game data belong to Ludeon Studios, and the license does not cover them. This is a fan project and is not connected to Ludeon Studios, Anthropic or OpenAI.
