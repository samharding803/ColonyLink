using System;
using System.Collections.Generic;
using System.Linq;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // What is different since the last look, so the whole colony need not be read again.
    public static class ChangeCommands
    {
        sealed class Shot
        {
            public Game Game;
            public int Tick;
            public Dictionary<string, string> People;
            public Dictionary<string, int> Stock, Built;
            public string Research;
        }

        static Shot last;
        public static void Forget() => last = null;
        static Shot Take()
        {
            Map m = CurrentMap();
            var s = new Shot
            {
                Game = Current.Game,
                Tick = Find.TickManager.TicksGame,
                People = new Dictionary<string, string>(),
                Stock = m.resourceCounter.AllCountedAmounts.Where(p => p.Value > 0).ToDictionary(p => p.Key.defName, p => p.Value)
            };
            s.Built = m.listerBuildings.allBuildingsColonist.GroupBy(b => b.def.defName).ToDictionary(g => g.Key, g => g.Count());
            ResearchProjectDef r = Find.ResearchManager.GetProject();
            s.Research = r == null ? "none" : r.defName + " " + Kit.Pct(r.ProgressPercent) + "%";
            foreach (Pawn p in m.mapPawns.FreeColonistsSpawned.Concat(m.mapPawns.PrisonersOfColonySpawned).Concat(m.mapPawns.SlavesOfColonySpawned).Distinct())
                s.People[p.LabelShort] = "hp " + Kit.Pct(p.health.summaryHealth.SummaryHealthPercent) + ", mood " + (p.needs?.mood == null ? "-" : (Kit.Pct(p.needs.mood.CurLevel) / 5 * 5).ToString()) + (p.Downed ? ", down" : "") + (p.InMentalState ? ", " + p.MentalStateDef.label : "") + (p.health.HasHediffsNeedingTend() ? ", needs tending" : "") + ", " + (p.equipment?.Primary?.LabelNoCount ?? "no weapon");
            return s;
        }

        static Row Diff(Dictionary<string, int> a, Dictionary<string, int> b, int least)
        {
            var r = new Row();
            foreach (string k in a.Keys.Union(b.Keys))
            {
                int x = a.TryGetValue(k, out int v) ? v : 0, y = b.TryGetValue(k, out int u) ? u : 0;
                if (Math.Abs(y - x) >= least)
                    r[k] = (y - x).ToString("+0;-0") + " = " + y;
            }

            return r.Count == 0 ? null : r;
        }

        [Command("changes", "what changed since you last asked: people, stock, buildings, research {}; the first call only starts it", "Read")]
        public static object Changes(Args a)
        {
            Shot now = Take(), was = last;
            last = now;
            if (was == null || was.Game != now.Game)
                return new Row
                {
                    ["started"] = true
                };
            var people = new Row();
            foreach (string k in was.People.Keys.Union(now.People.Keys))
            {
                string x = was.People.TryGetValue(k, out string v) ? v : null, y = now.People.TryGetValue(k, out string u) ? u : null;
                if (x != y)
                    people[k] = x == null ? "new: " + y : y == null ? "gone" : y;
            }

            return new Row
            {
                ["over"] = Kit.Clock(now.Tick - was.Tick),
                ["people"] = people.Count > 0 ? people : null,
                ["stock"] = Diff(was.Stock, now.Stock, 1),
                ["buildings"] = Diff(was.Built, now.Built, 1),
                ["research"] = was.Research == now.Research ? null : now.Research
            };
        }
    }
}
