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

    // Work priorities and schedules.
    public static class WorkCommands
    {
        static bool Manual => Current.Game.playSettings.useWorkPriorities;

        internal static object Row(Pawn p) => WorkTypeDefsUtility.WorkTypeDefsInPriorityOrder.Where(w => w.visible && !p.WorkTypeIsDisabled(w) && p.workSettings.GetPriority(w) > 0).ToDictionary(w => w.defName, w => (object)(Manual ? p.workSettings.GetPriority(w) : 1));
        internal static string Hours(Pawn p) => string.Concat(Enumerable.Range(0, 24).Select(h => Letter(p.timetable.GetAssignment(h))));
        static char Letter(TimeAssignmentDef d) => d == TimeAssignmentDefOf.Anything ? 'A' : d == TimeAssignmentDefOf.Work ? 'W' : d == TimeAssignmentDefOf.Joy ? 'J' : d == TimeAssignmentDefOf.Sleep ? 'S' : 'M';
        static IEnumerable<Pawn> Workers() => CurrentMap().mapPawns.FreeColonistsSpawned.Concat(CurrentMap().mapPawns.SlavesOfColonySpawned).Distinct().Where(p => p.workSettings != null && p.workSettings.EverWork);
        [Command("work", "work priorities of everyone, with the skill for each job {}; 1 is first, 4 last, 0 off, - cannot", "Read")]
        public static object Work(Args a)
        {
            var types = WorkTypeDefsUtility.WorkTypeDefsInPriorityOrder.Where(w => w.visible).ToList();
            var r = Kit.Table(new[] { "name" }.Concat(types.Select(t => t.defName)).ToArray(), Workers().Select(p => new object[] { p.LabelShort }.Concat(types.Select(t => (object)(p.WorkTypeIsDisabled(t) ? "-" : p.workSettings.GetPriority(t) + (t.relevantSkills.Count > 0 ? "/" + Mathf.RoundToInt(p.skills.AverageOfRelevantSkillsFor(t)) : "")))).ToArray()));
            r["numbers"] = Manual;
            r["note"] = "priority/skill";
            return r;
        }

        [Command("work-set", "set work priorities {id or ids, work:{Doctor:1, Mining:0,...}, only?: true turns everything else off}; 1-4, 0 off", "Act")]
        public static object WorkSet(Args a)
        {
            var who = Kit.People(a);
            var w = (a.TryGetValue("work", out object o) ? o as Args : null) ?? throw new ArgumentException("missing work");
            bool only = Bool(a, "only") ?? false;
            var set = w.Select(x => (d: Kit.Def<WorkTypeDef>(x.Key, "work type"), n: ToInt(x.Value))).ToList();
            var skipped = new List<object>();
            if (set.Any(x => x.n < 0 || x.n > 4))
                throw new ArgumentException("priority is 0-4");
            foreach (Pawn p in who)
                if (p.workSettings == null || !p.IsColonist && !p.IsSlaveOfColony)
                    throw new ArgumentException(p.LabelShort + " does not work for you");
            if (!Manual && set.Any(x => x.n > 1))
                Current.Game.playSettings.useWorkPriorities = true;
            foreach (Pawn p in who)
            {
                p.workSettings.EnableAndInitializeIfNotAlreadyInitialized();
                if (only)
                    foreach (WorkTypeDef d in DefDatabase<WorkTypeDef>.AllDefsListForReading)
                        if (!p.WorkTypeIsDisabled(d) && !set.Any(x => x.d == d))
                            p.workSettings.SetPriority(d, 0);
                foreach (var(d, n)in set)
                    if (p.WorkTypeIsDisabled(d))
                    {
                        if (n > 0)
                            skipped.Add(p.LabelShort + " cannot do " + d.defName);
                    }
                    else
                        p.workSettings.SetPriority(d, n);
            }

            return new Row
            {
                ["work"] = who.ToDictionary(p => p.LabelShort, Row),
                ["skipped"] = skipped.Count > 0 ? skipped : null
            };
        }

        [Command("schedule", "daily schedules: 24 letters from midnight, A anything W work J recreation S sleep M meditate", "Read")]
        public static object Schedule(Args a) => Workers().Where(p => p.timetable != null).ToDictionary(p => p.LabelShort, p => (object)Hours(p));
        [Command("schedule-set", "set schedules {id or ids, hours: 24 letters as in schedule}", "Act")]
        public static object ScheduleSet(Args a)
        {
            string h = (Text(a, "hours") ?? "").ToUpperInvariant();
            if (h.Length != 24 || h.Any(c => !"AWJSM".Contains(c)))
                throw new ArgumentException("hours needs 24 letters from A W J S M");
            var defs = h.Select(c => c == 'A' ? TimeAssignmentDefOf.Anything : c == 'W' ? TimeAssignmentDefOf.Work : c == 'J' ? TimeAssignmentDefOf.Joy : c == 'S' ? TimeAssignmentDefOf.Sleep : TimeAssignmentDefOf.Meditate ?? throw new ArgumentException("meditation needs Royalty")).ToList();
            var who = Kit.People(a);
            foreach (Pawn p in who)
                if (p.timetable == null || !Kit.Mine(p) || p.IsPrisoner)
                    throw new ArgumentException(p.LabelShort + " has no schedule");
            foreach (Pawn p in who)
                for (int i = 0; i < 24; i++)
                    p.timetable.SetAssignment(i, defs[i]);
            return who.ToDictionary(p => p.LabelShort, p => (object)Hours(p));
        }
    }
}
