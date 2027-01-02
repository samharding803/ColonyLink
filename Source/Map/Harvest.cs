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

    // Finds the nearest plants worth harvesting and orders them, so nobody has to search, sort and check by hand.
    public static class Harvest
    {
        internal static float Yield(Plant p)
        {
            float full = p.def.plant.harvestYield * (0.5f + 0.5f * Mathf.InverseLerp(p.def.plant.harvestMinGrowth, 1f, p.Growth)) * Mathf.Lerp(0.5f, 1f, (float)p.HitPoints / p.MaxHitPoints);
            return p.def.plant.harvestYieldAffectedByDifficulty ? full * Find.Storyteller.difficulty.cropYieldFactor : full;
        }

        [Command("harvest-nearest", "find and order the nearest ripe plants in one step {find?: plant or product such as berries, healroot or wood (trees need find), count?: plants, default 20, want?: stop when this much product is ordered, id?: center on this colonist (not a worker assignment), or x,z?: near here, default group center, nearBase?: true for berries or healroot near beds, radius?, preview?: true}; skips what is unseen, out of reach, in growing zones or ordered already, and says who will do it", "Act")]
        public static object Nearest(Args a) => SelectPlants(a, null, out _);

        // A plan compares exact identities, not just a count or an expected yield.
        internal static Row SelectPlants(Args a, List<Plant> targets, out IntVec3 near, List<string> approved = null)
        {
            Map m = CurrentMap();
            string find = Text(a, "find");
            bool preview = Bool(a, "preview") == true;
            int most = Mathf.Clamp(Int(a, "count", Has(a, "want") ? 500 : 20), 1, 500);
            float want = Has(a, "want") ? (float)Kit.Num(a["want"]) : float.MaxValue, radius = Has(a, "radius") ? (float)Kit.Num(a["radius"]) : float.MaxValue;
            var people = m.mapPawns.FreeColonistsSpawned.Where(p => !p.Downed && !p.DevelopmentalStage.Baby()).OrderBy(p => p.thingIDNumber).ToList();
            if (people.Count == 0)
                throw new InvalidOperationException("nobody of yours on this map can harvest");
            var workers = people.Where(p => p.workSettings?.WorkIsActive(WorkTypeDefOf.PlantCutting) == true).ToList();
            var walkers = workers.Count > 0 ? workers : people;
            bool at = Has(a, "x") || Has(a, "z");
            if (at && (Has(a, "id") || !Has(a, "x") || !Has(a, "z")))
                throw new ArgumentException("use either id or both x and z");
            Pawn center = Has(a, "id") ? Kit.Pawn(a) : null;
            if (center != null && !people.Contains(center))
                throw new ArgumentException("choose a mobile colonist on this map");
            bool home = Bool(a, "nearBase") == true;
            if (home && (at || center != null || find is not ("berries" or "healroot") || radius > 50))
                throw new ArgumentException("nearBase needs berries or healroot and radius up to 50 without coordinates or pawn");
            var origin = home ? FoodPlan.Home(m) : center != null ? center.Position : at ? Kit.Cell(a, m) : new IntVec3((int)people.Average(p => p.Position.x), 0, (int)people.Average(p => p.Position.z));
            near = origin;
            var tools = new Designator[] { new Designator_PlantsHarvest(), new Designator_PlantsHarvestWood() };

            int already = 0, blocked = 0, outside = 0;
            float total = 0f, far = 0f;
            var chosen = new List<Plant>();
            var products = new Dictionary<string, float>();
            var ripe = m.listerThings.ThingsInGroup(ThingRequestGroup.Plant).OfType<Plant>()
                .Where(p => p.HarvestableNow && !p.Blighted && p.def.plant.harvestedThingDef != null && (home || (find == null ? p.def.plant.harvestTag == "Standard" : Kit.Match(find, p.def.defName, p.def.label, p.def.plant.harvestedThingDef.defName, p.def.plant.harvestedThingDef.label))))
                .Where(p => !home || p.def.plant.harvestedThingDef.defName == (find == "berries" ? "RawBerries" : "MedicineHerbal"))
                .Where(p => Kit.Seen(p) && p.Position.DistanceTo(origin) <= radius && !(m.zoneManager.ZoneAt(p.Position) is Zone_Growing))
                .OrderBy(p => p.Position.DistanceToSquared(origin)).ThenBy(p => p.thingIDNumber);
            foreach (Plant p in ripe)
            {
                if (chosen.Count >= most || total >= want)
                    break;
                if (m.designationManager.DesignationOn(p, DesignationDefOf.HarvestPlant) != null)
                {
                    already++;
                    continue;
                }

                Designator tool = tools.FirstOrDefault(t => t.CanDesignateThing(p).Accepted);
                if (tool == null)
                {
                    blocked++;
                    continue;
                }

                var allowed = walkers.Where(w => p.Position.InAllowedArea(w)).ToList();
                if (allowed.Count == 0)
                {
                    outside++;
                    continue;
                }

                if (!allowed.Any(w => w.CanReach(p, Verse.AI.PathEndMode.Touch, Danger.Some)))
                {
                    blocked++;
                    continue;
                }

                if (!preview)
                {
                    if (approved != null && (chosen.Count >= approved.Count || approved[chosen.Count] != p.ThingID))
                        throw new InvalidOperationException("harvest selection changed");
                    tool.DesignateThing(p);
                    if (m.designationManager.DesignationOn(p, DesignationDefOf.HarvestPlant) == null)
                    {
                        blocked++;
                        continue;
                    }
                }

                chosen.Add(p);
                float yield = Yield(p);
                string product = p.def.plant.harvestedThingDef.label;
                total += yield;
                products[product] = (products.TryGetValue(product, out float had) ? had : 0f) + yield;
                far = Mathf.Max(far, p.Position.DistanceTo(near));
            }

            if (chosen.Count == 0)
                throw new ArgumentException("nothing new to harvest" + (find == null ? "" : " for " + find) + " near " + Kit.At(near) + (already > 0 ? "; " + already + " ordered already" : "") + (outside > 0 ? "; " + outside + " are outside everyone's allowed area" : "") + (blocked > 0 ? "; " + blocked + " cannot be reached or ordered" : ""));
            targets?.AddRange(chosen);
            return new Row
            {
                ["preview"] = preview ? true : (object)null,
                [preview ? "would" : "ordered"] = chosen.Count,
                ["plants"] = chosen.GroupBy(p => p.def.label).ToDictionary(g => g.Key, g => (object)g.Count()),
                ["expect"] = products.ToDictionary(p => p.Key, p => (object)Mathf.RoundToInt(p.Value)),
                ["near"] = Kit.At(near),
                ["nearPawn"] = center?.ThingID,
                ["farthest"] = Mathf.RoundToInt(far),
                ["alreadyOrdered"] = already > 0 ? already : (object)null,
                ["outsideAllowedAreas"] = outside > 0 ? outside : (object)null,
                ["outOfReach"] = blocked > 0 ? blocked : (object)null,
                ["workers"] = workers.Count > 0 ? string.Join(", ", workers.Select(p => p.LabelShort)) : "nobody has plant cutting on; set it with work-set",
                ["checked"] = preview ? null : "each order was seen on the map after giving it"
            };
        }
    }
}
