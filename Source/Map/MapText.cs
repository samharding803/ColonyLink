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

    // Reading the map: text maps, cells, things, rooms.
    public static partial class MapCommands
    {
        const string Marks = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789$%&*+=~^;:<>/|!";
        static readonly string[] Layers =
        {
            "things",
            "terrain",
            "roof",
            "fertility",
            "rooms",
            "zones",
            "light",
            "temperature",
            "beauty",
            "orders",
            "home"
        };
        [Command("map", "a piece of the map as text {x,z,radius?: default 20, or x,z,x2,z2; layer?: things (default)|terrain|roof|fertility|rooms|zones|light|temperature|beauty|orders|home|area:<name>}; top row is north, ? is unseen", "Read")]
        public static object Map(Args a)
        {
            Map m = CurrentMap();
            string layer = Text(a, "layer") ?? "things";
            CellRect r;
            if (Has(a, "x2"))
                r = CellRect.FromLimits(Kit.Cell(a, m), Kit.Cell(a, m, "x2", "z2"));
            else
                r = CellRect.CenteredOn(Kit.Cell(a, m), Mathf.Clamp(Int(a, "radius", 20), 1, 60));
            r = r.ClipInsideMap(m);
            if (r.Area > 15000)
                throw new ArgumentException("at most 15000 cells at once");
            Area area = layer.StartsWith("area:") ? m.areaManager.AllAreas.FirstOrDefault(x => string.Equals(x.Label, layer.Substring(5), StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException("no area " + layer.Substring(5)) : null;
            if (area == null && !Layers.Contains(layer))
                throw new ArgumentException("layers: " + string.Join(", ", Layers) + ", area:<name>");
            var totals = new Dictionary<string, int>();
            var marks = new Dictionary<string, char>();
            var rows = new List<object>();
            var line = new char[r.Width];
            for (int z = r.maxZ; z >= r.minZ; z--)
            {
                for (int x = r.minX; x <= r.maxX; x++)
                {
                    var c = new IntVec3(x, 0, z);
                    string s = c.Fogged(m) ? "?" : area != null ? area[c] ? "#" : "." : Sample(m, c, layer);
                    if (s != "." && s != "?")
                        totals[s] = totals.TryGetValue(s, out int n) ? n + 1 : 1;
                    line[x - r.minX] = s.Length == 1 ? s[0] : marks.TryGetValue(s, out char k) ? k : marks[s] = marks.Count < Marks.Length ? Marks[marks.Count] : '_';
                }

                rows.Add(new string (line));
            }

            return new Row
            {
                ["topLeft"] = r.minX + "," + r.maxZ,
                ["rows"] = rows,
                ["key"] = marks.ToDictionary(p => p.Value.ToString() == "_" ? "_ " + p.Key : p.Value.ToString(), p => (object)p.Key),
                ["totals"] = layer == "things" || totals.Count == 0 ? null : totals.OrderByDescending(p => p.Value).ToDictionary(p => p.Key, p => (object)p.Value),
                ["note"] = layer == "things" ? "# rock, . nothing" : null
            };
        }

        static string Sample(Map m, IntVec3 c, string layer)
        {
            switch (layer)
            {
                case "terrain":
                    return c.GetTerrain(m).defName;
                case "roof":
                {
                    RoofDef r = c.GetRoof(m);
                    return r == null ? "." : r.isThickRoof ? "#" : r.isNatural ? "thin rock" : "built roof";
                }

                case "fertility":
                {
                    float f = m.fertilityGrid.FertilityAt(c);
                    return f <= 0 ? "." : Kit.Pct(f) + "%";
                }

                case "rooms":
                {
                    Room r = c.GetRoom(m);
                    return r == null ? "#" : r.PsychologicallyOutdoors ? "." : r.GetRoomRoleLabel() + " #" + r.ID;
                }

                case "zones":
                    return c.GetZone(m)?.label ?? ".";
                case "light":
                    return Kit.Pct(m.glowGrid.GroundGlowAt(c)) / 10 * 10 + "%";
                case "temperature":
                    return Mathf.RoundToInt(c.GetTemperature(m) / 5f) * 5 + "C";
                case "beauty":
                {
                    int b = Mathf.RoundToInt(BeautyUtility.CellBeauty(c, m));
                    return b == 0 ? "." : b.ToString("+0;-0") + " ";
                }

                case "home":
                    return m.areaManager.Home[c] ? "#" : ".";
                case "orders":
                {
                    var d = m.designationManager.AllDesignationsAt(c).FirstOrDefault()?.def.defName;
                    Thing b = c.GetThingList(m).FirstOrDefault(t => t is Blueprint || t is Frame);
                    return d ?? (b != null ? "build " + (GenConstruct.BuiltDefOf(b.def)?.defName ?? b.def.defName) : ".");
                }
            }

            Thing best = null;
            foreach (Thing t in c.GetThingList(m))
            {
                if (t.def.category == ThingCategory.Mote || t is Filth || !Kit.Seen(t) || !Kit.Known(t.def))
                    continue;
                if (best == null || Rank(t) > Rank(best))
                    best = t;
            }

            if (best == null)
                return ".";
            if (best.def.building?.isNaturalRock == true && !best.def.building.isResourceRock)
                return "#";
            return best is Pawn p ? Kit.Mine(p) && p.RaceProps.Humanlike ? p.LabelShort : p.KindLabel + (p.HostileTo(Faction.OfPlayer) ? " (enemy)" : "") : best is Blueprint || best is Frame ? "planned " + GenConstruct.BuiltDefOf(best.def)?.defName : best.def.defName;
        }

        static int Rank(Thing t) => t is Pawn ? 5 : t.def.IsEdifice() ? 4 : t is Building ? t.def.building.isPowerConduitLike() ? 0 : 3 : t is Blueprint || t is Frame ? 3 : t.def.category == ThingCategory.Item ? 2 : 1;
        static bool isPowerConduitLike(this BuildingProperties b) => b.isPowerConduit;
        [Command("soil", "patches of good ground, biggest first {min?: fertility %, default 140 = rich soil, x,z,x2,z2?: only there}", "Read")]
        public static object Soil(Args a)
        {
            Map m = CurrentMap();
            float min = Int(a, "min", 140) / 100f;
            var left = new HashSet<IntVec3>((Kit.HasCells(a) ? Kit.Cells(a, m, 70000) : m.AllCells).Where(c => !c.Fogged(m) && m.fertilityGrid.FertilityAt(c) >= min));
            int total = left.Count;
            var found = new List<List<IntVec3>>();
            while (left.Count > 0)
            {
                var patch = new List<IntVec3>();
                var todo = new Stack<IntVec3>();
                IntVec3 f = left.First();
                left.Remove(f);
                todo.Push(f);
                while (todo.Count > 0)
                {
                    IntVec3 c = todo.Pop();
                    patch.Add(c);
                    foreach (IntVec3 d in GenAdj.CardinalDirections)
                        if (left.Remove(c + d))
                            todo.Push(c + d);
                }

                found.Add(patch);
            }

            var t = Kit.Table(new[] { "cells", "box", "roofed", "best%" }, found.Where(p => p.Count > 3).OrderByDescending(p => p.Count).Select(p => new object[] { p.Count, p.Min(c => c.x) + "," + p.Min(c => c.z) + " to " + p.Max(c => c.x) + "," + p.Max(c => c.z), p.Count(c => c.Roofed(m)), Kit.Pct(p.Max(c => m.fertilityGrid.FertilityAt(c))) }), 25);
            t["total"] = total;
            return t;
        }

        [Command("cell", "everything about a cell {x,z}", "Read")]
        public static object Cell(Args a)
        {
            Map m = CurrentMap();
            IntVec3 c = Kit.Cell(a, m);
            if (c.Fogged(m))
                return new Row
                {
                    ["seen"] = false
                };
            Room r = c.GetRoom(m);
            CompPower pw = c.GetTransmitter(m)?.PowerComp;
            return new Row
            {
                ["terrain"] = c.GetTerrain(m).label,
                ["roof"] = c.GetRoof(m)?.label,
                ["fertility%"] = Kit.Pct(m.fertilityGrid.FertilityAt(c)),
                ["light%"] = Kit.Pct(m.glowGrid.GroundGlowAt(c)),
                ["C"] = c.GetTemperature(m),
                ["room"] = r == null || r.PsychologicallyOutdoors ? null : r.GetRoomRoleLabel() + " #" + r.ID,
                ["zone"] = c.GetZone(m)?.label,
                ["plan"] = c.GetPlan(m)?.RenamableLabel,
                ["home"] = m.areaManager.Home[c],
                ["wired"] = pw != null ? (object)true : null,
                ["walkable"] = c.Walkable(m),
                ["polluted"] = c.IsPolluted(m) ? (object)true : null,
                ["things"] = c.GetThingList(m).Where(t => Kit.Seen(t) && Kit.Known(t.def)).Select(t => (object)(t.ThingID + " " + t.LabelCap.StripTags())).ToList(),
                ["orders"] = m.designationManager.AllDesignationsAt(c).Concat(c.GetThingList(m).SelectMany(t => m.designationManager.AllDesignationsOn(t))).Select(d => (object)d.def.defName).Distinct().ToList()
            };
        }

        // The game keeps ready-made lists of most groups, so only those are searched.
        static List<Thing> Source(Map m, string g)
        {
            ThingRequestGroup? q = g switch
            {
                "items" or "food" or "chunks" => ThingRequestGroup.HaulableEver,
                "plants" or "trees" => ThingRequestGroup.Plant,
                "weapons" => ThingRequestGroup.Weapon,
                "apparel" => ThingRequestGroup.Apparel,
                "medicine" => ThingRequestGroup.Medicine,
                "corpses" => ThingRequestGroup.Corpse,
                "beds" => ThingRequestGroup.Bed,
                "filth" => ThingRequestGroup.Filth,
                "mine" or "storage" or "benches" or "doors" => ThingRequestGroup.BuildingArtificial,
                _ => (ThingRequestGroup? )null
            };
            return q == null ? m.listerThings.AllThings : m.listerThings.ThingsInGroup(q.Value);
        }

        // Checks the kind first; a full label is only built for things that can have a name of their own.
        static bool Named(Thing t, string find, Dictionary<ThingDef, bool> kinds)
        {
            if (find == null)
                return true;
            if (!kinds.TryGetValue(t.def, out bool hit))
                kinds[t.def] = hit = Kit.Match(find, t.def.defName, t.def.label);
            if (hit)
                return true;
            if (t is Plant || t is Filth || t.def.building?.isNaturalRock == true)
                return false;
            return Kit.Match(find, t.LabelNoCount);
        }
    }
}
