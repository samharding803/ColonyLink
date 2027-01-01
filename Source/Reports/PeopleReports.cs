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

    public static partial class LocalReports
    {
        static Row Snapshot(Map m) => new Row { ["mapId"] = m.uniqueID, ["tick"] = Find.TickManager.TicksGame };
        static int Limit(Args a) => Math.Clamp(Int(a, "limit", 8), 1, 32);

        // A held infant is still a person on this map. Guests from another faction are not.
        static IEnumerable<Pawn> People(Map m) => m.mapPawns.AllPawns.Where(p =>
            p.RaceProps.Humanlike && !p.Dead && Kit.Mine(p) && p.SpawnedOrAnyParentSpawned && p.MapHeld == m);

        static Row Growth(Pawn p)
        {
            var age = p.ageTracker;
            var stages = p.RaceProps.lifeStageAges;
            var next = stages.ElementAtOrDefault(age.CurLifeStageIndex + 1);
            var r = new Row { ["stage"] = age.CurLifeStage.label, ["ageTicks"] = age.AgeBiologicalTicks,
                ["years"] = Math.Round(age.AgeBiologicalTicks / (double)GenDate.TicksPerYear, 4) };
            if (next == null) return r;
            double rate = age.BiologicalTicksPerTick;
            r["rate"] = rate;
            r["nextStage"] = next.def.label;
            r["thresholdYears"] = next.minAge;
            // Special containers and locked stages may not age at the normal map rate.
            if (age.lockedLifeStageIndex >= 0 || !p.Spawned)
                r["note"] = "Held or locked stage. Forecast unavailable.";
            else
            {
                r["daysEstimate"] = ReportMath.DaysUntil(age.AgeBiologicalTicks, next.minAge, rate, GenDate.TicksPerYear, GenDate.TicksPerDay);
                r["note"] = "Estimate to the next race stage if the current biological rate holds.";
            }
            return r;
        }

        [Command("diagnose-pawn", "current job, work restrictions, health, treatment and next age milestone {id?: pawn ID or name, baby?: only baby, work?: work type}. Without id requires a unique match on this map.", "Read")]
        public static object DiagnosePawn(Args a)
        {
            var m = CurrentMap();
            var people = People(m).ToList();
            bool infant = Bool(a, "baby") == true;
            string id = Text(a, "id");
            var candidates = people.Where(p => (!infant || p.DevelopmentalStage.Baby()) && (id != null || infant || p.IsColonist)).ToList();
            if (id != null)
            {
                var exact = candidates.FirstOrDefault(p => p.ThingID == id);
                candidates = exact == null ? candidates.Where(p => p.LabelShort.Equals(id, StringComparison.OrdinalIgnoreCase)).ToList() : new List<Pawn> { exact };
            }
            if (candidates.Count != 1)
                throw new ArgumentException(candidates.Count == 0 ? "no matching person on this map" :
                    "specify id: " + string.Join(", ", candidates.Take(8).Select(p => p.LabelShort + " " + p.ThingID)));
            Pawn who = candidates[0];
            var r = Snapshot(m);
            r["id"] = who.ThingID;
            r["name"] = who.LabelShort;
            r["job"] = Kit.Try(() => Kit.Clean(who.GetJobReport()));
            r["queuedJobs"] = who.jobs?.jobQueue.Count;
            var obstacles = new List<string>();
            if (who.Downed) obstacles.Add("downed");
            if (!who.Spawned) obstacles.Add("held");
            if (who.Drafted) obstacles.Add("drafted");
            if (who.InMentalState) obstacles.Add(who.MentalStateDef.label);
            if (!who.Awake()) obstacles.Add("asleep");
            if (who.workSettings?.EverWork != true) obstacles.Add("no regular work assignments");
            if (Has(a, "work"))
            {
                var work = Kit.Def<WorkTypeDef>(Text(a, "work"), "work type");
                r["work"] = work.defName;
                if (who.WorkTypeIsDisabled(work)) obstacles.Add("incapable of " + work.defName);
                else if (who.workSettings?.EverWork == true)
                {
                    r["priority"] = who.workSettings.GetPriority(work);
                    if (!who.workSettings.WorkIsActive(work)) obstacles.Add(work.defName + " switched off");
                }
            }
            r["blockers"] = obstacles;
            r["scheduleNow"] = who.timetable?.CurrentAssignment?.defName;
            r["growth"] = Growth(who);
            r["foodPct"] = who.needs?.food == null ? null : (object)Kit.Pct(who.needs.food.CurLevelPercentage);
            var health = PawnCommands.Sheet(who, new HashSet<string> { "health" });
            foreach (var key in new[] { "id", "name", "is", "at" }) health.Remove(key);
            health["care"] = who.playerSettings?.medCare.ToString();
            health["medicineInStock"] = Lookout.Medicine(m);
            health["assignedDoctors"] = people.Where(p => p.Spawned && !p.Downed && !p.InMentalState && p.workSettings?.WorkIsActive(WorkTypeDefOf.Doctor) == true)
                .Select(p => p.LabelShort + " " + p.skills?.GetSkill(SkillDefOf.Medicine).Level).Take(6).ToList();
            health["treatments"] = Treatments(who);
            r["health"] = health;
            return r;
        }

        internal static bool VisibleCondition(Hediff h, string condition) =>
            h.Visible && h.def.isBad && (condition == null || Kit.Match(condition, h.def.defName, h.def.label));

        internal static List<object> Treatments(Pawn who, string condition = null) => who.health.hediffSet.hediffs
                .Where(h => VisibleCondition(h, condition))
                .Select(h => (h, t: h.TryGetComp<HediffComp_TendDuration>())).Where(x => x.t != null)
                .OrderByDescending(x => x.h.IsCurrentlyLifeThreatening).ThenByDescending(x => x.h.TendableNow()).Take(8)
                .Select(x => (object)new Row
                {
                    ["condition"] = Kit.Clean(x.h.LabelCap),
                    ["tendableNow"] = x.h.TendableNow(),
                    ["qualityPct"] = x.t.IsTended && x.t.TProps.showTendQuality ? (object)Kit.Pct(x.t.tendQuality) : null,
                    ["ticksLeft"] = x.t.IsTended ? (object)x.t.tendTicksLeft : null,
                    // Use the game-visible text for cumulative tend progress rather than inferring it from the latest tend.
                    ["progress"] = x.t.TProps.disappearsAtTotalTendQuality > 0 ? Kit.Try(() => Kit.Clean(x.t.CompTipStringExtra)) : null
                }).ToList();
    }
}
