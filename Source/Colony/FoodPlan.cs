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
    public static partial class FoodPlan
    {
        const float RestingPart = 0.55f; // plants rest at night, so they grow this part of a day
        const float ColdestForCrops = 6f;

        /// <summary>Days until the average temperature outdoors gets too low for crops, or null when that does not happen within a year.</summary>
        internal static int? WarmDays(Map m)
        {
            int month = (int)GenLocalDate.Twelfth(m);
            for (int i = 0; i < GenDate.TwelfthsPerYear; i++)
                if (GenTemperature.AverageTemperatureAtTileForTwelfth(m.Tile, (Twelfth)((month + i) % GenDate.TwelfthsPerYear)) < ColdestForCrops)
                    return i == 0 ? 0 : Mathf.Max(0, i * GenDate.DaysPerTwelfth - GenLocalDate.DayOfTwelfth(m));
            return null;
        }

        static Row Crop(Map m, ThingDef crop, List<IntVec3> cells, out float harvest, out float perDay)
        {
            var plants = cells.Select(c => c.GetPlant(m)).Where(p => p != null && p.def == crop && !p.Blighted).ToList();
            float grown = plants.Count == 0 ? 0f : plants.Average(p => p.Growth);
            float days = GrowDays(m, crop, cells);
            float nutrition = Nutrition(crop);
            harvest = plants.Count * nutrition;
            perDay = cells.Count * nutrition / days;
            return new Row { ["cells"] = cells.Count, ["planted"] = plants.Count, ["grown%"] = Kit.Pct(grown), ["daysToHarvest"] = plants.Count == 0 ? null : (object)Math.Round((1f - grown) * days, 1), ["nutritionThen"] = Mathf.RoundToInt(harvest), ["nutritionADay"] = Math.Round(perDay, 1) };
        }

        static float GrowDays(Map m, ThingDef crop, List<IntVec3> cells) => crop.plant.growDays / RestingPart / (cells.Count == 0 ? 1f : Mathf.Max(0.1f, cells.Average(c => crop.plant.fertilitySensitivity * (m.fertilityGrid.FertilityAt(c) - 1f) + 1f)));

        static float Nutrition(ThingDef crop) => crop.plant.harvestYield * crop.plant.harvestedThingDef.GetStatValueAbstract(StatDefOf.Nutrition) * (crop.plant.harvestYieldAffectedByDifficulty ? Find.Storyteller.difficulty.cropYieldFactor : 1f);

        static bool Feeds(ThingDef crop) => crop?.plant?.harvestedThingDef?.IsNutritionGivingIngestible == true && crop.plant.harvestedThingDef.ingestible.HumanEdible;

        [Command("food", "food security {summary?: true for quick supply and demand only}: stock by kind and days it lasts, what people and animals eat a day, each crop with days to harvest, ripe wild food, what spoils soon, days until it is too cold to grow, and whether the fields are enough", "Read")]
        public static object Food(Args a)
        {
            Map m = CurrentMap();
            NutritionSnapshot snapshot = NutritionSnapshot.Read(m);
            NutritionBudget budget = snapshot.Budget;
            float people = budget.People;
            float days = budget.Days ?? 0f;
            int? warm = WarmDays(m);
            var row = new Row
            {
                ["verdict"] = people <= 0f ? "nobody here eats" : days < 3f ? "urgent: under 3 days" :
                    snapshot.NoMatch.Count > 0 ? "check diets and feeding" : days < 10f ? "thin: under 10 days" :
                    warm is int w && w < 15 && days < 20f ? "not enough for the cold yet" : "fine for now",
                ["days"] = Days(budget.Days),
                ["storedDays"] = Days(budget.StoredDays),
                ["sharedDays"] = Days(budget.SharedDays),
                ["eatenADay"] = new Row { ["people"] = Math.Round(people, 2), ["animals"] = Math.Round(budget.Animals, 2) },
                ["spoilsInTwoDays"] = Math.Round(budget.Spoiling, 1),
                ["daysIfSpoilageLost"] = Days(budget.AfterSpoilageDays),
                ["unmatchedDiets"] = snapshot.NoMatch.Count == 0 ? null : snapshot.NoMatch.Take(6).Cast<object>().ToList(),
                ["basis"] = "Reachable food allowed for at least one resident, pooled before cooking. Excludes future crops and milk from nursing. Shared days assumes all animals eat this pool.",
                ["access"] = new Row { ["usableNutrition"] = Math.Round(budget.Edible, 2), ["storedNutrition"] = Math.Round(budget.Stored, 2),
                    ["unreachableStacks"] = snapshot.UnreachableStacks, ["dietExcludedStacks"] = snapshot.DietExcludedStacks },
                ["tooColdToGrowIn"] = warm is int d ? (object)(d + " days") : "not within a year"
            };
            if (Bool(a, "summary") == true) return row;

            var fields = m.zoneManager.AllZones.OfType<Zone_Growing>().Select(z => (crop: z.GetPlantDefToGrow(), cells: z.Cells.ToList()))
                .Concat(m.listerBuildings.AllBuildingsColonistOfClass<Building_PlantGrower>().Select(b => (crop: b.GetPlantDefToGrow(), cells: b.OccupiedRect().Cells.ToList())))
                .Where(f => Feeds(f.crop)).GroupBy(f => f.crop).ToDictionary(g => g.Key, g => g.SelectMany(f => f.cells).ToList());
            float grows = 0f, growing = 0f;
            var crops = new Row();
            foreach (var f in fields)
            {
                var data = Crop(m, f.Key, f.Value, out float harvest, out float perDay);
                growing += harvest;
                grows += perDay;
                data["label"] = f.Key.label;
                crops[f.Key.defName] = data;
            }
            int wild = m.listerThings.ThingsInGroup(ThingRequestGroup.Plant).OfType<Plant>().Count(p => p.HarvestableNow && !p.Blighted && Feeds(p.def) && p.def.plant.harvestTag == "Standard" && Kit.Seen(p) && !(m.zoneManager.ZoneAt(p.Position) is Zone_Growing));
            row["nutrition"] = snapshot.Stock.ToDictionary(s => s.Key, s => (object)Math.Round(s.Value, 1));
            row["crops"] = crops.Count == 0 ? "none" : (object)crops;
            row["cropsCover%"] = people <= 0f ? null : (object)Kit.Pct(grows / people);
            row["wildRipe"] = wild == 0 ? null : (object)(wild + " ripe plants outside growing zones");
            row["projection"] = new Row { ["fullHarvestNutrition"] = Math.Round(growing, 1), ["extraDaysAtFullYield"] = people > 0f ? (object)Math.Round(growing / people, 1) : null };
            row["usableMealBenches"] = m.listerBuildings.allBuildingsColonist.Count(b => b is IBillGiver g &&
                g.CurrentlyUsableForBills() && b.def.AllRecipes?.Any(r => r.AvailableNow && r.products?.Any(x => x.thingDef.ingestible?.IsMeal == true) == true) == true);
            row["note"] = "Stock by kind includes excluded stacks. A reachable stack still needs hauling or feeding as appropriate. Kitchen availability does not guarantee ingredients, a cook or bills. Harvest projection assumes planted crops reach full yield, sufficient warmth and light. Coverage uses all growing cells.";
            return row;
        }

        static object Days(float? days) => days.HasValue ? (object)Math.Round(days.Value, 1) : null;
    }
}
