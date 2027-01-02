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

    internal static class ResourcePlan
    {
        static bool Visible(Thing t) => Kit.Seen(t) && (t.Faction == null || t.Faction == Faction.OfPlayer);

        internal static ThingDef Item(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("missing item");
            var defs = DefDatabase<ThingDef>.AllDefsListForReading;
            var exact = DefDatabase<ThingDef>.GetNamedSilentFail(name) ??
                defs.FirstOrDefault(x => name.Equals(x.defName, StringComparison.OrdinalIgnoreCase));
            if (exact != null && exact.category == ThingCategory.Item && Kit.Known(exact)) return exact;
            var matches = defs.Where(x => x.category == ThingCategory.Item &&
                name.Equals(x.label, StringComparison.OrdinalIgnoreCase) && Kit.Known(x)).Take(2).ToList();
            if (matches.Count != 1) throw new ArgumentException("unknown or ambiguous item, use its defName");
            return matches[0];
        }

        static ResourceBudget Stock(Map m, ThingDef d)
        {
            if (!Kit.Known(d) || d.category != ThingCategory.Item) throw new ArgumentException("choose an item");
            var b = new ResourceBudget();
            foreach (var t in m.listerThings.ThingsOfDef(d))
                if (Visible(t))
                    b.Stack(t.stackCount, t.IsInAnyStorage(), t.IsForbidden(Faction.OfPlayer), m.reservationManager.IsReserved(t));
            return b;
        }

        // Keep the simple inventory query cheap. No construction or designation scans here.
        internal static Row Inventory(Map m, ThingDef d, int need)
        {
            var b = Stock(m, d);
            return new Row
            {
                ["item"] = d.defName, ["stored"] = b.Stored, ["reservedStacksUnits"] = b.Reserved,
                ["available"] = b.Available, ["outsideStorage"] = b.Loose, ["looseReserved"] = b.LooseReserved,
                ["availableLoose"] = b.AvailableLoose, ["forbidden"] = b.Forbidden,
                ["shortfall"] = b.Shortfall(Math.Max(0, need)), ["tick"] = Find.TickManager.TicksGame,
                ["basis"] = "whole reserved stacks excluded from availability, paths and future consumption not checked"
            };
        }

        static bool Crop(Plant p, ThingDef d) =>
            p.def.plant.harvestedThingDef == d && !p.Blighted && p.HarvestableNow && p.CanYieldNow() &&
            Visible(p) && !p.IsForbidden(Faction.OfPlayer) && p.TryGetComp<CompPlantPreventCutting>()?.PreventCutting != true;

        static bool Ore(Thing t, ThingDef d) => t != null && t.def.mineable && t.def.building?.mineableThing == d &&
            t.def.building.mineableDropChance > 0 && Visible(t) && !t.IsForbidden(Faction.OfPlayer);

        static void Pending(Map m, ThingDef d, ResourceBudget b)
        {
            var targets = new HashSet<Thing>();
            foreach (var order in m.designationManager.AllDesignations)
            {
                if (order.def == DesignationDefOf.HarvestPlant || order.def == DesignationDefOf.CutPlant)
                {
                    if (order.target.Thing is Plant p && p.Spawned && p.Map == m && Crop(p, d) && targets.Add(p))
                        b.Harvest(Harvest.Yield(p));
                }
                else if (order.def == DesignationDefOf.Mine || order.def == DesignationDefOf.MineVein)
                {
                    var cell = order.target.Cell;
                    if (!cell.InBounds(m) || cell.Fogged(m)) continue;
                    Thing ore = cell.GetEdifice(m);
                    if (Ore(ore, d) && targets.Add(ore))
                        b.Mine(ore.def.building.EffectiveMineableYield, ore.def.building.mineableDropChance);
                }
            }
        }

        internal static Row Read(Map m, ThingDef d, int need = 0)
        {
            if (need < 0) throw new ArgumentException("need must be nonnegative");
            var b = Stock(m, d);
            foreach (var t in m.listerThings.ThingsInGroup(ThingRequestGroup.Blueprint)
                .Concat(m.listerThings.ThingsInGroup(ThingRequestGroup.BuildingFrame)))
            {
                if (t.Faction != Faction.OfPlayer || !Kit.Seen(t) || t is Blueprint_Install || !(t is IConstructible c)) continue;
                int cost = 0;
                foreach (var x in c.TotalMaterialCost())
                    if (x.thingDef == d) cost += x.count;
                if (cost > 0) b.Construction(cost, c.ThingCountNeeded(d));
            }
            Pending(m, d, b);
            return new Row
            {
                ["item"] = d.defName, ["stored"] = b.Stored, ["reservedStacksUnits"] = b.Reserved,
                ["available"] = b.Available, ["outsideStorage"] = b.Loose, ["looseReserved"] = b.LooseReserved,
                ["availableLoose"] = b.AvailableLoose, ["forbidden"] = b.Forbidden,
                ["delivered"] = b.Delivered, ["remainingBuild"] = b.RemainingBuild, ["need"] = need,
                ["shortfall"] = b.Shortfall(need), ["gapAfterLoose"] = b.AfterLoose(need),
                ["pendingHarvest"] = b.PendingHarvest, ["pendingMining"] = b.PendingMining,
                ["projectedGap"] = b.ProjectedGap(need),
                ["basis"] = "shortfall = open builds + extra need minus unreserved stored. Projection also credits unreserved loose and estimated designated yield. Paths, work success and in-transit stock unknown."
            };
        }

        // Search only for the explicitly requested item. Results are candidates, never orders.
        internal static List<object> Sources(Map m, ThingDef d, IntVec3 near)
        {
            var dm = m.designationManager;
            var ores = DefDatabase<ThingDef>.AllDefsListForReading.Where(x => x.mineable && x.building?.mineableThing == d)
                .SelectMany(x => m.listerThings.ThingsOfDef(x)).Where(t => Ore(t, d) &&
                    dm.DesignationAt(t.Position, DesignationDefOf.Mine) == null &&
                    dm.DesignationAt(t.Position, DesignationDefOf.MineVein) == null);
            var plants = DefDatabase<ThingDef>.AllDefsListForReading.Where(x => x.plant?.harvestedThingDef == d)
                .SelectMany(x => m.listerThings.ThingsOfDef(x)).OfType<Plant>()
                .Where(p => Crop(p, d) && dm.DesignationOn(p, DesignationDefOf.HarvestPlant) == null &&
                    dm.DesignationOn(p, DesignationDefOf.CutPlant) == null);
            var loose = m.listerThings.ThingsOfDef(d).Where(t => Visible(t) && !t.IsForbidden(Faction.OfPlayer) && !t.IsInAnyStorage());
            return loose.Concat(ores).Concat(plants).Where(t => !m.reservationManager.IsReserved(t))
                .OrderBy(t => t.Position.DistanceToSquared(near)).ThenBy(t => t.thingIDNumber).Take(4)
                .Select(t => (object)new Row
                {
                    ["id"] = t.ThingID, ["at"] = Kit.At(t),
                    ["kind"] = t is Plant ? "harvest" : t.def.mineable ? "mine" : "loose",
                    ["units"] = t is Plant p ? (int)Math.Floor(Harvest.Yield(p)) : t.def.mineable ?
                        (int)Math.Floor(ResourceBudget.MineEstimate(t.def.building.EffectiveMineableYield, t.def.building.mineableDropChance)) : t.stackCount
                }).ToList();
        }

        [Command("resource-plan", "resource balance {what?: item, default WoodLog, need?: additional units beyond open construction, x?,z?: center for up to 4 visible source candidates}. Counts delivered materials on open frames only. Pending mining and harvest are estimates, never guaranteed.", "Read")]
        static object Plan(Args a)
        {
            Map m = CurrentMap();
            if (Has(a, "x") != Has(a, "z")) throw new ArgumentException("give x and z together");
            var d = Has(a, "what") ? Item(Text(a, "what")) : ThingDefOf.WoodLog;
            var r = Read(m, d, Int(a, "need", 0));
            IntVec3 near = Has(a, "x") ? Kit.Cell(a, m) :
                m.mapPawns.FreeColonistsSpawned.FirstOrDefault(p => Kit.Mine(p) && !p.Downed)?.Position ?? m.Center;
            r["near"] = Kit.At(near);
            r["sources"] = Sources(m, d, near);
            r["tick"] = Find.TickManager.TicksGame;
            return r;
        }
    }
}
