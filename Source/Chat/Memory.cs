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

    // Notes about one colony that last between play sessions. They are kept in a file on this computer, not in the save.
    public static class Memory
    {
        sealed class Entry
        {
            public int N, Tick;
            public string Kind, Date, Text;
        }

        static readonly string[] Kinds = { "goal", "plan", "advice", "likes", "mods", "fact", "happened" };
        const int MostNotes = 60, MostEvents = 40, Longest = 500;
        static readonly List<Entry> notes = new List<Entry>();
        static Game game;
        static string colony;
        /// <summary>Goes up each time a game is opened, also when it is the same colony again.</summary>
        public static int Session { get; private set; }

        /// <summary>The name of the open colony's files, or null when none is open. Asked for all the time, so it is worked out once per game.</summary>
        public static string Colony
        {
            get
            {
                if (Current.ProgramState != ProgramState.Playing || Find.World == null)
                    return null;
                if (game != Current.Game)
                {
                    game = Current.Game;
                    colony = Practice.Id(((uint)Find.World.info.persistentRandomValue).ToString("x8"));
                    Session++;
                }

                return colony;
            }
        }

        /// <summary>Lets go of a closed game.</summary>
        public static void Leave() => game = null;

        static readonly Store store = new Store(".json", () => notes.Clear(), d =>
        {
            foreach (var x in Store.List(d, "notes").Cast<Dictionary<string, object>>())
                notes.Add(new Entry { N = Store.Int(x, "n"), Tick = Store.Int(x, "tick"), Kind = Store.Str(x, "kind"), Date = Store.Str(x, "date"), Text = Store.Str(x, "text") });
        }, () => new Row { ["colony"] = Faction.OfPlayer.Name, ["notes"] = notes.Select(x => (object)new Row { ["n"] = x.N, ["tick"] = x.Tick, ["kind"] = x.Kind, ["date"] = x.Date, ["text"] = x.Text }).ToList() });

        static string Date()
        {
            Map m = Find.CurrentMap ?? Find.AnyPlayerHomeMap;
            return m == null ? null : GenDate.DateFullStringAt(GenTicks.TicksAbs, Find.WorldGrid.LongLatOf(m.Tile));
        }

        static Entry Add(string kind, string text)
        {
            var e = new Entry { N = notes.Select(x => x.N).DefaultIfEmpty(0).Max() + 1, Tick = Find.TickManager.TicksGame, Kind = kind, Date = Date(), Text = text };
            notes.Add(e);
            return e;
        }

        // Written by the mod itself: deaths and fights.
        public static void Log(string text)
        {
            try
            {
                store.Need();
                Add("happened", text.Length > Longest ? text.Substring(0, Longest) : text);
                var old = notes.Where(x => x.Kind == "happened").ToList();
                foreach (Entry x in old.Take(old.Count - MostEvents))
                    notes.Remove(x);
                store.Save();
            }
            catch (Exception e)
            {
                Note.Once("[Colony Link] " + e, 9911826);
            }
        }

        // An older save does not know yet what happened later.
        static IEnumerable<Entry> Shown => notes.Where(x => x.Kind != "happened" || x.Tick <= Find.TickManager.TicksGame);

        public static string AsText()
        {
            try
            {
                if (Colony == null)
                    return null;
                store.Need();
                return string.Join("\n", Shown.OrderBy(x => Array.IndexOf(Kinds, x.Kind)).ThenBy(x => x.N).Select(x => "#" + x.N + " " + x.Kind + " (" + x.Date + "): " + x.Text));
            }
            catch (Exception e)
            {
                Note.Once("[Colony Link] " + e, 9911827);
                return null;
            }
        }

        [Command("memory", "what was written down about this colony in earlier sessions: goals, plans, advice, what the player likes, facts, and what happened", "Read")]
        public static object Read(Args a)
        {
            store.Need();
            return Kit.Table(new[] { "n", "kind", "date", "text" }, Shown.Select(x => new object[] { x.N, x.Kind, x.Date, x.Text }), 200);
        }

        [Command("remember", "write a short note about this colony for later sessions {text, kind?: goal|plan|advice|likes|mods (which mod and why)|fact, default fact, n?: a note to write over}; deaths and fights are noted by themselves", "Act", Always = true)]
        public static object Remember(Args a)
        {
            store.Need();
            string t = (Text(a, "text") ?? throw new ArgumentException("missing text")).Trim(), k = Text(a, "kind");
            if (t.Length == 0 || t.Length > Longest)
                throw new ArgumentException("text is 1 to " + Longest + " letters");
            if (k != null && (k == "happened" || !Kinds.Contains(k)))
                throw new ArgumentException("kind is goal, plan, advice, likes, mods or fact");
            Entry e;
            if (Has(a, "n"))
            {
                int n = Int(a, "n");
                e = notes.FirstOrDefault(x => x.N == n) ?? throw new ArgumentException("no note " + n + "; see memory");
                e.Text = t;
                e.Kind = k ?? e.Kind;
                e.Tick = Find.TickManager.TicksGame;
                e.Date = Date();
            }
            else
            {
                if (notes.Count(x => x.Kind != "happened") >= MostNotes)
                    throw new InvalidOperationException("the memory is full at " + MostNotes + " notes; forget what is done or write over a note with n");
                e = Add(k ?? "fact", t);
            }

            store.Save();
            return new Row { ["n"] = e.N };
        }

        [Command("forget", "remove notes that are done or wrong {n: a number or a list}", "Act", Always = true)]
        public static object Forget(Args a)
        {
            store.Need();
            var n = new HashSet<int>((Has(a, "n") ? Items(a["n"]) : throw new ArgumentException("missing n")).Select(x => (int)Kit.Num(x)));
            int gone = notes.RemoveAll(x => n.Contains(x.N));
            if (gone == 0)
                throw new ArgumentException("no such note; see memory");
            store.Save();
            return new Row { ["forgot"] = gone };
        }
    }
}
