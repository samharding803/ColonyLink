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

    // Reading people and animals.
    public static partial class PawnCommands
    {
        static readonly string[] AllParts =
        {
            "bio",
            "skills",
            "needs",
            "health",
            "gear",
            "work",
            "schedule",
            "assign"
        };
        static string Kind(Pawn p) => p.IsPrisonerOfColony ? "prisoner" : p.IsSlaveOfColony ? "slave" : p.IsColonyMech ? "mech" : p.Faction == Faction.OfPlayer ? p.RaceProps.Humanlike ? "colonist" : "animal" : p.HostileTo(Faction.OfPlayer) ? "enemy" : p.Faction != null ? "visitor" : "wild";
        static IEnumerable<Pawn> Group(string who, Map m)
        {
            IEnumerable<Pawn> all = m.mapPawns.AllPawns.Where(p => p.SpawnedOrAnyParentSpawned && (Kit.Mine(p) || Kit.Seen(p)));
            switch (who)
            {
                case "colonists":
                    return all.Where(p => p.IsColonist && !p.IsSlave);
                case "prisoners":
                    return all.Where(p => p.IsPrisonerOfColony);
                case "slaves":
                    return all.Where(p => p.IsSlaveOfColony);
                case "mine":
                    return all.Where(p => p.IsColonist || p.IsPrisonerOfColony || p.IsSlaveOfColony);
                case "animals":
                    return all.Where(p => p.Faction == Faction.OfPlayer && p.IsAnimal);
                case "mechs":
                    return all.Where(p => p.IsColonyMech);
                case "enemies":
                    return all.Where(p => !Kit.Mine(p) && p.HostileTo(Faction.OfPlayer));
                case "visitors":
                    return all.Where(p => !Kit.Mine(p) && p.Faction != null && !p.HostileTo(Faction.OfPlayer));
                case "wild":
                    return all.Where(p => p.Faction == null);
                case "all":
                    return all;
                default:
                    throw new ArgumentException("who is one of: colonists, prisoners, slaves, mine, animals, mechs, enemies, visitors, wild, all");
            }
        }

        [Command("pawns", "short table of people or animals {who?: mine (default)|colonists|prisoners|slaves|animals|mechs|enemies|visitors|wild|all, find?}", "Read")]
        public static object Pawns(Args a)
        {
            string find = Text(a, "find"), who = Text(a, "who") ?? "mine";
            var rows = Group(who, CurrentMap()).Where(p => Kit.Match(find, p.LabelShort, p.kindDef.label, p.ThingID)).Select(p => new object[] { p.ThingID, p.LabelShort, Kind(p), who == "mine" || who == "colonists" ? null : p.KindLabel, Kit.At(p), Kit.Pct(p.health.summaryHealth.SummaryHealthPercent), p.needs?.mood == null || !Kit.Mine(p) ? null : (object)Kit.Pct(p.needs.mood.CurLevel), p.equipment?.Primary?.LabelNoCount, State(p), p.Dead ? null : Kit.Try(() => Kit.Clean(p.GetJobReport())) });
            return Kit.Table(new[] { "id", "name", "is", "kind", "at", "hp%", "mood%", "weapon", "state", "doing" }, rows, 120);
        }

        static string State(Pawn p)
        {
            var s = new List<string>();
            if (p.Dead)
                s.Add("dead");
            if (p.Downed)
                s.Add("down");
            if (p.InMentalState)
                s.Add(p.MentalStateDef.label);
            if (p.Drafted)
                s.Add("drafted");
            if (p.health.hediffSet.BleedRateTotal > 0.01f)
                s.Add("bleeding" + (HealthUtility.TicksUntilDeathDueToBloodLoss(p)is int t && t < 60000 ? " dies in " + Kit.Clock(t) : ""));
            if (!p.Dead && Kit.Mine(p) && p.health.HasHediffsNeedingTend())
                s.Add("needs tending");
            return string.Join(", ", s);
        }

        // As the gear tab adds it up: every body part by how much of it is covered. The stat of the person alone leaves clothes out.
        internal static float Armor(Pawn p, StatDef stat)
        {
            float own = Mathf.Clamp01(p.GetStatValue(stat) / 2f), sum = 0f;
            foreach (BodyPartRecord part in p.RaceProps.body.AllParts)
            {
                float through = 1f - own;
                foreach (Apparel x in p.apparel?.WornApparel ?? new List<Apparel>())
                    if (x.def.apparel.CoversBodyPart(part))
                        through *= 1f - Mathf.Clamp01(x.GetStatValue(stat) / 2f);
                sum += part.coverageAbs * (1f - through);
            }

            return Mathf.Clamp(sum * 2f, 0f, 2f);
        }

        [Command("pawn", "one or more people in detail {id or ids, parts?: any of bio skills needs health gear work schedule assign; default bio skills needs health gear}", "Read")]
        public static object One(Args a)
        {
            var parts = Has(a, "parts") ? new HashSet<string>(Items(a["parts"]).Select(x => x.ToString())) : new HashSet<string>
            {
                "bio",
                "skills",
                "needs",
                "health",
                "gear"
            };
            foreach (string p in parts)
                if (!AllParts.Contains(p))
                    throw new ArgumentException("parts are: " + string.Join(", ", AllParts));
            return Kit.People(a).Select(p => (object)Sheet(p, parts)).ToList();
        }

        // Strangers show only what their info card shows a player.
        internal static Row Sheet(Pawn p, HashSet<string> parts)
        {
            bool mine = Kit.Mine(p) || Current.ProgramState != ProgramState.Playing;
            var r = new Row
            {
                ["id"] = p.ThingID,
                ["name"] = p.Name?.ToStringFull ?? p.LabelShort,
                ["is"] = Current.ProgramState == ProgramState.Playing ? Kind(p) : null,
                ["at"] = Kit.At(p),
                ["state"] = State(p)
            };
            if (parts.Contains("bio"))
            {
                r["kind"] = p.KindLabel;
                r["gender"] = p.gender.ToString();
                r["age"] = p.ageTracker.AgeBiologicalYears;
                r["faction"] = p.Faction?.IsPlayer == true ? null : p.Faction?.Name;
                r["xenotype"] = Kit.Try(() => p.genes?.XenotypeLabel);
                r["title"] = Kit.Try(() => p.royalty?.MostSeniorTitle?.Label);
                if (p.story != null)
                {
                    r["childhood"] = p.story.Childhood?.TitleCapFor(p.gender);
                    r["adulthood"] = p.story.Adulthood?.TitleCapFor(p.gender);
                    r["traits"] = p.story.traits?.allTraits.Select(t => (object)t.LabelCap).ToList();
                }

                if (mine && p.RaceProps.Humanlike)
                    r["cannotDo"] = Kit.Try(() => p.GetDisabledWorkTypes(true).Select(w => (object)w.labelShort).ToList());
                if (mine && p.ideo?.Ideo != null)
                    r["belief"] = p.ideo.Ideo.name + " " + Kit.Pct(p.ideo.Certainty) + "%" + (p.ideo.Ideo.GetRole(p)is Precept_Role role ? ", " + role.LabelForPawn(p) : "");
                if (p.guest != null && (p.IsPrisonerOfColony || p.IsSlaveOfColony))
                    r["guest"] = new Row
                    {
                        ["mode"] = p.IsPrisonerOfColony ? p.guest.ExclusiveInteractionMode?.defName : p.guest.slaveInteractionMode?.defName,
                        ["resistance"] = p.guest.resistance,
                        ["will"] = p.guest.will,
                        ["recruitable"] = p.guest.Recruitable
                    };
            }

            if (parts.Contains("skills") && p.skills != null)
                r["skills"] = p.skills.skills.ToDictionary(s => s.def.defName, s => s.TotallyDisabled ? (object)"-" : s.Level + (s.passion == Passion.Major ? "**" : s.passion == Passion.Minor ? "*" : ""));
            if (mine && parts.Contains("needs") && p.needs != null)
            {
                r["needs%"] = p.needs.AllNeeds.Where(n => n.ShowOnNeedList).ToDictionary(n => n.def.defName, n => (object)Kit.Pct(n.CurLevelPercentage));
                if (p.mindState?.mentalBreaker != null && p.needs.mood != null)
                    r["breaksUnder%"] = Kit.Pct(p.mindState.mentalBreaker.BreakThresholdMinor);
                r["inspired"] = p.InspirationDef?.label;
            }

            if (parts.Contains("health"))
                Health(p, r);
            if (parts.Contains("gear"))
            {
                r["weapon"] = p.equipment?.Primary == null ? null : Item(p.equipment.Primary);
                r["wears"] = p.apparel?.WornApparel.Select(x => Item(x)).ToList();
                if (mine)
                {
                    r["carries"] = p.inventory?.innerContainer.Select(x => (object)(x.LabelCap.StripTags())).ToList();
                    r["armor"] = Kit.Try(() => new Row { ["sharp"] = Kit.Pct(Armor(p, StatDefOf.ArmorRating_Sharp)), ["blunt"] = Kit.Pct(Armor(p, StatDefOf.ArmorRating_Blunt)), ["heat"] = Kit.Pct(Armor(p, StatDefOf.ArmorRating_Heat)) });
                    r["comfortC"] = Kit.Try(() =>
                    {
                        var c = p.ComfortableTemperatureRange();
                        return Mathf.RoundToInt(c.min) + " to " + Mathf.RoundToInt(c.max);
                    });
                }
            }

            if (!mine || Current.ProgramState != ProgramState.Playing)
                return r;
            if (parts.Contains("work") && p.workSettings != null && p.workSettings.EverWork)
                r["work"] = WorkCommands.Row(p);
            if (parts.Contains("schedule") && p.timetable != null)
                r["schedule"] = WorkCommands.Hours(p);
            if (parts.Contains("assign"))
                r["assign"] = AssignCommands.Row(p);
            return r;
        }

        static object Item(Thing t) => t.ThingID + " " + t.LabelCap.StripTags() + (t.def.useHitPoints ? " " + Kit.Pct((float)t.HitPoints / t.MaxHitPoints) + "%" : "");
    }
}
