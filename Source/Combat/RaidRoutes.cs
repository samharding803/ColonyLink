using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // Where attackers would walk and what draws them, by the game's own path finder and its rules for picking what to smash.
    public static class RaidRoutes
    {
        internal static readonly TraverseParms Walk = TraverseParms.For(TraverseMode.NoPassClosedDoors, Danger.Deadly);
        internal static readonly TraverseParms Break = TraverseParms.For(TraverseMode.PassAllDestroyableThings, Danger.Deadly);

        [Command("raid-routes", "where attackers would come in {from?: north|east|south|west or \"x,z\", default all four sides, gate?: \"x,z\" the cell where your kill box starts, needed when it has no door}: the way they walk from the map edge to the beds, the way sappers would dig, buildings outside that draw them off, and ways in that miss the gate", "Read")]
        public static object Routes(Args a)
        {
            Map m = CurrentMap();
            IntVec3? gate = Has(a, "gate") ? Spot(Text(a, "gate"), m) : (IntVec3?)null;
            var beds = m.listerBuildings.AllBuildingsColonistOfClass<Building_Bed>().Where(b => b.OwnersForReading.Any() && b.def.building.bed_humanlike).Select(b => b.Position).ToList();
            if (beds.Count == 0)
                beds = m.mapPawns.FreeColonistsSpawned.Select(p => p.Position).ToList();
            if (beds.Count == 0)
                throw new InvalidOperationException("nobody of yours lives on this map");
            float mx = (float)beds.Average(b => b.x), mz = (float)beds.Average(b => b.z);
            IntVec3 home = beds.OrderBy(b => (b.x - mx) * (b.x - mx) + (b.z - mz) * (b.z - mz)).First();

            string from = Text(a, "from");
            string[] sides = { "north", "east", "south", "west" };
            var starts = new List<(string, IntVec3)>();
            if (from != null && from.Contains(","))
                starts.Add((from, Spot(from, m)));
            else
                foreach (string s in from == null ? sides : sides.Contains(from.ToLowerInvariant()) ? new[] { from.ToLowerInvariant() } : throw new ArgumentException("from is north, east, south, west or \"x,z\""))
                    starts.Add((s, Edge(m, s)));

            // Everything an attacker can walk to without going through a door or the gate.
            var outside = Flood(m, starts.Where(s => s.Item2.IsValid).Select(s => s.Item2), c => c == gate || c.GetDoor(m) != null, null, out _);
            var want = m.listerBuildings.allBuildingsColonist.Where(b => TrashUtility.ShouldTrashBuilding(b) && !b.def.building.isInert && !b.def.IsFrame).ToList();
            bool Out(Building b) => b.OccupiedRect().ExpandedBy(1).Any(c => c.InBounds(m) && outside.Contains(c));

            var routes = new List<object>();
            foreach (var(name, start)in starts)
            {
                if (!start.IsValid)
                {
                    routes.Add(new Row { ["from"] = name, ["note"] = "nobody can walk in on this side" });
                    continue;
                }

                var r = new Row { ["from"] = name + (name.Contains(",") ? "" : " " + Kit.At(start)) };
                r["walk"] = (object)Way(m, start, home, Walk, gate) ?? "no open way in: they stay outside, smash what they reach there, then dig or break in";
                r["dig"] = Way(m, start, home, Break, gate);
                var near = want.Where(b => m.reachability.CanReach(start, b, PathEndMode.Touch, TraverseMode.NoPassClosedDoors, Danger.Some)).ToList();
                int o = near.Count(Out);
                r["canWalkToBuildings"] = near.Count;
                r["ofThoseOutside%"] = near.Count == 0 ? (object)null : Kit.Pct(o / (float)near.Count);
                routes.Add(r);
            }

            var row = new Row
            {
                ["to"] = "the beds at " + Kit.At(home),
                ["routes"] = routes,
                ["outside"] = want.Where(Out).GroupBy(b => b.def.defName).OrderByDescending(g => g.Count()).Take(40).ToDictionary(g => g.Key, g => (object)(g.Count() + " at " + string.Join(" ", g.Take(6).Select(b => Kit.At(b.Position))) + (g.Count() > 6 ? " ..." : "")))
            };
            var closed = m.listerBuildings.AllBuildingsColonistOfClass<Building_Door>().Where(d => d.HoldOpen && !d.Open).Select(d => (object)Kit.At(d.Position)).ToList();
            row["doorsStillShut"] = closed.Count == 0 ? null : new Row { ["at"] = closed, ["note"] = "set to stay open, but shut until one of yours walks through; attackers cannot walk in there before that" };
            if (outside.Contains(home))
                row["open"] = "the beds can be reached without any door" + (gate == null ? "; if the kill box has no door, give gate" : ", and without the gate");
            if (gate != null)
            {
                Flood(m, starts.Where(s => s.Item2.IsValid).Select(s => s.Item2), c => c == gate, home, out var other);
                row["waysPastTheGate"] = other == null ? "none: whoever walks in has to use the gate" : (object)new Row { ["path"] = Corners(m, other), ["doors"] = Doors(m, other) };
            }

            row["rules"] = "A normal raid fights people it can reach or shoot within 65 tiles, then smashes things close by, then walks to a random building of yours that it can reach, inside or outside, and only then to people. Walls are rarely picked. The length of the way in does not matter to it. Sappers and breachers dig (dig is close to a sapper's way; breachers vary). Drop pods and tunnelers skip all of this. A prediction for the map as it is now.";
            return row;
        }

        internal static IntVec3 Spot(string s, Map m)
        {
            string[] p = s.Split(',');
            if (p.Length != 2 || !int.TryParse(p[0].Trim(), out int x) || !int.TryParse(p[1].Trim(), out int z))
                throw new ArgumentException("give a cell as \"x,z\"");
            var c = new IntVec3(x, 0, z);
            return c.InBounds(m) ? c : throw new ArgumentException("off the map: " + s);
        }

        // The place nearest the middle of a side where the game lets a raid walk in.
        static IntVec3 Edge(Map m, string side)
        {
            int w = m.Size.x, h = m.Size.z;
            bool flat = side == "north" || side == "south";
            int n = flat ? w : h;
            foreach (int i in Enumerable.Range(0, n).OrderBy(i => Math.Abs(i - n / 2)))
            {
                IntVec3 c = side == "north" ? new IntVec3(i, 0, h - 1) : side == "south" ? new IntVec3(i, 0, 0) : side == "east" ? new IntVec3(w - 1, 0, i) : new IntVec3(0, 0, i);
                if (c.Standable(m) && !c.Fogged(m) && !m.roofGrid.Roofed(c) && m.reachability.CanReachColony(c))
                    return c;
            }

            return IntVec3.Invalid;
        }

        internal static Row Way(Map m, IntVec3 start, IntVec3 to, TraverseParms how, IntVec3? gate)
        {
            PathFinderCostTuning cost = PathFinderCostTuning.DefaultTuning;
            cost.costBlueprintFrame = 0;
            using (PawnPath p = m.pathFinder.FindPathNow(start, to, how, cost))
            {
                if (!p.Found)
                    return null;
                var cells = p.NodesReversed.AsEnumerable().Reverse().ToList();
                var r = new Row
                {
                    ["tiles"] = cells.Count,
                    ["seconds"] = Mathf.RoundToInt(p.TotalCost / 60f),
                    ["path"] = Corners(m, cells),
                    ["doors"] = Doors(m, cells),
                    ["usesGate"] = gate == null ? (object)null : cells.Contains(gate.Value)
                };
                if (how.mode == TraverseMode.PassAllDestroyableThings)
                {
                    r.Remove("seconds");
                    var hit = cells.Where(c => !c.Fogged(m)).Select(c => (c, b: c.GetEdifice(m))).Where(x => x.b != null && (x.b.def.passability == Traversability.Impassable || x.b is Building_Door d && !d.FreePassage)).ToList();
                    r["breaks"] = hit.Count == 0 ? "nothing" : (object)hit.Take(25).Select(x => (object)(x.b.def.defName + " " + Kit.At(x.c))).ToList();
                    r["breaksInAll"] = hit.Count > 25 ? hit.Count : (object)null;
                }

                return r;
            }
        }

        static object Doors(Map m, List<IntVec3> cells)
        {
            var l = cells.Where(c => !c.Fogged(m) && c.GetDoor(m) != null).Select(c => (object)(Kit.At(c) + (c.GetDoor(m).FreePassage ? " open" : " shut"))).ToList();
            return l.Count == 0 ? null : l;
        }

        // Only the turns, without wobbles of up to two tiles.
        static string Corners(Map m, List<IntVec3> p)
        {
            var keep = new SortedSet<int> { 0, p.Count - 1 };
            var todo = new Stack<(int, int)>();
            todo.Push((0, p.Count - 1));
            while (todo.Count > 0)
            {
                var(i, j) = todo.Pop();
                float far = 2f;
                int at = -1;
                Vector2 s = new Vector2(p[i].x, p[i].z), d = new Vector2(p[j].x, p[j].z) - s;
                for (int k = i + 1; k < j; k++)
                {
                    Vector2 q = new Vector2(p[k].x, p[k].z) - s;
                    float t = d.sqrMagnitude < 0.01f ? 0f : Mathf.Clamp01((q.x * d.x + q.y * d.y) / d.sqrMagnitude);
                    float off = (q - d * t).magnitude;
                    if (off > far)
                    {
                        far = off;
                        at = k;
                    }
                }

                if (at < 0)
                    continue;
                keep.Add(at);
                todo.Push((i, at));
                todo.Push((at, j));
            }

            return string.Join(" > ", keep.Select(i => p[i].Fogged(m) ? "unseen" : Kit.At(p[i])));
        }

        // Every cell that can be walked to, and the shortest way to one of them. Shut doors stop it, and so does what stop says.
        static HashSet<IntVec3> Flood(Map m, IEnumerable<IntVec3> starts, Func<IntVec3, bool> stop, IntVec3? to, out List<IntVec3> way)
        {
            var came = new Dictionary<IntVec3, IntVec3>();
            var next = new Queue<IntVec3>();
            foreach (IntVec3 s in starts)
                if (!came.ContainsKey(s))
                {
                    came[s] = s;
                    next.Enqueue(s);
                }

            way = null;
            while (next.Count > 0)
            {
                IntVec3 c = next.Dequeue();
                if (c == to)
                {
                    way = new List<IntVec3> { c };
                    while (came[c] != c)
                        way.Add(c = came[c]);
                    way.Reverse();
                    break;
                }

                foreach (IntVec3 d in GenAdj.CardinalDirections)
                {
                    IntVec3 n = c + d;
                    if (!n.InBounds(m) || came.ContainsKey(n) || !n.Walkable(m) || stop(n) || n.GetDoor(m) is Building_Door door && !door.FreePassage)
                        continue;
                    came[n] = c;
                    next.Enqueue(n);
                }
            }

            return new HashSet<IntVec3>(came.Keys);
        }
    }
}
