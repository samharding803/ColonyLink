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

    // Food: what is there, what is eaten, what grows, and how long that lasts.
    public static class FoodPlan
    {
        const float RestingPart = 0.55f; // plants rest at night, so they grow this part of a day
        const float ColdestForCrops = 6f;

        static float Eats(Pawn p) => p.needs?.food == null ? 0f : p.needs.food.FoodFallPerTickAssumingCategory(HungerCategory.Fed, true) * GenDate.TicksPerDay;

        /// <summary>Days until the average temperature outdoors gets too low for crops, or null when that does not happen within a year.</summary>
        static int? WarmDays(Map m)
        {
            int month = (int)GenLocalDate.Twelfth(m);
            for (int i = 0; i < GenDate.TwelfthsPerYear; i++)
                if (GenTemperature.AverageTemperatureAtTileForTwelfth(m.Tile, (Twelfth)((month + i) % GenDate.TwelfthsPerYear)) < ColdestForCrops)
                    return i == 0 ? 0 : Mathf.Max(0, i * GenDate.DaysPerTwelfth - GenLocalDate.DayOfTwelfth(m));
            return null;
        }

        static object Crop(Map m, ThingDef crop, List<IntVec3> cells)
        {
            var plants = cells.Select(c => c.GetPlant(m)).Where(p => p != null && p.def == crop).ToList();
            float grown = plants.Count == 0 ? 0f : plants.Average(p => p.Growth);
            float days = GrowDays(m, crop, cells);
            return new Row { ["cells"] = cells.Count, ["planted"] = plants.Count, ["grown%"] = Kit.Pct(grown), ["daysToHarvest"] = plants.Count == 0 ? null : (object)Math.Round((1f - grown) * days, 1), ["nutritionThen"] = Mathf.RoundToInt(plants.Count * Nutrition(crop)), ["nutritionADay"] = Math.Round(ADay(m, crop, cells), 1) };
        }

        static float GrowDays(Map m, ThingDef crop, List<IntVec3> cells) => crop.plant.growDays / RestingPart / (cells.Count == 0 ? 1f : Mathf.Max(0.1f, cells.Average(c => crop.plant.fertilitySensitivity * (m.fertilityGrid.FertilityAt(c) - 1f) + 1f)));
        static float ADay(Map m, ThingDef crop, List<IntVec3> cells) => cells.Count * Nutrition(crop) / GrowDays(m, crop, cells);

        static float Nutrition(ThingDef crop) => crop.plant.harvestYield * crop.plant.harvestedThingDef.GetStatValueAbstract(StatDefOf.Nutrition) * (crop.plant.harvestYieldAffectedByDifficulty ? Find.Storyteller.difficulty.cropYieldFactor : 1f);

        static bool Feeds(ThingDef crop) => crop?.plant?.harvestedThingDef?.IsNutritionGivingIngestible == true && crop.plant.harvestedThingDef.ingestible.HumanEdible;

        [Command("food", "food security: stock by kind and days it lasts, what people and animals eat a day, each crop with days to harvest, ripe wild food, what spoils soon, days until it is too cold to grow, and whether the fields are enough", "Read")]
        public static object Food(Args a)
        {
            Map m = CurrentMap();
            var eaters = m.mapPawns.FreeColonistsAndPrisonersSpawned.Concat(m.mapPawns.SlavesOfColonySpawned).Distinct().ToList();
            float people = eaters.Sum(Eats), animals = m.mapPawns.ColonyAnimals.Where(p => p.Spawned).Sum(Eats);
            var stock = new Dictionary<string, float>();
            float spoils = 0f;
            foreach (Thing t in m.listerThings.ThingsInGroup(ThingRequestGroup.FoodSourceNotPlantOrTree))
            {
                if (t.def.category != ThingCategory.Item || !t.def.IsNutritionGivingIngestible || t.IsForbidden(Faction.OfPlayer) || t.Position.Fogged(m))
                    continue;
                float n = t.GetStatValue(StatDefOf.Nutrition) * t.stackCount;
                string kind = t is Corpse ? "corpses" : !t.def.ingestible.HumanEdible ? "animal feed" : t.def.ingestible.IsMeal ? "meals" : FoodUtility.IsHumanlikeCorpseOrHumanlikeMeat(t, t.def) ? "human meat" : t.def.ingestible.preferability == FoodPreferability.RawBad ? "raw, to be cooked" : "ready to eat";
                stock[kind] = (stock.TryGetValue(kind, out float had) ? had : 0f) + n;
                if (t.def.ingestible.HumanEdible && t.TryGetComp<CompRottable>() is CompRottable c && c.Active && c.Stage == RotStage.Fresh && c.TicksUntilRotAtCurrentTemp < 2 * GenDate.TicksPerDay)
                    spoils += n;
            }

            float edible = stock.Where(s => s.Key != "corpses" && s.Key != "animal feed" && s.Key != "human meat").Sum(s => s.Value);
            var fields = m.zoneManager.AllZones.OfType<Zone_Growing>().Select(z => (crop: z.GetPlantDefToGrow(), cells: z.Cells.ToList()))
                .Concat(m.listerBuildings.AllBuildingsColonistOfClass<Building_PlantGrower>().Select(b => (crop: b.GetPlantDefToGrow(), cells: b.OccupiedRect().Cells.ToList())))
                .Where(f => Feeds(f.crop)).GroupBy(f => f.crop).ToDictionary(g => g.Key, g => g.SelectMany(f => f.cells).ToList());
            float grows = fields.Sum(f => ADay(m, f.Key, f.Value));
            var wild = m.listerThings.ThingsInGroup(ThingRequestGroup.Plant).OfType<Plant>().Where(p => p.HarvestableNow && Feeds(p.def) && p.def.plant.harvestTag == "Standard" && Kit.Seen(p) && !(m.zoneManager.ZoneAt(p.Position) is Zone_Growing)).ToList();
            int? warm = WarmDays(m);
            float days = people <= 0f ? 99f : edible / people;
            return new Row
            {
                ["verdict"] = people <= 0f ? "nobody here eats" : days < 3f ? "urgent: under 3 days" : days < 10f ? "thin: under 10 days" : warm is int w && w < 15 && days < 20f ? "not enough for the cold yet" : "fine for now",
                ["days"] = Math.Round(days, 1),
                ["nutrition"] = stock.ToDictionary(s => s.Key, s => (object)Mathf.RoundToInt(s.Value)),
                ["eatenADay"] = new Row { ["people"] = Math.Round(people, 1), ["animals"] = Math.Round(animals, 1) },
                ["spoilsInTwoDays"] = spoils > 0f ? Mathf.RoundToInt(spoils) : (object)null,
                ["crops"] = fields.Count == 0 ? "none" : (object)fields.ToDictionary(f => f.Key.label, f => Crop(m, f.Key, f.Value)),
                ["cropsCover%"] = people <= 0f ? null : (object)Kit.Pct(grows / people),
                ["wildRipe"] = wild.Count == 0 ? null : (object)(wild.Count + " plants, about " + Mathf.RoundToInt(wild.Sum(p => Nutrition(p.def))) + " nutrition; harvest-nearest orders them"),
                ["tooColdToGrowIn"] = warm is int d ? (object)(d + " days") : "not within a year",
                ["note"] = "days counts raw food as it is; simple meals make about 1.8 times as much out of it, and nutrient paste 3 times. Crop days assume warmth and light. cropsCover is the average over a growing season."
            };
        }
    }
}
