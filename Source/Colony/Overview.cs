using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // The colony as a whole: overview, research, factions, quests, looking up definitions.
    public static partial class ColonyCommands
    {
        [Command("overview", "start here: time, weather, people, food, stock, wealth, research, power, alerts, letters, quests in one short answer", "Read")]
        public static object Overview(Args a)
        {
            Map m = CurrentMap();
            Row r = Clock.Now();
            var eaters = m.mapPawns.FreeColonistsAndPrisonersSpawned.Concat(m.mapPawns.SlavesOfColonySpawned).Distinct().ToList();
            float food = m.resourceCounter.TotalHumanEdibleNutrition;
            r["people"] = PawnCommands.Pawns(new Row());
            r["animals"] = m.mapPawns.ColonyAnimals.GroupBy(p => p.kindDef.label).ToDictionary(g => g.Key, g => (object)g.Count());
            r["foodDays"] = eaters.Count == 0 ? null : (object)(food / (eaters.Count * 1.6f));
            r["stock"] = m.resourceCounter.AllCountedAmounts.Where(p => p.Value > 0).OrderByDescending(p => p.Value).Take(40).ToDictionary(p => p.Key.defName, p => (object)p.Value);
            r["wealth"] = Mathf.RoundToInt(m.wealthWatcher.WealthTotal);
            ResearchProjectDef cur = Find.ResearchManager.GetProject();
            r["research"] = cur == null ? "none chosen" : cur.LabelCap + " " + Kit.Pct(cur.ProgressPercent) + "%";
            r["alerts"] = Kit.Try(() => ((List<Alert>)typeof(AlertsReadout).GetField("activeAlerts", (System.Reflection.BindingFlags)36).GetValue(Find.Alerts)).Select(x => (object)Kit.Clean(x.Label)).ToList());
            r["letters"] = Find.LetterStack.LettersListForReading.Select(l => (object)(l.ID + " " + Kit.Clean(l.Label))).ToList();
            r["newQuests"] = Shown().Where(q => q.State == QuestState.NotYetAccepted).Select(q => (object)(q.id + " " + q.name)).ToList();
            r["enemies"] = m.mapPawns.AllPawnsSpawned.Count(p => !Kit.Mine(p) && !p.Downed && p.HostileTo(Faction.OfPlayer) && Kit.Seen(p));
            var ships = m.passingShipManager.passingShips;
            if (ships.Count > 0)
                r["ships"] = ships.Select(s => (object)(s.FullTitle + " leaves in " + Kit.Clock(s.ticksUntilDeparture))).ToList();
            return r;
        }
    }
}
