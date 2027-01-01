using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // A plan is a bounded, single-use offer for one complete stack. Never create jobs from a read.
    internal static class Hauling
    {
        sealed class Plan
        {
            internal string Id = Guid.NewGuid().ToString("N");
            internal int Tick = Find.TickManager.TicksGame, Count, JobId = -1;
            internal string Scope = Snapshot.Scope;
            internal IntVec3 Source, Cell;
            internal Pawn Who;
            internal Thing Item;
            internal Zone_Stockpile Zone;
            internal bool Frozen;
            internal string Observe()
            {
                if (Item.Destroyed || Who.Destroyed || Zone.Map == null) return "unverified";
                if (Item.Spawned && Item.Map == Zone.Map && Item.Position == Cell && Zone.Cells.Contains(Cell)
                    && Item.stackCount >= Count) return "completed";
                if (Who.CurJob?.loadID == JobId) return "in progress";
                if (Who.jobs.jobQueue.Any(q => q.job.loadID == JobId)) return "accepted";
                return "unverified"; // Split/merged stacks cannot be identified safely.
            }
        }

        static readonly List<Plan> offers = new List<Plan>();
        internal static void Reset() => offers.Clear();
        internal static Func<string> Observer(string key) => Get(key).Observe;
        static Plan Get(string key) => offers.FirstOrDefault(p => p.Id == key &&
            RequestShape.Fresh(p.Scope, Snapshot.Scope, p.Tick, Find.TickManager.TicksGame, 1800))
            ?? throw new ArgumentException("missing, stale or used plan; inspect storage again");

        static bool CanWork(Pawn p) => p.Spawned && p.IsColonistPlayerControlled && !p.Downed && !p.Drafted &&
            !p.InMentalState && p.Awake() && p.carryTracker?.CarriedThing == null && p.jobs?.jobQueue.Count == 0 &&
            p.CurJob?.playerForced != true && p.workSettings?.WorkIsActive(WorkTypeDefOf.Hauling) == true;

        static bool Available(Pawn p, Thing item, Map m) =>
            CanWork(p) && p.Map == m && item.Spawned && item.Map == m && !item.IsForbidden(p) &&
            !item.Position.Fogged(m) && item.Position.InAllowedArea(p) && !Coop.Foreign(item) &&
            p.carryTracker.AvailableStackSpace(item.def) >= item.stackCount &&
            p.CanReserveAndReach(item, PathEndMode.ClosestTouch, Danger.Some) &&
            HaulAIUtility.PawnCanAutomaticallyHaulFast(p, item, false);

        static bool Fits(Pawn p, Thing t, Zone_Stockpile z, IntVec3 cell, bool frozen) =>
            z.Map == p.Map && z.HaulDestinationEnabled && z.Accepts(t) && z.Cells.Contains(cell) &&
            !cell.Fogged(z.Map) && cell.InAllowedArea(p) && cell.GetFirstItem(z.Map) == null &&
            StoreUtility.IsGoodStoreCell(cell, z.Map, t, p, Faction.OfPlayer) &&
            p.CanReserveAndReach(cell, PathEndMode.OnCell, Danger.Some) &&
            (!frozen || GenTemperature.GetTemperatureForCell(cell, z.Map) <= 0);

        [Command("optimize-storage", "audit stockpile zones {limit?: 1-32}; capacity, temperature range now and rejected items. No changes.", "Read")]
        static object Storage(Args a)
        {
            Map m = CurrentMap();
            var all = m.zoneManager.AllZones.OfType<Zone_Stockpile>().ToList();
            var rows = new List<object>();
            foreach (var z in all.Take(Math.Clamp(Int(a, "limit", 12), 1, 32)))
            {
                var cells = z.Cells.Where(c => !c.Fogged(m)).ToList();
                if (cells.Count == 0) continue;
                var temps = cells.Select(c => GenTemperature.GetTemperatureForCell(c, m)).ToList();
                var stock = cells.Select(c => c.GetFirstItem(m)).Where(t => t != null).ToList();
                int rejected = stock.Count(t => !z.Accepts(t));
                rows.Add(new Row {
                    ["zone"] = "zone#" + z.ID, ["name"] = z.label, ["priority"] = z.settings.Priority.ToString(),
                    ["cells"] = cells.Count, ["unoccupied"] = cells.Count - stock.Count, ["rejected"] = rejected,
                    ["rangeC"] = new List<object> { Math.Round(temps.Min(), 1), Math.Round(temps.Max(), 1) },
                    ["suggest"] = rejected > 0 ? "check filters and move rejected items" : stock.Count == cells.Count ?
                        "no empty cells; check stack space or expand" : temps.Min() <= 0 && temps.Max() > 0 ?
                        "part of this zone is above freezing" : null });
            }
            return new Row { ["zones"] = rows, ["more"] = all.Count - rows.Count, ["note"] = "visible stockpile cells only; unoccupied does not mean reachable" };
        }

        [Command("haul-to-storage", "plan a haul {find: item, to?: zone#N, id?: pawn, frozen?: true for cells at or below 0 C, limit?: stacks to inspect, 1-32}. Does not issue orders. Specify pawn and destination for a single-use plan, single-player only.", "Read")]
        static object Haul(Args a)
        {
            Map m = CurrentMap();
            string find = Text(a, "find") ?? throw new ArgumentException("give an item name");
            string to = Text(a, "to");
            bool frozen = Bool(a, "frozen") == true;
            Pawn who = Has(a, "id") ? Kit.Pawn(a) : null;
            if (who != null && !m.mapPawns.FreeColonistsSpawned.Contains(who))
                throw new ArgumentException("choose a colonist on this map");
            var zones = m.zoneManager.AllZones.OfType<Zone_Stockpile>().Where(z => to == null || "zone#" + z.ID == to)
                .OrderByDescending(z => z.settings.Priority).ThenBy(z => z.ID).ToList();
            if (!zones.Any()) throw new ArgumentException("no matching stockpile; see optimize-storage");
            var workers = m.mapPawns.FreeColonistsSpawned.Where(p => (who == null || p == who) && CanWork(p)).Take(8).ToList();
            var all = m.listerThings.ThingsInGroup(ThingRequestGroup.HaulableEver)
                .Where(t => t.def.category == ThingCategory.Item && !t.Position.Fogged(m) && !Coop.Foreign(t) &&
                    Kit.Match(find, t.def.defName, t.def.label)).ToList();
            var types = all.Select(t => t.def).Distinct().ToList();
            if (types.Count > 1)
            {
                var exact = types.Where(d => d.defName.Equals(find, StringComparison.OrdinalIgnoreCase) || string.Equals(d.label, find, StringComparison.OrdinalIgnoreCase)).ToList();
                if (exact.Count != 1) throw new ArgumentException("ambiguous item, choose: " + string.Join(", ", types.Take(12).Select(d => d.defName)));
                all = all.Where(t => t.def == exact[0]).ToList();
            }
            var eligible = all.Where(t => !t.IsForbidden(Faction.OfPlayer) && !StoreUtility.IsInValidStorage(t)).ToList();
            Plan plan = null;
            int scanned = 0, checks = 0;
            foreach (Thing item in eligible.OrderBy(t => who == null ? 0f : t.Position.DistanceToSquared(who.Position))
                .ThenBy(t => t.thingIDNumber).Take(Math.Clamp(Int(a, "limit", 12), 1, 32)))
            {
                scanned++;
                foreach (Pawn p in workers.Where(p => Available(p, item, m)))
                {
                    foreach (var z in zones.Where(z => z.Accepts(item)))
                    {
                        foreach (var c in z.Cells)
                        {
                            if (++checks > 256) goto Done;
                            if (!Fits(p, item, z, c, frozen)) continue;
                            plan = new Plan { Who = p, Item = item, Source = item.Position, Zone = z, Cell = c, Frozen = frozen, Count = item.stackCount };
                            goto Done;
                        }
                    }
                }
            }
        Done:
            var r = new Row { ["visibleStacks"] = all.Count, ["visibleUnits"] = all.Sum(t => t.stackCount),
                ["notForbiddenOrStored"] = eligible.Count, ["checked"] = scanned, ["workers"] = workers.Select(p => (object)p.ThingID).ToList(),
                ["note"] = "one whole stack per plan; only empty stockpile cells, up to 8 workers and 256 cells checked. No jobs issued." };
            if (plan == null)
            {
                r["reason"] = workers.Count == 0 ? "no available awake hauler" : eligible.Count == 0 ? "no matching loose, allowed stacks" :
                    "no verified route in sample; check capacity, filters, reservations, allowed area or temperature";
                return r;
            }
            r["candidate"] = new Row { ["id"] = plan.Who.ThingID, ["item"] = plan.Item.ThingID, ["count"] = plan.Count, ["from"] = Kit.At(plan.Source),
                ["to"] = "zone#" + plan.Zone.ID, ["at"] = Kit.At(plan.Cell), ["temperatureC"] = Math.Round(GenTemperature.GetTemperatureForCell(plan.Cell, m), 1) };
            if (who != null && to != null && !Coop.On && !Coop.Foreign(m) && !LinkMod.Settings.readOnly)
            {
                if (offers.Count >= 16) offers.RemoveAt(0);
                offers.Add(plan);
                r["plan"] = plan.Id;
            }
            else r["reason"] = "execution needs explicit id and to, own map, single-player and orders enabled";
            return r;
        }

        [Command("haul-confirm", "only on the player's instruction: queue the one inspected stack {plan} from haul-to-storage. Rechecks everything, single-player only. Read order-status for delivery.", "Act")]
        static object Confirm(Args a)
        {
            if (Coop.On || LinkMod.Settings.readOnly || Coop.Foreign(CurrentMap()))
                throw new InvalidOperationException("cannot confirm hauling here");
            var plan = Get(Text(a, "plan"));
            offers.Remove(plan);
            var p = Kit.Commanded(plan.Who);
            var t = plan.Item;
            if (!Available(p, t, CurrentMap()) || t.Position != plan.Source || t.stackCount != plan.Count ||
                StoreUtility.IsInValidStorage(t) || !CurrentMap().zoneManager.AllZones.Contains(plan.Zone) ||
                !Fits(p, t, plan.Zone, plan.Cell, plan.Frozen))
                throw new InvalidOperationException("haul changed or blocked; request a new plan");
            Job job = HaulAIUtility.HaulToCellStorageJob(p, t, plan.Cell, true);
            if (job == null || job.targetA.Thing != t || job.targetB.Cell != plan.Cell || job.count < plan.Count)
                throw new InvalidOperationException("could not create this exact haul");
            job.haulOpportunisticDuplicates = false;
            job.count = plan.Count;
            plan.JobId = job.loadID;
            if (!p.jobs.TryTakeOrderedJob(job, JobTag.Misc, true)) throw new InvalidOperationException("pawn refused the haul");
            return new Row { ["submitted"] = t.ThingID, ["to"] = Kit.At(plan.Cell), ["quantity"] = plan.Count };
        }
    }
}
