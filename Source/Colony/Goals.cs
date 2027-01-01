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

    // One goal at a time, in steps. The mod ticks off what it can see for itself; other steps are ticked off by hand or on request.
    public static class Goals
    {
        public sealed class Step
        {
            public string Text, Kind, Thing;
            public int Count = 1;
            public bool Done;
        }

        static string goal;
        static readonly List<Step> steps = new List<Step>();
        static readonly string[] Kinds = { "people", "wealth", "stock", "building", "research", "days", "food" };
        static readonly Store store = new Store(".goals.json", () =>
        {
            goal = null;
            steps.Clear();
        }, d =>
        {
            goal = Store.Str(d, "goal");
            foreach (var s in Store.List(d, "steps").Cast<Dictionary<string, object>>())
                steps.Add(new Step { Text = Store.Str(s, "text"), Kind = Store.Str(s, "kind"), Thing = Store.Str(s, "thing"), Count = Store.Int(s, "count", 1), Done = Store.Bool(s, "done") });
        }, () => new Row { ["goal"] = goal, ["steps"] = steps.Select(s => (object)new Row { ["text"] = s.Text, ["kind"] = s.Kind, ["thing"] = s.Thing, ["count"] = s.Count, ["done"] = s.Done }).ToList() });

        public static string Goal => store.Ready() ? goal : null;
        public static Step Next => Goal == null ? null : steps.FirstOrDefault(s => !s.Done);
        public static string Progress => steps.Count(s => s.Done) + " of " + steps.Count;

        /// <summary>How far a step is, or null when only the player can tell.</summary>
        public static int? Now(Step s)
        {
            Map m = Find.AnyPlayerHomeMap;
            if (s.Kind == null || m == null)
                return null;
            switch (s.Kind)
            {
                case "people":
                    return PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists.Count;
                case "wealth":
                    return (int)m.wealthWatcher.WealthTotal;
                case "days":
                    return GenDate.DaysPassed;
                case "food":
                    return (int)(Lookout.FoodDays(m) ?? 0f);
                case "research":
                    return DefDatabase<ResearchProjectDef>.GetNamedSilentFail(s.Thing)?.IsFinished == true ? 1 : 0;
                case "building":
                    return Find.Maps.Where(x => x.IsPlayerHome).Sum(x => x.listerBuildings.allBuildingsColonist.Count(b => b.def.defName == s.Thing));
                default:
                    return Kit.Stock(DefDatabase<ThingDef>.GetNamedSilentFail(s.Thing), m);
            }
        }

        public static void Check()
        {
            if (Goal == null)
                return;
            bool changed = false;
            foreach (Step s in steps.Where(s => !s.Done && s.Kind != null).ToList())
                if (Now(s) >= s.Count)
                {
                    s.Done = changed = true;
                    Chat.Tell("Goal step done: " + s.Text + " (" + Progress + ")." + (Next == null ? " You reached your goal: " + goal + "!" : " Next: " + Next.Text + "."));
                }

            if (!changed)
                return;
            store.Save();
            if (Next == null)
                Memory.Log("Reached the goal: " + goal + ".");
        }

        [Command("goal", "the colony's goal, its steps and how far each one is", "Read")]
        public static object Show(Args a)
        {
            store.Need();
            return new Row { ["goal"] = goal, ["done"] = goal == null ? null : Progress, ["steps"] = steps.Select((s, i) => (object)new Row { ["n"] = i + 1, ["text"] = s.Text, ["done"] = s.Done, ["now"] = s.Done || Now(s) == null ? null : (object)(Now(s) + " of " + s.Count) }).ToList() };
        }

        static Step Read(object o)
        {
            var a = o as Args ?? throw new ArgumentException("steps are objects");
            string text = (Text(a, "text") ?? throw new ArgumentException("missing text")).Trim(), kind = Text(a, "check"), thing = Text(a, "thing");
            if (text.Length == 0 || text.Length > 120)
                throw new ArgumentException("the text of a step is 1 to 120 letters");
            if (kind != null && !Kinds.Contains(kind))
                throw new ArgumentException("check is one of " + string.Join(" ", Kinds));
            if (kind == "research")
                thing = Kit.Def<ResearchProjectDef>(thing ?? throw new ArgumentException("missing thing"), "research").defName;
            else if (kind == "building" || kind == "stock")
                thing = Kit.Def<ThingDef>(thing ?? throw new ArgumentException("missing thing"), "item").defName;
            int count = kind == "research" ? 1 : Int(a, "count", 1);
            if (count < 1)
                throw new ArgumentException("count is 1 or more");
            return new Step { Text = text, Kind = kind, Thing = thing, Count = count, Done = Bool(a, "done") ?? false };
        }

        [Command("goal-set", "set the colony's goal or change its steps {goal?: in a few words, steps?: [{text, check?: people|wealth|stock|building|research|days|food (days of food), thing?: def for stock, building, research, count?}] all of them in order, add?: more steps at the end, done?: [step numbers], open?: [step numbers], end?: true drops the goal}; steps with a check are ticked off by the mod itself", "Act")]
        public static object Set(Args a)
        {
            store.Need();
            if (Bool(a, "end") == true)
            {
                goal = null;
                steps.Clear();
                store.Save();
                return new Row { ["goal"] = null };
            }

            var all = Has(a, "steps") ? Items(a["steps"]).Select(Read).ToList() : null;
            var more = Has(a, "add") ? Items(a["add"]).Select(Read).ToList() : new List<Step>();
            string text = Text(a, "goal") ?? goal ?? throw new ArgumentException("missing goal");
            if (text.Length > 80 || (all?.Count ?? steps.Count) + more.Count > 30)
                throw new ArgumentException("a goal is at most 80 letters and 30 steps");
            List<Step> Picked(string k, int count) => !Has(a, k) ? new List<Step>() : Items(a[k]).Select(x => ToInt(x)).Select(n => n >= 1 && n <= count ? (all ?? steps)[n - 1] : throw new ArgumentException("no step " + n)).ToList();
            int size = (all ?? steps).Count;
            var done = Picked("done", size);
            var open = Picked("open", size);
            goal = text;
            if (all != null)
            {
                steps.Clear();
                steps.AddRange(all);
            }

            steps.AddRange(more);
            done.ForEach(s => s.Done = true);
            open.ForEach(s => s.Done = false);
            store.Save();
            return Show(a);
        }
    }
}
