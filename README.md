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

## Install (Windows)

1. Download [ColonyLink-1.10.1.zip](https://github.com/samharding803/ColonyLink/raw/main/Download/ColonyLink-1.10.1.zip) and close RimWorld. Its newest parts have only been checked outside the game so far.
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
