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

    // How is the colony doing: every weak side with how pressing it is, worst first.
    public static class Checkup
    {
        [Command("checkup", "how the colony is doing: defense, food, medicine, health, mood, power, gear and skills, each with danger 0-100, the numbers behind it and usual fixes, worst first", "Read")]
        public static object Look(Args a)
        {
            Map m = CurrentMap();
            var people = m.mapPawns.FreeColonistsSpawned.Where(p => !p.DevelopmentalStage.Baby()).ToList();
            if (people.Count == 0)
                throw new InvalidOperationException("nobody of yours lives on this map");
            var rows = new List<(int danger, Row row)>();
            void Add(string what, float danger, string facts, params string[] fixes) => rows.Add((Mathf.Clamp(Mathf.RoundToInt(danger), 0, 100), new Row { ["what"] = what, ["danger"] = Mathf.Clamp(Mathf.RoundToInt(danger), 0, 100), ["facts"] = facts, ["fixes"] = danger < 15f ? null : fixes.Where(f => f != null).Cast<object>().ToList() }));
            string Names(IEnumerable<Pawn> l) => string.Join(", ", l.Take(8).Select(p => p.LabelShort));

            // Defense
            Rand.PushState();
            float points = StorytellerUtility.DefaultThreatPointsNow(m);
            Rand.PopState();
            var fighters = people.Where(p => !p.Downed && !p.WorkTagIsDisabled(WorkTags.Violent) && p.DevelopmentalStage == DevelopmentalStage.Adult).ToList();
            var armed = fighters.Where(p => p.equipment?.Primary != null).ToList();
            var turrets = m.listerBuildings.AllBuildingsColonistOfClass<Building_TurretGun>().Where(t => !t.def.building.IsMortar).ToList();
            float armor = armed.Count == 0 ? 0f : armed.Average(p => PawnCommands.Armor(p, StatDefOf.ArmorRating_Sharp));
            float strength = armed.Sum(p => 60f * (0.6f + PawnCommands.Armor(p, StatDefOf.ArmorRating_Sharp)) * (0.6f + Math.Max(p.skills.GetSkill(SkillDefOf.Shooting).Level, p.skills.GetSkill(SkillDefOf.Melee).Level) / 12f)) + turrets.Count(t => t.Active) * 70f;
            Add("defense", 100f * (1f - Mathf.Clamp01(strength * 1.8f / Mathf.Max(points, 1f))) * 0.95f,
                "the next raid would be about " + Mathf.RoundToInt(points) + " points; " + armed.Count + " armed fighters with " + Kit.Pct(armor) + "% sharp armor on average, " + turrets.Count(t => t.Active) + " of " + turrets.Count + " turrets working; wealth " + Mathf.RoundToInt(m.wealthWatcher.WealthTotal) + " (items " + Mathf.RoundToInt(m.wealthWatcher.WealthItems) + ", buildings " + Mathf.RoundToInt(m.wealthWatcher.WealthBuildings) + ")",
                armed.Count < fighters.Count ? "arm " + Names(fighters.Except(armed)) : null, armor < 0.5f ? "better armor first: flak vests and helmets, then recon or marine" : null, turrets.Any(t => !t.Active) ? "get the turrets that are off running" : null, "sell what is not used: stored goods raise raids twice as much as buildings", "check the way in with raid-routes and the shooting spots with cover");

            // Food
            float days = Lookout.FoodDays(m) ?? 99f;
            var potato = ThingDefOf.Plant_Potato;
            bool grows = PlantUtility.GrowthSeasonNow(m, potato);
            int cells = m.zoneManager.AllZones.OfType<Zone_Growing>().Where(z => z.GetPlantDefToGrow()?.plant?.harvestedThingDef?.IsNutritionGivingIngestible == true).Sum(z => z.Cells.Count) + m.listerBuildings.AllBuildingsColonistOfClass<Building_PlantGrower>().Where(b => b.GetPlantDefToGrow()?.plant?.harvestedThingDef?.IsNutritionGivingIngestible == true).Sum(b => b.OccupiedRect().Area);
            int warm = m.listerThings.ThingsInGroup(ThingRequestGroup.FoodSourceNotPlantOrTree).Count(t => t.def.category == ThingCategory.Item && !t.IsForbidden(Faction.OfPlayer) && t.TryGetComp<CompRottable>() is CompRottable c && c.Active && c.Stage == RotStage.Fresh && c.TicksUntilRotAtCurrentTemp < 90000);
            Add("food", (days >= 15f ? 0f : (15f - days) * 6f) + (grows || days > 30f ? 0f : 15f),
                "about " + days.ToString("0.#") + " days in storage; " + cells + " cells growing food; " + (grows ? "crops grow outdoors now" : "nothing grows outdoors now") + (warm > 0 ? "; " + warm + " stacks spoil within a day and a half" : ""),
                "hunt or buy food now if it is under 5 days", cells < people.Count * 25 ? "plant more: about 25 to 30 cells a person" : null, warm > 3 ? "get food into a freezer below 0 C" : null, "keep 20 or more days before winter, or grow indoors");

            // Medicine and doctors
            int med = Lookout.Medicine(m);
            var doctors = people.Where(p => p.workSettings?.WorkIsActive(WorkTypeDefOf.Doctor) == true).OrderByDescending(p => p.skills.GetSkill(SkillDefOf.Medicine).Level).ToList();
            int skill = doctors.Count == 0 ? 0 : doctors[0].skills.GetSkill(SkillDefOf.Medicine).Level;
            int medBeds = m.listerBuildings.AllBuildingsColonistOfClass<Building_Bed>().Count(b => b.Medical && !b.ForPrisoners);
            Add("medicine", Mathf.Clamp01(1f - med / (people.Count * 4f)) * 55f + (doctors.Count == 0 ? 45f : doctors.Count == 1 ? 15f : 0f) + (skill < 6 ? 15f : 0f) + (medBeds == 0 ? 10f : 0f),
                med + " medicine for " + people.Count + " people; " + doctors.Count + " doctors, the best " + skill + "; " + medBeds + " hospital beds",
                "aim for 4 or more medicine a person", doctors.Count < 2 ? "let a second person doctor, so a hurt doctor is not the end" : null, "grow healroot, buy medicine from traders", medBeds == 0 ? "mark a bed as medical near the medicine" : null);

            // Health
            var sick = people.Where(p => p.health.HasHediffsNeedingTend() || p.Downed || p.health.hediffSet.BleedRateTotal > 0.1f).ToList();
            var bleeding = people.Where(p => HealthUtility.TicksUntilDeathDueToBloodLoss(p) < 60000).ToList();
            Add("health", bleeding.Count * 50f + sick.Count * 15f, sick.Count == 0 ? "nobody needs a doctor" : Names(sick) + " need a doctor" + (bleeding.Count > 0 ? "; bleeding badly: " + Names(bleeding) : ""), "send a doctor now; see care");

            // Mood
            var low = people.Where(p => p.needs?.mood != null && p.needs.mood.CurLevel < p.mindState.mentalBreaker.BreakThresholdMinor + 0.05f).OrderBy(p => p.needs.mood.CurLevel).ToList();
            int major = low.Count(p => p.needs.mood.CurLevel < p.mindState.mentalBreaker.BreakThresholdMajor);
            var sums = new Dictionary<string, (float sum, int n)>();
            foreach (Pawn p in people.Where(p => p.needs?.mood != null))
            {
                var g = new List<Thought>();
                p.needs.mood.thoughts.GetDistinctMoodThoughtGroups(g);
                foreach (Thought t in g)
                {
                    float n = p.needs.mood.thoughts.MoodOffsetOfGroup(t);
                    if (n >= 0f)
                        continue;
                    string k = Kit.Clean(t.LabelCap);
                    sums.TryGetValue(k, out var s);
                    sums[k] = (s.sum + n, s.n + 1);
                }
            }

            float mean = people.Where(p => p.needs?.mood != null).Select(p => p.needs.mood.CurLevel).DefaultIfEmpty(1f).Average();
            Add("mood", 90f * low.Count / people.Count + major * 15f, "average " + Kit.Pct(mean) + "%; " + (low.Count == 0 ? "nobody is near a break" : "near a break: " + Names(low)) + "; what hurts most: " + string.Join(", ", sums.OrderBy(s => s.Value.sum).Take(4).Select(s => s.Key + " " + Mathf.RoundToInt(s.Value.sum) + " over " + s.Value.n)),
                "fix the biggest shared cause first", "give the lowest ones recreation time and light work", "beer, smokeleaf or a party buys a few days, not a cure");

            // Power
            var nets = m.powerNetManager.AllNetsListForReading.Where(n => n.batteryComps.Count > 0 || n.powerComps.Any(c => c.Props.PowerConsumption < 0f)).ToList();
            float make = nets.Sum(n => n.powerComps.Where(c => c.PowerOn && c.PowerOutput > 0f).Sum(c => c.PowerOutput)), use = nets.Sum(n => -n.powerComps.Where(c => c.PowerOn && c.PowerOutput < 0f).Sum(c => c.PowerOutput)), have = nets.Sum(n => n.CurrentStoredEnergy());
            int dark = nets.Sum(n => n.powerComps.Count(Lookout.Wants));
            int broken = m.listerBuildings.allBuildingsColonist.Count(b => b.TryGetComp<CompBreakdownable>()?.BrokenDown == true);
            if (nets.Count > 0)
                Add("power", (dark > 0 ? 40f : 0f) + (use > make ? 25f * (have > (use - make) / 2f ? 0.4f : 1f) : 0f) + broken * 8f + (nets.All(n => n.batteryComps.Count == 0) ? 10f : 0f),
                    "makes " + Mathf.RoundToInt(make) + "W, uses " + Mathf.RoundToInt(use) + "W, " + Mathf.RoundToInt(have) + "Wd stored" + (dark > 0 ? "; " + dark + " machines get no power" : "") + (broken > 0 ? "; " + broken + " broken down" : ""),
                    use > make ? "build another generator or switch things off" : null, broken > 0 ? "repair what broke (each takes a component)" : null, "keep turrets and freezers on batteries behind a switch");

            // Gear
            var ragged = people.Where(p => p.apparel != null && p.apparel.WornApparel.Any(x => x.def.useHitPoints && x.HitPoints < x.MaxHitPoints * 0.5f)).ToList();
            float outside = m.mapTemperature.OutdoorTemp;
            var cold = people.Where(p => p.GetStatValue(StatDefOf.ComfyTemperatureMin) > outside + 5f).ToList();
            var hot = people.Where(p => p.GetStatValue(StatDefOf.ComfyTemperatureMax) < outside - 5f).ToList();
            Add("clothes", 60f * ragged.Count / people.Count + 60f * (cold.Count + hot.Count) / people.Count, "outdoors " + Mathf.RoundToInt(outside) + " C" + (ragged.Count > 0 ? "; worn-out clothes: " + Names(ragged) : "") + (cold.Count > 0 ? "; dressed too cold: " + Names(cold) : "") + (hot.Count > 0 ? "; dressed too warm: " + Names(hot) : ""),
                ragged.Count > 0 ? "make new clothes; under half condition lowers mood" : null, cold.Count > 0 ? "parkas and tuques" : null, hot.Count > 0 ? "dusters and cowboy hats" : null);

            // One person who can do it is a colony that stops when they fall.
            var thin = new List<string>();
            foreach (var(work, sk)in new[] { ("cooking", SkillDefOf.Cooking), ("growing", SkillDefOf.Plants), ("building", SkillDefOf.Construction), ("crafting", SkillDefOf.Crafting) })
            {
                int n = people.Count(p => !p.skills.GetSkill(sk).TotallyDisabled && p.skills.GetSkill(sk).Level >= 6);
                if (n < 2)
                    thin.Add(work + (n == 0 ? " (nobody at 6 or more)" : " (one person)"));
            }

            Add("skills", thin.Count * 9f, thin.Count == 0 ? "at least two people for each main job" : "thin: " + string.Join(", ", thin), "train a second person", "look for these skills when recruiting");
            return new Row
            {
                ["worstFirst"] = rows.OrderByDescending(r => r.danger).Select(r => (object)r.row).ToList(),
                ["people"] = people.Count,
                ["season"] = GenLocalDate.Season(m).Label(),
                ["storyteller"] = Find.Storyteller.def.LabelCap + ", " + Find.Storyteller.difficultyDef.LabelCap,
                ["note"] = "danger is a rough guide, not a fact: defense compares raid points with fighters, armor, skill and turrets, and knows nothing of the kill box. Look closer before advising: raid-routes, care, mood, power."
            };
        }
    }
}
