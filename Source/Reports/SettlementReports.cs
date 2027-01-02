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
        // A bounded survey instead of a map-sized text dump. Each sampled square is
        // disjoint and checked against visible construction, growing zones and plans.
        static List<Row> Sites(Map map, IntVec3 near)
        {
            var kept = Stages.OnMap(map).Where(p => p.State == "planned").Select(p => p.Draft.Rect).ToList();
            var sites = new List<Row>();
            for (int dz = -20; dz <= 20; dz += 5)
                for (int dx = -20; dx <= 20; dx += 5)
                {
                    var rect = new CellRect(near.x + dx - 2, near.z + dz - 2, 5, 5);
                    if (kept.Any(q => q.Overlaps(rect))) continue;
                    float fertility = 0;
                    bool heavy = true, clear = true, open = true;
                    foreach (var c in rect.Cells)
                    {
                        if (!c.InBounds(map) || c.Fogged(map) || c.InNoBuildEdgeArea(map) ||
                            c.GetEdifice(map) != null || map.zoneManager.ZoneAt(c) != null ||
                            map.planManager.PlanAt(c) != null || c.GetThingList(map).Any(t => t is Frame || t is Blueprint))
                        { clear = false; break; }
                        heavy &= c.GetTerrain(map).affordances.Contains(TerrainAffordanceDefOf.Heavy);
                        float f = map.fertilityGrid.FertilityAt(c);
                        fertility += f;
                        open &= !c.Roofed(map) && f > 0f;
                    }
                    if (!clear || !heavy && !open) continue;
                    sites.Add(new Row { ["x"] = rect.minX, ["z"] = rect.minZ, ["distance"] = dx * dx + dz * dz,
                        ["heavy"] = heavy, ["openSoil"] = open, ["avgFertilityPct"] = (int)Math.Round(fertility * 4f) });
                }
            var choices = new List<Row>();
            var house = sites.Where(s => (bool)s["heavy"]).OrderBy(s => s["distance"]).ThenBy(s => s["avgFertilityPct"]).FirstOrDefault();
            if (house != null) { house["use"] = "shelter"; choices.Add(house); }
            var field = sites.Where(s => s != house && (bool)s["openSoil"])
                .OrderByDescending(s => s["avgFertilityPct"]).ThenBy(s => s["distance"]).FirstOrDefault();
            if (field != null) { field["use"] = "field"; choices.Add(field); }
            foreach (var s in choices) s.Remove("distance");
            return choices;
        }

        static void AddCost(Dictionary<ThingDef, int> cost, ThingDef def, int count = 1, ThingDef stuff = null)
        {
            if (!Kit.Known(def) || !def.BuildableByPlayer || def.MadeFromStuff && (stuff == null || !GenStuff.AllowedStuffsFor(def).Contains(stuff)))
                throw new ArgumentException("check loaded building definition and material for " + def.defName);
            foreach (var component in def.CostListAdjusted(stuff))
                cost[component.thingDef] = cost.GetValueOrDefault(component.thingDef) + component.count * count;
        }

        [Command("starter-base-plan", "initial priorities, current food and beds, sampled 5x5 sites near a colonist, builder, wood and wild food candidates. No orders.", "Read")]
        public static object StarterBasePlan(Args a)
        {
            var map = CurrentMap();
            bool brief = Bool(a, "progressOnly") == true;
            var r = Project(map, out var priorities);
            var people = map.mapPawns.FreeColonistsSpawned.Where(Kit.Mine).OrderBy(p => p.Downed).ThenBy(p => p.thingIDNumber).ToList();
            var near = people.FirstOrDefault()?.Position ?? map.Center;
            var food = NutritionSnapshot.Read(map);
            var days = food.Budget.Days;
            var beds = map.listerBuildings.AllBuildingsColonistOfClass<Building_Bed>().Where(b =>
                b.Spawned && Kit.Seen(b) && b.def.building.bed_humanlike && !b.ForPrisoners && !b.Medical).ToList();
            var indoors = beds.Count(b => b.GetRoom() is Room room && !room.UsesOutdoorTemperature && b.Position.Roofed(map));
            r["near"] = Kit.At(near);
            r["colonists"] = people.Count;
            r["beds"] = beds.Count;
            r["indoors"] = indoors;
            r["foodDays"] = days.HasValue ? Math.Round(days.Value, 1) : null;
            r["danger"] = map.dangerWatcher.DangerRating.ToString();
            r["outdoorC"] = Math.Round(map.mapTemperature.OutdoorTemp, 1);
            r["potatoSeason"] = PlantUtility.GrowthSeasonNow(map, ThingDefOf.Plant_Potato);
            if (people.Count == 0) priorities.Add("no free colonist on map");
            if (people.Any(p => p.Downed)) priorities.Add("check downed colonists first");
            if (food.NoMatch.Count > 0) priorities.Add("check diets and feeding for " + string.Join(", ", food.NoMatch.Take(4)));
            if (days < 3)
            {
                priorities.Add("secure food now");
                var berries = DefDatabase<ThingDef>.GetNamedSilentFail("RawBerries");
                if (!brief && berries != null && Kit.Known(berries)) r["berries"] = ResourcePlan.Sources(map, berries, near);
            }
            if (indoors < people.Count) priorities.Add("check sleeping spots and shelter");
            if (!brief) r["sites"] = Sites(map, near);
            var stock = new Dictionary<ThingDef, int> { [ThingDefOf.WoodLog] = 0 };
            if (indoors < people.Count)
            {
                var wall = Kit.Def<ThingDef>("Wall");
                var door = Kit.Def<ThingDef>("Door");
                AddCost(stock, wall, 15, ThingDefOf.WoodLog);
                AddCost(stock, door, 1, ThingDefOf.WoodLog);
                r["sampleShellCost"] = stock.ToDictionary(kv => kv.Key.defName, kv => kv.Value);
                BuilderInfo(map, Math.Max(wall.constructionSkillPrerequisite, door.constructionSkillPrerequisite), r, priorities);
            }
            else BuilderInfo(map, 0, r, priorities);
            r["resources"] = Materials(map, stock, priorities, brief ? null : near);
            r["basis"] = "5x5 samples, lower left corners. Check access and placement. Shell is 15 wooden walls + door only. Beds are buildings. Food pooled before cooking. Projected gaps include open builds, loose stock and estimated yields.";
            return r;
        }

        static IntVec3? FreezerSite(Map map, Args a, Row r, List<string> priorities)
        {
            if (Has(a, "x") != Has(a, "z") || Has(a, "stage") && Has(a, "x"))
                throw new ArgumentException("give stage or both x and z");
            if (Has(a, "x"))
            {
                var c = Kit.Cell(a, map);
                if (c.Fogged(map)) throw new ArgumentException("choose an explored cell");
                return c;
            }
            int? stage = Has(a, "stage") ? Int(a, "stage") : null;
            var candidates = Stages.OnMap(map).Where(p => stage.HasValue ? p.Stage == stage :
                new[] { "freezer", "store", "storage" }.Any(term => Kit.Match(term, p.Name))).ToList();
            if (candidates.Count != 1)
            {
                if (stage.HasValue) throw new ArgumentException("choose a unique stage or supply a room cell");
                if (Bool(a, "progressOnly") == true) return null;
                r["roomCandidates"] = map.regionGrid.AllRooms.Where(room => !room.Fogged && !room.UsesOutdoorTemperature &&
                    !room.IsDoorway && room.CellCount > 1).OrderBy(room => room.OpenRoofCount).ThenBy(room => room.Temperature)
                    .Take(3).Select(room => new Row { ["id"] = room.ID, ["cells"] = room.CellCount, ["role"] = room.GetRoomRoleLabel(),
                        ["at"] = Kit.At(room.Cells.First()), ["tempC"] = Math.Round(room.Temperature, 1) }).ToList();
                priorities.Add("select a room by cell before placement");
                return null;
            }
            var piece = candidates.Single();
            var draft = piece.Draft;
            r["stage"] = piece.Stage;
            r["name"] = piece.Name;
            r["state"] = piece.State;
            r["corner"] = Kit.At(draft.Origin);
            r["footprint"] = draft.W + "x" + draft.H;
            r["roofGaps"] = RoofGaps(draft);
            var center = draft.Rect.CenterCell;
            if (!center.InBounds(map) || center.Fogged(map)) return null;
            return center;
        }

        [Command("freezer-plan", "freezer candidate {stage?: unique stage OR x,z?: room cell}. Checks enclosure, cooling, current grid, a wood generator option, skill, materials and nearby resource candidates.", "Read")]
        public static object FreezerPlan(Args a)
        {
            var map = CurrentMap();
            var r = Project(map, out var priorities);
            var near = FreezerSite(map, a, r, priorities);
            var cooler = Kit.Def<ThingDef>("Cooler");
            r["outdoorC"] = Math.Round(map.mapTemperature.OutdoorTemp, 1);
            if (near.HasValue)
            {
                r["at"] = Kit.At(near.Value);
                var room = near.Value.GetRoom(map);
                if (room == null || room.IsDoorway || room.Fogged || room.UsesOutdoorTemperature)
                    priorities.Add("verify enclosure and finish walls and roof");
                else
                {
                    r["tempC"] = Math.Round(room.Temperature, 1);
                    r["roomCells"] = room.CellCount;
                    r["roofGaps"] = room.OpenRoofCount;
                    if (!PlannerMath.Enclosed(room.UsesOutdoorTemperature, room.OpenRoofCount)) priorities.Add("close roof gaps");
                    if (room.Temperature > 0) priorities.Add("check temperature after installation");
                    // A wall unit can face either room. Do not assume it cools this one.
                    var units = map.listerThings.ThingsOfDef(cooler).Where(t => Kit.Mine(t) && Kit.Seen(t) &&
                        GenAdj.CellsAdjacentCardinal(t).Any(c => c.InBounds(map) && c.GetRoom(map) == room)).ToList();
                    if (units.Count > 0)
                    {
                        r["borderCoolers"] = units.Take(3).Select(t => new Row {
                            ["at"] = Kit.At(t), ["powered"] = t.TryGetComp<CompPowerTrader>()?.PowerOn,
                            ["targetC"] = t.TryGetComp<CompTempControl>()?.targetTemperature }).ToList();
                        priorities.Add("check existing cooler orientation and target before adding another");
                    }
                }
            }

            var equipment = new Dictionary<ThingDef, int>();
            AddCost(equipment, cooler);
            float watts = cooler.GetCompProperties<CompProperties_Power>()?.PowerConsumption ?? 0f;
            r["coolerW"] = watts;
            int goal = cooler.constructionSkillPrerequisite;
            if (!cooler.IsResearchFinished) priorities.Add("research " + cooler.label);
            var nets = map.powerNetManager.AllNetsListForReading.Where(n => n.powerComps.Count + n.batteryComps.Count > 0).ToList();
            r["grids"] = nets.Count;
            var grid = near.HasValue ? PowerConnectionMaker.BestTransmitterForConnector(near.Value, map, new List<PowerNet>())?.PowerNet :
                nets.Count == 1 ? nets[0] : null;
            double? margin = null;
            if (grid != null)
            {
                var on = grid.powerComps.Where(c => c.PowerOn).ToList();
                margin = on.Sum(c => c.PowerOutput);
                r["spareW"] = Math.Round(margin.Value);
                r["afterCoolerWithoutWindSolarW"] = Math.Round(margin.Value - watts - on.Where(c => c is CompPowerPlantSolar || c is CompPowerPlantWind)
                    .Sum(c => Math.Max(0, c.PowerOutput)));
            }
            else priorities.Add("check power connection at the actual cooler cell");
            if (PlannerMath.RequiresGenerator(nets.Count, margin, watts))
            {
                priorities.Add("add supply or shed loads");
                var gen = DefDatabase<ThingDef>.GetNamedSilentFail("WoodFiredGenerator");
                if (gen != null && Kit.Known(gen) && gen.BuildableByPlayer && !gen.MadeFromStuff)
                {
                    AddCost(equipment, gen);
                    goal = Math.Max(goal, gen.constructionSkillPrerequisite);
                    if (!gen.IsResearchFinished) priorities.Add("research " + gen.label);
                    var fuel = gen.GetCompProperties<CompProperties_Refuelable>();
                    r["optionalGenerator"] = new Row { ["def"] = gen.defName,
                        ["ratedW"] = -gen.GetCompProperties<CompProperties_Power>()?.PowerConsumption,
                        ["fuelUnitsPerDay"] = fuel?.fuelConsumptionRate,
                        ["acceptsWood"] = fuel?.fuelFilter?.Allows(ThingDefOf.WoodLog) };
                    if (fuel?.fuelFilter?.Allows(ThingDefOf.WoodLog) == true)
                        equipment.TryAdd(ThingDefOf.WoodLog, 0);
                }
            }
            BuilderInfo(map, goal, r, priorities);
            r["costs"] = equipment.Where(kv => kv.Value > 0).ToDictionary(kv => kv.Key.defName, kv => kv.Value);
            r["resources"] = Materials(map, equipment, priorities, Bool(a, "progressOnly") == true ? null : near ?? map.Center);
            r["basis"] = "One new cooler plus optional generator if shown. Excludes fuel, wiring and walls. Projected gaps include open builds, loose stock and estimated yields. Grid at sample or only grid. Confirm placement, outdoor exhaust, fuel and cooling capacity.";
            return r;
        }
    }
}
