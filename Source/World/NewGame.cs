using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    public static partial class WorldCommands
    {
        // ---- a new game ----
        [Command("new-game", "open the new colony pages from the main menu, starting with the scenario; then read them with windows and use press", "Act", Menu = true)]
        public static object NewGame(Args a)
        {
            if (Current.ProgramState != ProgramState.Entry)
                throw new InvalidOperationException("this only works from the main menu");
            if (Find.WindowStack.Windows.Any(w => w is Page))
                throw new InvalidOperationException("a page is already open");
            Find.WindowStack.Add(new Page_SelectScenario());
            return Screens.After();
        }

        [Command("start", "the new game being set up: scenario, storyteller, landing site and the starting people with skills, traits, health and work they cannot do", "Read", Menu = true)]
        public static object Start(Args a)
        {
            if (Current.ProgramState == ProgramState.Playing || Current.Game == null)
                throw new InvalidOperationException("no new game is being set up");
            Game g = Current.Game;
            GameInitData d = g.InitData;
            var r = new Row
            {
                ["scenario"] = g.Scenario?.name,
                ["about"] = Kit.Try(() => Kit.Clean(g.Scenario?.GetFullInformationText())),
                ["storyteller"] = g.storyteller?.def?.label,
                ["difficulty"] = g.storyteller?.difficultyDef?.label,
                ["world"] = g.World?.info?.name
            };
            if (d == null)
                return r;
            r["landing"] = d.startingTile.Valid ? Kit.At(d.startingTile) : null;
            r["permadeath"] = d.permadeath;
            r["starting"] = d.startingPawnCount;
            r["people"] = d.startingAndOptionalPawns.Select((p, i) =>
            {
                Row x = PawnCommands.Sheet(p, new HashSet<string> { "bio", "skills", "health", "gear" });
                x["n"] = i;
                x["goes"] = i < d.startingPawnCount;
                x["brings"] = d.startingPossessions.TryGetValue(p, out var b) ? b.Select(t => (object)(t.Count + " " + t.ThingDef.label)).ToList() : null;
                return (object)x;
            }).ToList();
            r["nobodyCan"] = Kit.Try(() => StartingPawnUtility.RequiredWorkTypesDisabledForEveryone().Select(w => (object)w.labelShort).ToList());
            return r;
        }

        [Command("start-people", "choose starting people, as on the Create Characters page {reroll?: n, or swap?: [n,n] to change who goes}", "Act", Menu = true)]
        public static object StartPeople(Args a)
        {
            GameInitData d = Current.ProgramState == ProgramState.Entry ? Current.Game?.InitData : null;
            var page = Find.WindowStack.WindowOfType<Page_ConfigureStartingPawns>();
            if (d == null || page == null)
                throw new InvalidOperationException("the Create Characters page is not open");
            int n(object o)
            {
                int i = ToInt(o);
                return i >= 0 && i < d.startingAndOptionalPawns.Count ? i : throw new ArgumentException("no person " + i);
            }

            if (Has(a, "reroll"))
            {
                int i = n(a["reroll"]);
                StartingPawnUtility.RandomizePawn(i);
                page.SelectPawn(d.startingAndOptionalPawns[i]);
            }
            else
            {
                var p = Items(a.TryGetValue("swap", out object raw) ? raw : throw new ArgumentException("give reroll or swap"));
                if (p.Count != 2)
                    throw new ArgumentException("swap needs two numbers");
                int x = n(p[0]), y = n(p[1]);
                if (x > y)
                    (x, y) = (y, x);
                var l = d.startingAndOptionalPawns;
                void Move(int f, int t)
                {
                    StartingPawnUtility.ReorderRequests(f, t);
                    Pawn q = l[f];
                    l.Insert(t, q);
                    l.RemoveAt(f < t ? f : f + 1);
                }

                if (x != y)
                {
                    Move(y, x);
                    if (y - x > 1)
                        Move(x + 1, y + 1);
                }
            }

            return Start(a);
        }
    }
}
