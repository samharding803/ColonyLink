# Colony Link

Ask ChatGPT or Claude about your RimWorld colony from the **Chat** button in the game. Check food supplies, troubleshoot a workbench, plan a room or ask the assistant to give orders.

**[Download Colony Link 1.10.6 for RimWorld 1.7](https://github.com/samharding803/ColonyLink/raw/main/Download/ColonyLink-1.10.6.zip)** · [Local reports](#local-reports) · [Troubleshooting](#troubleshooting) · [Multiplayer](#multiplayer)

This mod has had limited testing. Back up saves you care about and try it on a spare colony first.

## Install on Windows with Steam

### 1. Put the mod in the right folder

1. Close RimWorld. Subscribe to [Harmony on Steam](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077) and let Steam finish downloading it.
2. Download **ColonyLink-1.10.6.zip** using the link above. GitHub's green **Code → Download ZIP** button gives you source files without the compiled mod.
3. In Downloads, right-click the ZIP and choose **Extract All**. Open the extracted folder until you see a folder named `ColonyLink`.
4. In your Steam Library, right-click **RimWorld** and choose **Manage → Browse local files**. Open the `Mods` folder.
5. Copy the entire `ColonyLink` folder into `Mods`. If you're updating, move the old copy outside `Mods` first. Keep your `Tools\colony notes.md` file if you created one.

**Check the folder.** Open `Mods\ColonyLink`. You should see `About`, `1.7` and `Tools` together. If you see another `ColonyLink` folder instead, move that inner folder up one level.

```text
RimWorld
└── Mods
    └── ColonyLink
        ├── About\About.xml
        ├── 1.7\Assemblies\ColonyLink.dll
        └── Tools\helper\chat.js
```

### 2. Install Node.js to run the chat helper

On the [Node.js download page](https://nodejs.org/en/download), choose **LTS** and the **Windows Installer (.msi)**. Run the installer with its default settings.

Open the Windows Start menu, type **Command Prompt** and open it. Type `node --version` and press **Enter**. A version number means Windows can find Node.js.

You can use [local reports](#local-reports) without an AI account. Skip to step 4 if that's all you want.

### 3. Choose one assistant and sign in

The mod starts a program on your PC for AI answers. Signing in to a website alone won't set it up. Pick **one** row below. In Command Prompt, run the install command, then close and reopen Command Prompt and run the sign-in command.

| In-game choice | Install once | Sign in |
| --- | --- | --- |
| **ChatGPT** | `npm install -g @openai/codex` | Run `codex` and choose **Sign in with ChatGPT**. |
| **Claude** | `winget install Anthropic.ClaudeCode` | Run `claude` and follow the sign-in prompts. |

Finish signing in with the account you want the game to use. Once the program is ready for a question, you can close it. For other installation options, see the [Codex CLI guide](https://developers.openai.com/codex/cli/) or [Claude Code guide](https://code.claude.com/docs/en/setup).

The in-game chat needs no desktop extension or manual server setup. Skip the desktop app sections in [Tools/SETUP.txt](Tools/SETUP.txt). The separate `colony-link.mcpb` file at the top of the ZIP is for Claude Desktop.

### 4. Enable the mod and test it

1. Start RimWorld, open **Mods** and enable **Harmony** and **Colony Link**. Put Harmony above Colony Link in the active list. Apply the changes and restart RimWorld.
2. Open **Options → Mod settings → Colony Link**. Leave **Allow the assistant to connect** enabled. Turn on **Look only** if you want advice without game orders. Leave **Testing tools** off.
3. Load a test colony. Click **Chat** on the bottom bar. If you set up an assistant, choose it with the switch at the top. It starts on **Claude** by default.
4. Send `/food`. The helper starts automatically. A reply marked **Local** confirms the game and helper can talk to each other. This check uses no model calls.
5. To test your AI sign-in, ask **“What should I prioritize in this colony today, and why?”** Open **Usage** to see the calls and tokens for that answer. “Are you there?” only checks the local connection.

## Troubleshooting

| What you see | What to check |
| --- | --- |
| Colony Link is missing from Mods | Check the three paths in the folder diagram. Look for an extra folder level or the source ZIP. |
| No Chat button | Restart after enabling both mods. Under **Options → Mod settings → Colony Link**, enable **Show the chat window button**. |
| The helper won't start | Check `node --version` in a new Command Prompt and restart RimWorld. If you disabled automatic startup, double-click `Tools\Start chat helper.bat` and keep its window open while playing. |
| Local reports work but AI answers fail | Check the assistant switch. Run `codex` or `claude` in Command Prompt to confirm that the selected program starts and you're signed in. |
| The assistant can read but can't give orders | Check **Look only** in the mod settings. Only the player can change it. Multiplayer also limits some orders. |

## Multiplayer

Everyone needs the same version of Colony Link. Supported orders such as building, work priorities and drafting are shared with other players. Give orders only to your own faction. Leave game speed, trading, caravans and dialogs to the players.

Standing orders, automatic work distribution, battle stations, automatic weapon selection, building designs and confirmed single-stack hauling are single-player features. Multiplayer still needs testing in a live two-player game.

## What gets sent and when

- **Local reports and basic warnings** run on your computer. Up to three recent local replies can accompany your next AI question so the assistant understands follow-ups.
- **AI questions** use the account you signed into. The assistant can receive your message, colony notes, pawn details, warnings and relevant game data. The game connection is local, but the assistant sends requests to its provider. Workshop searches use Steam.
- **Automatic advice and seasonal stories** can also use your plan after you've used chat. Both start off. Check **Alerts → Advice without asking** and **Write the colony's story**. Choose **Ask advice** for a single warning.
- **Usage** shows calls, tokens and response times. Type `/new` to start a fresh conversation while keeping saved colony notes. On Windows, the default data folder is `%LOCALAPPDATA%\ColonyLink`.

See [Tools/SETUP.txt](Tools/SETUP.txt) for standing orders, battle stations, practice saves and base designs.

## Mod monitoring

Use `/health` for mod versions, permissions and grouped log entries, `/mods` for load order, `/bugs` for the current session log and `/doctor` for a read-only command directory check. These reports use no AI calls. While the helper is running, `/watch off` and `/watch on` control local notices. A log warning alone does not establish which mod caused it.

## Local reports

Version 1.10.6 includes the local reports, shorter chat history and multiplayer preview checks. The report shortcuts below run in the local helper without calling the model or issuing game orders. Missing data is reported in chat.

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

### Planning and approvals

The 1.10.6 ZIP includes the matching mod and chat helper. Update both together.

Ask “I just landed, help me set up a base”, “What does stage 2 need?”, “Plan a freezer with power”, “Are we short on wood?” or “Train Lee in construction to level 6”. The helper can gather the relevant facts in one local read before the assistant answers. Site samples still need placement checks. Freezer estimates cover one new cooler and an optional generator. Budget separately for walls, wiring and fuel. Resource estimates separate reserved stacks, loose stock, construction deliveries and pending yields. A projected yield can fall short.

In single-player with orders enabled and god mode off, look for **Game preview only** below the answer. Check the listed steps. Reply **Yes** or **Approved** as your very next message to the same assistant, or use **/cancel**. A bare approval without a current preview sends no orders. For other actions, describe what you want explicitly.

- One preview supports up to six steps involving harvesting, mining, roof areas, building placement or ordering an open design. Designs with furniture transfers or blocked cells need separate handling.
- The helper keeps the approval in memory. It expires after 30,000 game ticks. Switching maps, reloading, intervening messages or changed targets can invalidate it. Accepted orders can still take time to finish. Check **/orders** before retrying partial or uncertain results.
- After an approval with a trackable goal, the helper checks progress locally during idle periods, about every 30 seconds while game ticks advance. **/track** watches the last inspected goal, **/progress** refreshes it and **/untrack** stops alerts. One watch per loaded map lasts up to an hour after the last goal interaction. **/new** clears it. Checks never place orders or call a model. Other alerts and story settings are independent.

The helper reads command names and permissions from the connected game, groups compatible simultaneous reads and sends relevant examples. Tool authors can use `starter-base-plan`, `stage-plan`, `freezer-plan`, `training-plan` and `resource-plan`. For the latter, `need` means extra units beyond unfinished construction. Use `colony_look` for `propose-plan` alone. Only the chat helper submits `execute-plan` after approval.

### Building layouts

Send one layout command at a time in game chat. These previews and their confirmations run locally without model calls.

| Command | Preview |
| --- | --- |
| `/layout pair 5x6` | Bedroom on the left, storeroom on the right, shared wall, two south entrances, bed and shelf |
| `/layout quad 5x6` | Research and bedroom to the north, spare and cooled store to the south, a one-cell hall with two exterior doors, bench, bed and shelf |
| `/layout quad 5x6 wind` | Four rooms plus two opposing turbines east of the building and a conduit between them near the cooler |
| `/layout quad 5x6 wind 119 111` | Same layout pinned to southwest corner x=119, z=111 |

Each room's interior can be 4 to 9 tiles on either side. The generator uses wood for buildings that need a material. Without coordinates it samples sites near beds or a colonist. Try exact coordinates if the search finds no suitable spot. The text drawing faces north. The shell size excludes turbines and wind clearance.

Review the position, costs and warnings. Send **/build-layout** as the very next message to the same assistant to place the previewed orders, or **/cancel** to discard it. A plain Yes cannot order a layout. The preview expires after 30,000 game ticks. The helper reuses the existing build command, including multiplayer synchronization and permission checks. The game rechecks the pinned site, cost and turbine paths before placing anything. If verification is incomplete, inspect the map and **/orders** before trying again.

Version 1.10.6 checks turbine spacing in build orders and approval plans. For aligned vanilla turbines facing each other, leave at least 10 open tiles between their footprints (13 tiles between placement coordinates). The update leaves existing turbines in place.

The generator places blueprints. Check construction, roof coverage, access, power connections and cooler temperature in game. It skips floors, roof orders, batteries and backup generators. Wind power varies.

### Farming and harvest orders

With the 1.10.6 helper and mod, “Can you mark some berries around my base for harvesting?” and “Also mark the healroot near my base for harvest please” go directly to the game. These are real orders. The shortcut looks within 50 tiles of the center of nearby player beds, with a limit of 10 plants for “some” and 100 otherwise. It stops if there is no clear bed cluster. Multiplayer still uses the game's synchronized order path.

For potato, rice or corn requests about rich soil or feeding the colony, the helper can retrieve a crop plan before asking the model. It estimates a minimum field for one growth cycle using full yields and current human food demand. It assumes no cooking bonus, losses or contributions from existing fields. Check current food, access and growing conditions separately. Suggested cells are unverified until the game accepts the zone. Growing zones can be created with sowing and clearing disabled together.

## Command details for tool authors

- `mechanics` reads costs, construction requirements and wind obstruction. `resource-report` separates stored, reserved, forbidden and loose units. It excludes whole reserved stacks from the available count.
- `diagnose-pawn` checks health, treatment, work restrictions and age milestones. Specify an ID for ambiguous names. `care` with a `condition` filter also finds treated illnesses. `diagnose-production`, `diagnose-power`, `temperature-report`, `emergency-report`, `prepare-for-winter` and `optimize-storage` are read-only.
- `train-skill` accepts a skill, pawn ID and target level. Use `progressOnly: true` to skip ranking construction jobs. `training` accepts `material` such as `WoodLog` and a ranking method in `by`. Choose `material` for XP per gross unit, `silver` for XP per expected net silver lost, `hour` for XP per work hour, or `least` and `fastest` for whole cycles to the requested level. Estimates omit walking, failures and future changes in learning speed.
- `construction-plan` combines `ready` with training suggestions when skill is missing. Pass a planned connection cell `x,z` for the whole request. Check separate sites individually. Grid margins include a scenario excluding current solar and wind output. They cannot guarantee placement or future generation.
- `harvest-nearest` accepts a colonist `id` or an `x,z` pair as the search center. It does not assign a worker.
- `haul-to-storage` inspects loose stacks. Give a specific worker `id` and destination `to` such as `zone#7` to request a single-use plan. Use `frozen: true` for cells at or below 0 °C. Only send `haul-confirm` with that plan after the player agrees. The game checks the plan again, including its 1,800-tick lifetime. This queues at most one whole stack in single-player with orders enabled.
- Tracked in-game orders accept an optional `args.requestId` of 1–64 ASCII letters, digits, dashes or underscores. Reuse is rejected within the last 128 tracked orders of the loaded game. Check `order-status` with `receipt` before retrying. Submitted and accepted orders can still fail. Exact single moves, drafting and identifiable deliveries have completion checks. Other outcomes can remain unverified. A batch can have partial effects.

## Usage and offline tests

The helper keeps up to 2,000 usage records in `chat/usage.json` under the Colony Link data folder. New usage entries omit question text. The assistant session and chat history are separate. The usage report combines activity across maps and omits chat text and scope IDs. Ratings are manual. Call counts can be estimates when the assistant log is unavailable. Repeated reads count matching tool requests within one turn.

Run `pwsh -NoProfile -File Tests/run.ps1` from the repository root with Node 24 and PowerShell 7. The offline suite checks JavaScript, routing, summaries, request parsing, calculations and simulated order outcomes. It launches neither RimWorld nor an AI client.

Run `node Tests/replay.js` for the bundled questions, or pass a local JSON file with an array of cases. Each case has a `question`, optional `reads` keyed by command name, and optional expected `route` (`local`, `assisted` or `model`) and `contains` text. Replay measures simulated routing and payload sizes. Live response time, multiplayer synchronization and game behavior still need in-game testing.

## Build it yourself

Needs the .NET 10 SDK and your own copy of RimWorld 1.7.

```
cd Source
dotnet build -c Release -o ../1.7/Assemblies -p:RimWorldDir="C:\Program Files (x86)\Steam\steamapps\common\RimWorld"
```

## License

The code is under the [MIT license](LICENSE). RimWorld, its names and its game data belong to Ludeon Studios, and the license does not cover them. This is a fan project and is not connected to Ludeon Studios, Anthropic or OpenAI.

