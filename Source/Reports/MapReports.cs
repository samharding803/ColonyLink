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
        [Command("diagnose-power", "per grid: present margin, battery time at constant loads, wind/solar sensitivity and unpowered devices. Worst first {limit?: default 8, max 32}", "Read")]
        public static object Power(Args a)
        {
            var m = CurrentMap();
            var r = Snapshot(m);
            var grids = m.powerNetManager.AllNetsListForReading.Where(n => n.powerComps.Count > 0 || n.batteryComps.Count > 0)
                .Select(n =>
                {
                    float spare = 0, variable = 0;
                    int off = 0;
                    foreach (var c in n.powerComps)
                    {
                        if (Lookout.Wants(c)) off++;
                        if (!c.PowerOn) continue;
                        spare += c.PowerOutput;
                        if (c is CompPowerPlantWind || c is CompPowerPlantSolar) variable += Math.Max(0, c.PowerOutput);
                    }
                    float stored = n.CurrentStoredEnergy();
                    return new { n, off, spare, stored, variable };
                }).OrderByDescending(g => g.off).ThenBy(g => g.spare).ToList();
            r["total"] = grids.Count;
            r["deficits"] = grids.Count(g => g.spare < 0);
            r["off"] = grids.Sum(g => g.off);
            r["grids"] = grids.Take(Limit(a)).Select(g => (object)new Row
            {
                ["at"] = Kit.At(g.n.powerComps.FirstOrDefault()?.parent ?? g.n.batteryComps[0].parent),
                ["spareW"] = Math.Round(g.spare, 2),
                ["storedWd"] = Math.Round(g.stored, 2),
                ["hoursEstimate"] = ReportMath.BatteryHours(g.stored, g.spare),
                ["off"] = g.off,
                ["offExamples"] = g.off == 0 ? null : g.n.powerComps.Where(Lookout.Wants).Take(3).Select(c => c.parent.def.label + " " + Kit.At(c.parent)).ToList(),
                ["withoutWindSolarW"] = Math.Round(g.spare - g.variable, 2)
            }).ToList();
            r["note"] = "Hours only for a deficit at unchanged draw and generation. Off counts connected loads asking for power. Disconnected devices are outside grids.";
            return r;
        }

        [Command("temperature-report", "room temperatures and roof gaps {x?,z?: room at cell, or id?: room number, limit?: default 8}. Extreme indoor temperatures first.", "Read")]
        public static object Temperatures(Args a)
        {
            var m = CurrentMap();
            var r = Snapshot(m);
            bool at = Has(a, "x") || Has(a, "z");
            if (at && (Has(a, "id") || !Has(a, "x") || !Has(a, "z")))
                throw new ArgumentException("use either a room id or both x and z");
            Room room = null;
            if (at)
            {
                IntVec3 cell = Kit.Cell(a, m);
                if (cell.Fogged(m) || (room = cell.GetRoom(m)) == null)
                    throw new ArgumentException("choose a visible room cell");
            }
            var rooms = m.regionGrid.AllRooms.Where(x => !x.Fogged && !x.IsDoorway);
            if (room != null) rooms = rooms.Where(x => x == room);
            else if (Has(a, "id")) rooms = rooms.Where(x => x.ID == Int(a, "id"));
            else rooms = rooms.Where(x => !x.PsychologicallyOutdoors && x.CellCount > 1);
            var ordered = rooms.OrderByDescending(x => Math.Abs(x.Temperature - 21f)).ToList();
            if (ordered.Count == 0 && (at || Has(a, "id"))) throw new ArgumentException("no visible room here");
            r["outdoorC"] = Math.Round(m.mapTemperature.OutdoorTemp, 1);
            r["total"] = ordered.Count;
            r["rooms"] = ordered.Take(Limit(a)).Select(x => (object)new Row
            {
                ["id"] = x.ID, ["role"] = x.GetRoomRoleLabel(), ["cells"] = x.CellCount,
                ["tempC"] = Math.Round(x.Temperature, 1), ["openRoof"] = x.OpenRoofCount, ["outdoorTemp"] = x.UsesOutdoorTemperature
            }).ToList();
            r["note"] = "Sorted by distance from 21 C, not by safety. Use heat at a cell to check doors and insulation.";
            return r;
        }

        [Command("emergency-report", "visible hostiles, home fires, casualties and available defenders on this map {limit?: examples per category, default 8}", "Read")]
        public static object Emergency(Args a)
        {
            var m = CurrentMap();
            var r = Snapshot(m);
            int limit = Limit(a);
            var enemies = m.mapPawns.AllPawnsSpawned.Where(p => Kit.Seen(p) && !Kit.Mine(p) && !p.Dead && !p.Downed && p.HostileTo(Faction.OfPlayer)).ToList();
            var fires = m.listerThings.ThingsOfDef(ThingDefOf.Fire).Where(Kit.Seen).OrderByDescending(t => m.areaManager.Home[t.Position]).ToList();
            var people = People(m).ToList();
            var urgent = people.Where(p => p.health.hediffSet.BleedRateTotal > 0f ||
                p.health.hediffSet.hediffs.Any(h => h.Visible && h.IsCurrentlyLifeThreatening) ||
                p.Downed && !p.Deathresting && !p.DevelopmentalStage.Baby()).OrderBy(HealthUtility.TicksUntilDeathDueToBloodLoss).ToList();
            var defenders = people.Where(p => p.Spawned && p.IsColonistPlayerControlled && !p.Downed && !p.InMentalState &&
                p.Awake() && p.DevelopmentalStage.Adult() && !p.WorkTagIsDisabled(WorkTags.Violent) && p.health.capacities.CapableOf(PawnCapacityDefOf.Moving)).ToList();
            r["danger"] = m.dangerWatcher.DangerRating.ToString();
            r["enemies"] = enemies.Count;
            r["enemyExamples"] = enemies.Take(limit).Select(p => p.kindDef.label + " " + Kit.At(p)).ToList();
            r["fires"] = fires.Count;
            r["homeFires"] = fires.Count(t => m.areaManager.Home[t.Position]);
            r["fireLocations"] = fires.Take(limit).Select(Kit.At).ToList();
            r["mobileDefenders"] = defenders.Count;
            r["armed"] = defenders.Count(p => p.equipment?.Primary != null);
            r["urgent"] = urgent.Count;
            r["patients"] = urgent.Take(limit).Select(p => (object)new Row
            {
                ["id"] = p.ThingID, ["name"] = p.LabelShort, ["at"] = Kit.At(p),
                ["down"] = p.Downed,
                ["bleeding"] = p.health.hediffSet.BleedRateTotal > 0f,
                ["bloodLossDeathEstimate"] = p.health.hediffSet.BleedRateTotal > 0f && HealthUtility.TicksUntilDeathDueToBloodLoss(p) is int ticks && ticks < int.MaxValue ? Kit.Clock(ticks) : null,
                ["critical"] = p.health.hediffSet.hediffs.Where(h => h.Visible && h.IsCurrentlyLifeThreatening).Select(h => Kit.Clean(h.LabelCap)).ToList()
            }).ToList();
            r["knownFacts"] = "Visible mobile hostiles and fires, urgent human patients, awake mobile adult colonists capable of violence. Counts do not predict combat outcome.";
            return r;
        }
    }
}
