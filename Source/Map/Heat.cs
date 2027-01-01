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

    // How hot a room gets from fire and what that does to people, worked out with the game's own numbers.
    public static class Heat
    {
        [Command("heat", "temperature of a room or tunnel, whether it holds heat, what burns in it, and a forecast with fires {x,z: a cell inside, fires?: burning tiles, default what burns now or 5, fireSize?: 0.1 to 1.75, default 1, start?: C, comfort?: highest comfortable C of the people in it, default a naked human, shutDoors?: true reckons as if the doors were shut}", "Read")]
        public static object Forecast(Args a)
        {
            Map m = CurrentMap();
            IntVec3 at = Kit.Cell(a, m);
            if (at.Fogged(m))
                throw new ArgumentException("not seen yet");
            Room room = at.GetRoom(m) ?? throw new ArgumentException("that cell is a wall; give one inside the room");
            float outside = m.mapTemperature.OutdoorTemp;
            var row = new Row { ["C"] = Math.Round(room.Temperature, 1), ["outdoorC"] = Math.Round(outside, 1) };
            if (room.IsDoorway)
                throw new ArgumentException("that is a doorway; give a cell of the room beside it");
            row["holdsHeat"] = !room.UsesOutdoorTemperature;
            var cells = room.Cells.ToList();
            if (room.TouchesMapEdge)
            {
                row["why"] = "it is open to the outdoors: a gap without a door counts as outside, so heat never builds up. Close every gap with a wall or a door; a door may stand open";
                return row;
            }

            int open = room.OpenRoofCount, most = Mathf.CeilToInt(cells.Count * 0.25f) - 1;
            row["cells"] = cells.Count;
            row["noRoof"] = open == 0 ? null : open + " cells: " + string.Join(" ", cells.Where(c => !c.Roofed(m)).Take(30).Select(c => Kit.At(c)));
            if (room.UsesOutdoorTemperature)
            {
                row["why"] = "too much roof is missing: at most " + most + " cells may be open";
                return row;
            }

            var doors = room.BorderCells.Where(c => c.InBounds(m)).Select(c => c.GetDoor(m)).Where(d => d != null).Distinct().ToList();
            bool shut = Bool(a, "shutDoors") == true;
            row["doors"] = doors.Select(d => (object)(Kit.At(d.Position) + (d.Open ? " open" : " shut") + (d.HoldOpen ? ", set to stay open" + (d.Open ? "" : " once someone walks through") : ""))).ToList();
            var vents = room.BorderCells.Where(c => c.InBounds(m)).Select(c => c.GetEdifice(m)).OfType<Building_Vent>().Distinct().Select(v => (object)Kit.At(v)).ToList();
            row["vents"] = vents.Count == 0 ? null : vents;

            // What can burn: a fire on a tile without fuel goes out within seconds.
            var fuel = new Dictionary<string, int>();
            int tiles = 0, burning = 0;
            foreach (IntVec3 c in cells)
            {
                bool burns = false;
                if (c.TerrainFlammableNow(m))
                {
                    burns = true;
                    Add(fuel, "floor " + c.GetTerrain(m).defName);
                }

                foreach (Thing t in c.GetThingList(m))
                    if (t is Fire)
                        burning++;
                    else if (!(t is Pawn) && t.def.category != ThingCategory.Mote && t.GetStatValue(StatDefOf.Flammability) > 0.01f && Kit.Seen(t))
                    {
                        burns = true;
                        Add(fuel, t.def.defName);
                    }

                if (burns)
                    tiles++;
            }

            row["burningNow"] = burning;
            row["tilesThatBurn"] = tiles;
            row["fuel"] = fuel.Count == 0 ? "nothing in here burns, so a fire goes out almost at once" : (object)fuel.OrderByDescending(p => p.Value).Take(15).ToDictionary(p => p.Key, p => (object)p.Value);

            int fires = Has(a, "fires") ? Mathf.Clamp(Int(a, "fires"), 0, cells.Count) : burning > 0 ? burning : 5;
            float size = Has(a, "fireSize") ? Mathf.Clamp((float)Kit.Num(a["fireSize"]), 0.1f, 1.75f) : 1f;
            float comfort = Has(a, "comfort") ? (float)Kit.Num(a["comfort"]) : GenTemperature.ComfortableTemperatureRange(ThingDefOf.Human).max;
            float temp = Has(a, "start") ? (float)Kit.Num(a["start"]) : room.Temperature;
            float n = cells.Count, thick = cells.Count(c => c.GetRoof(m)?.isThickRoof == true) / n, none = open / n, thin = 1f - thick - none;
            var walls = room.TempTracker.EqualizeCellsForReading;
            float air = 0f;
            int airs = 0;
            foreach (IntVec3 c in walls)
                if (GenTemperature.TryGetDirectAirTemperatureForCell(c, m, out float t))
                {
                    air += t;
                    airs++;
                }

            float beyond = airs == 0 ? 0f : air / airs;
            int ways = shut ? 0 : doors.Count(d => d.Open);
            float sick = 0f, harm = 0f, top = temp;
            int? down = null, dead = null, hurt = null;
            var line = new Row();
            const int End = 60 * 600;
            for (int tick = 1; tick <= End; tick++)
            {
                if (tick % 150 == 0)
                    temp += fires * size * 160f / n;
                if (tick % 120 == 0)
                {
                    float d = outside - temp, far = Mathf.Abs(d) < 100f ? d : Mathf.Sign(d) * 100f + 5f * (d - Mathf.Sign(d) * 100f);
                    float wall = airs * (beyond - temp) + (walls.Count - airs) * 0.5f * d;
                    temp += far * thin * 0.00005f * 120f + far * none * 0.0007f * 120f + wall * 120f * 0.00017f / n + Mathf.Min(0f, 15f - temp) * thick * 0.00005f * 120f;
                }

                foreach (Building_Door d in doors)
                    if (tick % (shut || !d.Open ? d.def.building.doorTempEqualizeIntervalClosed : d.def.building.doorTempEqualizeIntervalOpen) == 0)
                        temp += (outside - temp) / 2f * d.def.building.doorTempEqualizeRate / n;
                if (tick % 819 == 0)
                    temp += vents.Count * (outside - temp) / 2f * 14f / n;
                temp = Mathf.Clamp(temp, -273f, 1000f);
                top = Mathf.Max(top, temp);
                if (tick % 60 == 0)
                {
                    float over = temp - comfort - 10f;
                    if (over > 0f)
                        sick += Mathf.Max(HediffGiver_Heat.TemperatureOverageAdjustmentCurve.Evaluate(over) * 0.0000645f, 0.000375f);
                    if (sick >= 0.62f && down == null)
                        down = tick / 60;
                    if (sick >= 1f && dead == null)
                        dead = tick / 60;
                }

                if (tick % 420 == 0 && temp > comfort + 150f)
                {
                    harm += Mathf.Max(3f, HediffGiver_Heat.TemperatureOverageAdjustmentCurve.Evaluate(temp - comfort - 150f) * 0.06f);
                    hurt = hurt ?? tick / 60;
                }

                if (new[] { 10, 20, 30, 60, 120, 300, 600 }.Any(s => s * 60 == tick))
                    line["after " + tick / 60 + "s"] = Mathf.RoundToInt(temp) + "C, heatstroke " + Kit.Pct(Mathf.Min(1f, sick)) + "%, burns " + Mathf.RoundToInt(harm) + " damage";
            }

            row["forecast"] = new Row
            {
                ["fires"] = fires + " tiles burning the whole time, size " + size,
                ["doorsOpen"] = ways,
                ["hottestC"] = Mathf.RoundToInt(top),
                ["inside"] = line,
                ["airBurnsFromS"] = hurt ?? (object)"never",
                ["collapseAfterS"] = down ?? (object)"not within 600s",
                ["deadAfterS"] = dead ?? (object)"not within 600s",
                ["for"] = "someone inside all that time, comfortable up to " + Mathf.RoundToInt(comfort) + "C; heatstroke starts 10C above that, the air itself burns 150C above. Seconds are at normal speed. Flames on a person come on top"
            };
            row["mechsFeelHeat"] = Feels("Mech_Scyther");
            row["insectsFeelHeat"] = Feels("Megaspider");
            row["rules"] = "Heat per fire is shared by all cells, so a small tunnel gets hotter. An open door loses a little, a gap without a door loses all. Thick rock roof keeps heat best, then built roof. Only fire heats this much; heaters stop at their set temperature.";
            return row;
        }

        static void Add(Dictionary<string, int> d, string k) => d[k] = d.TryGetValue(k, out int n) ? n + 1 : 1;
        static object Feels(string def) => DefDatabase<ThingDef>.GetNamedSilentFail(def)?.race is RaceProperties r ? r.hediffGiverSets != null && r.hediffGiverSets.Any(s => s.hediffGivers.Any(g => g is HediffGiver_Heat)) : (object)null;
    }
}
