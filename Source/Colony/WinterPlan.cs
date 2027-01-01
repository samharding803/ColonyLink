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

    public static class WinterPlan
    {
        [Command("prepare-for-winter", "estimate food reserve, cold clothing and sleeping-room risks {days?: reserve target from today, default 15, 1-60}. Recommendations only", "Read")]
        public static object Report(Args a)
        {
            Map map = CurrentMap();
            int days = Int(a, "days", 15);
            if (days < 1 || days > 60) throw new ArgumentException("days must be between 1 and 60");
            var supply = NutritionSnapshot.Read(map);
            var budget = supply.Budget;
            int? season = FoodPlan.WarmDays(map);
            float cold = Enumerable.Range(0, GenDate.TwelfthsPerYear)
                .Min(i => GenTemperature.AverageTemperatureAtTileForTwelfth(map.Tile, (Twelfth)i));
            var residents = map.mapPawns.FreeColonistsAndPrisonersSpawned.Concat(map.mapPawns.SlavesOfColonySpawned)
                .Where(Kit.Mine).Distinct().Select(p => new { pawn = p, min = p.GetStatValue(StatDefOf.ComfyTemperatureMin) })
                .Where(x => x.min > cold).OrderByDescending(x => x.min).ToList();

            var beds = map.listerBuildings.AllBuildingsColonistOfClass<Building_Bed>()
                .Where(b => b.def.building.bed_humanlike && b.Spawned && Kit.Seen(b)).ToList();
            var exposed = beds.Where(b => b.GetRoom() == null || b.GetRoom().UsesOutdoorTemperature).ToList();
            var coldBeds = beds.Where(b => b.GetRoom() is Room r && !r.UsesOutdoorTemperature
                && b.OwnersForReading.Any(p => p.GetStatValue(StatDefOf.ComfyTemperatureMin) > r.Temperature)).ToList();
            var heaters = map.listerBuildings.allBuildingsColonist.Where(b => b.def == ThingDefOf.Heater && Kit.Seen(b)).ToList();
            int powered = heaters.Count(b => b.TryGetComp<CompPowerTrader>()?.PowerOn == true);
            var priorities = new List<object>();
            if (supply.NoMatch.Any()) priorities.Add("check diets and feeding for " + string.Join(", ", supply.NoMatch.Take(5)));
            if (budget.Gap(days) > 0) priorities.Add("collect or produce " + Mathf.CeilToInt(budget.Gap(days)) + " more nutrition before losses");
            if (budget.Spoiling > 0) priorities.Add("use or preserve the food due to spoil within two days");
            if (exposed.Count > 0) priorities.Add("enclose exposed beds or move them inside");
            if (coldBeds.Count > 0) priorities.Add("warm rooms with beds below their owners' comfort range");
            if (residents.Count > 0) priorities.Add("check warm clothing for " + string.Join(", ", residents.Take(5).Select(x => x.pawn.LabelShort)));
            if (powered < heaters.Count) priorities.Add("check heaters without power");
            return new Row
            {
                ["days"] = days,
                ["foodDays"] = budget.Days is float n ? (object)Math.Round(n, 1) : null,
                ["nutritionGap"] = Mathf.CeilToInt(budget.Gap(days)),
                ["gapIfSpoilageLost"] = Mathf.CeilToInt(budget.GapAfterSpoilage(days)),
                ["daysToColdGrowingConditions"] = season.HasValue ? (object)season.Value : "none forecast within year",
                ["coldestSeasonalMeanC"] = Math.Round(cold, 1),
                ["clothing"] = new Row {
                    ["belowComfort"] = residents.Count,
                    ["mostExposed"] = residents.Take(8).Select(x => (object)(x.pawn.LabelShort + " comfortable down to " + Math.Round(x.min, 1) + " C")).ToList()
                },
                ["heating"] = new Row {
                    ["heaters"] = heaters.Count, ["powered"] = powered, ["bedsExposed"] = exposed.Count,
                    ["coldOwnedBeds"] = coldBeds.Count,
                    ["checkCells"] = exposed.Concat(coldBeds).Take(8).Select(b => Kit.At(b)).ToList()
                },
                ["priorities"] = priorities,
                ["basis"] = "Reserve from today using current food before cooking or harvests, people only. Clothing compares comfort with the coldest average part of the year, not extreme weather. Heating checks current beds and standard heaters, not future room temperatures."
            };
        }
    }
}
