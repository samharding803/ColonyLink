using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Row = Dictionary<string, object>;

    public static partial class FoodPlan
    {
        // Resolve again on the current map. A group of remote outposts is ambiguous.
        internal static IntVec3 Home(Map m)
        {
            var beds = m.listerBuildings.AllBuildingsColonistOfClass<Building_Bed>()
                .Where(b => b.Spawned && Kit.Seen(b) && b.def.building.bed_humanlike && !b.ForPrisoners && !b.Medical)
                .Select(b => b.Position).ToList();
            if (beds.Count == 0 || beds.Max(c => c.x) - beds.Min(c => c.x) > 30 ||
                beds.Max(c => c.z) - beds.Min(c => c.z) > 30)
                throw new ArgumentException("no clear base near beds; specify a center");
            return new IntVec3((int)beds.Average(c => c.x), 0, (int)beds.Average(c => c.z));
        }

        [Command("crop-plan", "food crop sizing and nearby rich soil {plant: Plant_Potato, x,z?: default near beds}. Candidate cells only, no orders.", "Read")]
        public static object CropPlan(IDictionary<string,object> a)
        {
            var m = CurrentMap();
            var crop = Kit.Plant(Text(a, "plant"));
            if (!Feeds(crop) || !Kit.Known(crop) || !Command_SetPlantToGrow.IsPlantAvailable(crop,m) ||
                !crop.plant.sowTags.Contains("Ground")) throw new ArgumentException("choose an available outdoor food crop");
            var near = Has(a,"x") || Has(a,"z") ? Kit.Cell(a,m) : Home(m);
            var budget = NutritionSnapshot.Read(m).Budget;
            var yield = Nutrition(crop);
            if (!(yield > 0 && budget.People > 0)) throw new ArgumentException("no food demand or usable yield");
            // Flood only contiguous visible rich soil. Stop at the first sufficient patch in distance order.
            const int cap = 250;
            var planned = new HashSet<IntVec3>(m.listerThings.ThingsInGroup(ThingRequestGroup.Blueprint)
                .Concat(m.listerThings.ThingsInGroup(ThingRequestGroup.BuildingFrame))
                .Where(t => Kit.Seen(t)).SelectMany(t => t.OccupiedRect().Cells));
            var open = new HashSet<IntVec3>(CellRect.CenteredOn(near,50).ClipInsideMap(m).Cells.Where(c =>
                c.DistanceToSquared(near) <= 2500 && !c.Fogged(m) && !c.Roofed(m) &&
                !planned.Contains(c) && c.GetZone(m) == null && c.GetEdifice(m) == null && m.fertilityGrid.FertilityAt(c) >= Math.Max(1.4f,crop.plant.fertilityMin)));
            var best = new List<IntVec3>();
            int Need(List<IntVec3> cells) => PlannerMath.CropCells(budget.People,GrowDays(m,crop,cells),yield);
            foreach (var seed in open.OrderBy(c => c.DistanceToSquared(near)).ThenBy(c => c.z).ThenBy(c => c.x).ToList())
            {
                if (!open.Remove(seed)) continue;
                var patch = new List<IntVec3>();
                var queue = new Queue<IntVec3>();
                queue.Enqueue(seed);
                while (queue.Count > 0 && patch.Count < cap)
                {
                    var cell = queue.Dequeue();
                    patch.Add(cell);
                    if (patch.Count >= Need(patch)) break;
                    foreach (var offset in GenAdj.CardinalDirections)
                        if (open.Remove(cell + offset)) queue.Enqueue(cell + offset);
                }
                if (patch.Count >= Need(patch)) { best = patch; break; }
                if (patch.Count > best.Count) best = patch;
                if (best.Count == cap) break;
            }
            int need = Need(best);
            var days = GrowDays(m,crop,best);
            return new Row {
                ["plant"] = crop.defName, ["near"] = Kit.At(near), ["foodDays"] = Days(budget.Days),
                ["dailyDemand"] = Math.Round(budget.People,2), ["cycleDays"] = Math.Round(days,2),
                ["nutritionPerCell"] = Math.Round(yield,3), ["minimumCells"] = need,
                ["richCellsFound"] = best.Count, ["daysUntilCold"] = WarmDays(m),
                ["inSeason"] = PlantUtility.GrowthSeasonNow(m,crop),
                ["zoneArgs"] = best.Count < need ? null : new Row { ["type"]="grow", ["plant"]=crop.defName,
                    ["rects"]=PlannerMath.Runs(best.Select(c => (c.x,c.z))).ToList() },
                ["basis"] = "Full yield for people only, before cooking. No buffer or existing crops credited. If no rich soil, sizing assumes normal soil. Check access, clearing, light, weather and actual accepted cells. No orders."
            };
        }
    }
}
