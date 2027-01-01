using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // The open drawing, the saved ones, and those that wait for rock to be mined.
    public static partial class Designs
    {
        public static Draft Now;
        static Draft before; // for taking back a change to the drawing
        static readonly List<Draft> working = new List<Draft>(); // waits for rock to be mined
        static Row told; // what was last found out about the drawing

        static string Dir => Path.Combine(Link.Folder, "designs");
        static readonly Store store = new Store(".building.json", () => working.Clear(), d => working.AddRange(Store.List(d, "designs").Cast<Dictionary<string, object>>().Select(r => Unpack(r, new List<string>())).Where(x => x.Map != null)), () => new Row { ["designs"] = working.Select(Pack).ToList() });

        // ---------- reading a design ----------

        static BuildableDef Named(string name)
        {
            BuildableDef d = DesignateCommands.Button(name)?.PlacingDef ?? (BuildableDef)DefDatabase<TerrainDef>.GetNamedSilentFail(name) ?? DefDatabase<ThingDef>.GetNamedSilentFail(name);
            return d != null && d.BuildableByPlayer ? d : throw new ArgumentException("nothing to build is called " + name + "; see buildable");
        }

        static ThingDef Material(BuildableDef d, string name, ThingDef usual, Map m)
        {
            if (!d.MadeFromStuff)
                return null;
            var fits = GenStuff.AllowedStuffsFor(d).ToList();
            if (name != null)
            {
                ThingDef s = Kit.Def<ThingDef>(name, "material");
                return fits.Contains(s) ? s : throw new ArgumentException(d.defName + " cannot be made of " + s.defName);
            }

            return usual != null && fits.Contains(usual) ? usual : fits.OrderByDescending(s => m.resourceCounter.GetCount(s)).First();
        }

        // corner: x,z is the lower left corner of what the thing covers, as in the rows.
        static Draft.Part Part(Args a, IntVec3 at, ThingDef usual, Map m)
        {
            BuildableDef d = Named(Text(a, "def") ?? throw new ArgumentException("missing def"));
            int r = Int(a, "rot", 0);
            if (r < 0 || r > 3)
                throw new ArgumentException("rot is 0-3");
            var rot = new Rot4(r);
            CellRect size = Draft.Covers(d, IntVec3.Zero, rot);
            return new Draft.Part { Def = d, Stuff = Material(d, Text(a, "stuff"), usual, m), Rot = rot, At = Draft.CenterFor(d, rot, new CellRect(at.x, at.z, size.Width, size.Height)) };
        }

        static IEnumerable<Draft.Part> More(object list, ThingDef usual, Map m, IntVec3 shift)
        {
            foreach (object o in Items(list))
            {
                var a = o as Args ?? throw new ArgumentException("put and more are lists of objects");
                int x = Int(a, "x"), z = Int(a, "z"), x2 = Int(a, "x2", x), z2 = Int(a, "z2", z);
                if (Math.Abs(x2 - x) > 60 || Math.Abs(z2 - z) > 60)
                    throw new ArgumentException("a design is at most 60 by 60");
                foreach (IntVec3 c in CellRect.FromLimits(x, z, x2, z2).Cells)
                    yield return Part(a, c - shift, usual, m);
            }
        }

        static Draft Rows(Args a, Map m)
        {
            var rows = Items(a["rows"]).Select(o => o?.ToString() ?? "").ToList();
            var key = a.TryGetValue("key", out object k) && k is Args ka ? ka : throw new ArgumentException("missing key: what each letter in rows means");
            if (rows.Count == 0 || rows.Count > 60 || rows.Max(r => r.Length) > 60)
                throw new ArgumentException("rows is 1 to 60 lines of at most 60 letters");
            ThingDef usual = Has(a, "stuff") ? Kit.Def<ThingDef>(Text(a, "stuff"), "material") : null;
            BuildableDef floor = Has(a, "floor") ? Named(Text(a, "floor")) : null;
            if (floor != null && !(floor is TerrainDef))
                throw new ArgumentException("floor must be a floor");
            var d = new Draft { Map = m };
            for (int i = 0; i < rows.Count; i++)
                for (int x = 0; x < rows[i].Length; x++)
                {
                    char c = rows[i][x];
                    if (c == ' ')
                        continue;
                    var at = new IntVec3(x, 0, rows.Count - 1 - i);
                    Draft.Part p = null;
                    if (c != '.')
                    {
                        object what = key.TryGetValue(c.ToString(), out object w) ? w : throw new ArgumentException("key does not say what " + c + " is");
                        p = Part(what as Args ?? new Row { ["def"] = what?.ToString() }, at, usual, m);
                        d.Parts.Add(p);
                    }

                    if (floor != null && (p == null || !Draft.Wall(p.Def) && !(p.Def is TerrainDef)))
                        d.Parts.Add(new Draft.Part { Def = floor, At = at, Rot = Rot4.North });
                }

            return d;
        }

        static Draft Taken(Args a, Map m)
        {
            CellRect r = CellRect.FromLimits(Int(a, "x"), Int(a, "z"), Int(a, "x2"), Int(a, "z2"));
            if (r.Width > 60 || r.Height > 60)
                throw new ArgumentException("a design is at most 60 by 60");
            var d = new Draft { Map = m, Origin = new IntVec3(r.minX, 0, r.minZ) };
            var seen = new HashSet<int>();
            foreach (IntVec3 c in r.Cells)
            {
                if (!c.InBounds(m) || c.Fogged(m))
                    throw new ArgumentException("part of that area is off the map or not explored");
                TerrainDef ground = m.terrainGrid.TerrainAt(c);
                foreach (Thing t in c.GetThingList(m))
                {
                    if (t.Faction != Faction.OfPlayer || t.Position != c || !seen.Add(t.thingIDNumber) || t is Blueprint_Install)
                        continue;
                    BuildableDef b = t.def.entityDefToBuild ?? (t is Building ? t.def : null);
                    if (b is TerrainDef f)
                        ground = f;
                    else if (b != null && b.BuildableByPlayer)
                        d.Parts.Add(new Draft.Part { Def = b, Stuff = t is Blueprint_Build q ? q.stuffToUse : t.Stuff, At = c - d.Origin, Rot = t.Rotation });
                }

                if (ground != null && ground.BuildableByPlayer)
                    d.Parts.Add(new Draft.Part { Def = ground, At = c - d.Origin, Rot = Rot4.North });
            }

            return d;
        }

        public static object Pack(Draft d) => new Row { ["name"] = d.Name, ["map"] = d.Map?.uniqueID ?? 0, ["x"] = d.Origin.x, ["z"] = d.Origin.z, ["from"] = d.From.Select(r => (object)new List<object> { r.minX, r.minZ, r.Width, r.Height }).ToList(), ["parts"] = d.Parts.Select(p => (object)new List<object> { p.Def.defName, p.Stuff?.defName ?? "", p.At.x, p.At.z, p.Rot.AsInt, p.Def is TerrainDef ? 1 : 0 }).ToList() };

        public static Draft Unpack(Dictionary<string, object> r, List<string> lost)
        {
            var d = new Draft { Name = (string)r["name"], Map = Find.Maps?.FirstOrDefault(m => m.uniqueID == Store.Int(r, "map", -1)), Origin = new IntVec3((int)Kit.Num(r["x"]), 0, (int)Kit.Num(r["z"])) };
            if (r.TryGetValue("from", out object from) && from is List<object> rects)
                d.From = rects.Cast<List<object>>().Select(q => new CellRect((int)Kit.Num(q[0]), (int)Kit.Num(q[1]), (int)Kit.Num(q[2]), (int)Kit.Num(q[3]))).ToList();
            foreach (var l in ((List<object>)r["parts"]).Cast<List<object>>())
            {
                string name = (string)l[0], stuff = l[1] as string;
                BuildableDef b = Kit.Num(l[5]) == 1 ? DefDatabase<TerrainDef>.GetNamedSilentFail(name) : (BuildableDef)DefDatabase<ThingDef>.GetNamedSilentFail(name);
                ThingDef s = string.IsNullOrEmpty(stuff) ? null : DefDatabase<ThingDef>.GetNamedSilentFail(stuff);
                if (b == null || !string.IsNullOrEmpty(stuff) && s == null)
                {
                    lost.Add(name);
                    continue;
                }

                d.Parts.Add(new Draft.Part { Def = b, Stuff = s, At = new IntVec3((int)Kit.Num(l[2]), 0, (int)Kit.Num(l[3])), Rot = new Rot4((int)Kit.Num(l[4])) });
            }

            return d;
        }

        static string FileOf(string name) => GenText.IsValidFilename(name) && name.Length <= 60 ? Path.Combine(Dir, name + ".json") : throw new ArgumentException("that name cannot be used");

        public static void SaveNow(Draft d, string name)
        {
            d.Name = name;
            Store.WriteFile(FileOf(name), Pack(d));
        }

        // ---------- looking at it ----------

        static bool IsRock(Thing t) => t.def.mineable && t.Faction == null && t.def.building != null && t.def.building.isNaturalRock;
        static Thing RockAt(IntVec3 c, Map m) => c.InBounds(m) && !c.Fogged(m) && c.GetEdifice(m) is Building b && IsRock(b) ? b : null;

        static void Look(Draft d, Draft.Part p)
        {
            Map m = d.Map;
            IntVec3 c = d.Cell(p);
            CellRect r = Draft.Covers(p.Def, c, p.Rot);
            p.Bad = null;
            p.There = p.Rock = false;
            foreach (IntVec3 q in r.Cells)
                if (!q.InBounds(m) || q.InNoBuildEdgeArea(m))
                    p.Bad = "too close to the edge of the map";
                else if (q.Fogged(m))
                    p.Bad = "not explored";
            if (p.Bad != null)
                return;
            p.There = p.Def is TerrainDef ? m.terrainGrid.TerrainAt(c) == p.Def || c.GetThingList(m).Any(t => t.Faction == Faction.OfPlayer && t.def.entityDefToBuild == p.Def) : c.GetThingList(m).Any(t => t.Position == c && t.Faction == Faction.OfPlayer && ((t.def == p.Def && t is Building) || t.def.entityDefToBuild == p.Def) && (t.Rotation == p.Rot || r.Area == 1));
            if (p.There)
                return;
            // A wall is already there where the mountain stands; everything else needs the rock dug out.
            if (r.Cells.Any(q => RockAt(q, m) != null))
            {
                p.Rock = true;
                p.There = Draft.Wall(p.Def) && r.Area == 1;
                return;
            }

            Designator_Build b = DesignateCommands.Button(p.Def.defName);
            if (b == null || !b.Visible)
            {
                p.Bad = "you cannot build it yet" + (p.Def.IsResearchFinished ? "" : ", it needs research");
                return;
            }

            AcceptanceReport can = GenConstruct.CanPlaceBlueprintAt(p.Def, c, p.Rot, m, false, null, null, p.Stuff);
            if (!can.Accepted)
                p.Bad = Kit.Report(can) as string ?? "refused";
        }

        // What a veteran would point at: no door, too wide a roof, blocked benches, no power near.
        static Row Judge(Draft d)
        {
            Map m = d.Map;
            foreach (Draft.Part p in d.Parts)
                Look(d, p);
            var solid = new HashSet<IntVec3>();
            var doors = new HashSet<IntVec3>();
            var used = new Dictionary<IntVec3, Draft.Part>();
            var tips = new List<object>();
            foreach (Draft.Part p in d.Parts)
            {
                if (!(p.Def is ThingDef t))
                    continue;
                foreach (IntVec3 c in Draft.Covers(p.Def, d.Cell(p), p.Rot).Cells)
                {
                    if (t.IsEdifice())
                        if (used.TryGetValue(c, out Draft.Part o))
                            tips.Add("In the design " + p.Def.defName + " and " + o.Def.defName + " are both at " + Kit.At(c) + ".");
                        else
                            used[c] = p;
                    if (Draft.Wall(t) || Draft.Door(t))
                        solid.Add(c);
                    if (Draft.Door(t))
                        doors.Add(c);
                }
            }

            var own = new HashSet<IntVec3>(d.Parts.SelectMany(p => Draft.Covers(p.Def, d.Cell(p), p.Rot).Cells));
            // Rock outside of the drawing stays; rock inside is dug out, except where a wall is drawn.
            bool Solid(IntVec3 c) => solid.Contains(c) || !own.Contains(c) && c.InBounds(m) && c.GetEdifice(m) is Building b && (b.def.Fillage == FillCategory.Full || b.def.IsDoor);
            bool DoorAt(IntVec3 c) => doors.Contains(c) || !own.Contains(c) && c.InBounds(m) && c.GetEdifice(m)?.def.IsDoor == true;
            CellRect around = d.Rect.ExpandedBy(1);
            var outside = new HashSet<IntVec3>();
            var open = new Queue<IntVec3>(around.EdgeCells.Where(c => !Solid(c)));
            foreach (IntVec3 c in open)
                outside.Add(c);
            while (open.Count > 0)
            {
                IntVec3 c = open.Dequeue();
                foreach (IntVec3 o in GenAdj.CardinalDirections)
                    if (around.Contains(c + o) && !Solid(c + o) && outside.Add(c + o))
                        open.Enqueue(c + o);
            }

            var rooms = new List<object>();
            var done = new HashSet<IntVec3>(outside);
            var wide = new List<IntVec3>();
            foreach (IntVec3 s in d.Rect.Cells)
            {
                if (Solid(s) || !done.Add(s))
                    continue;
                var cells = new List<IntVec3> { s };
                bool door = false;
                for (int i = 0; i < cells.Count; i++)
                    foreach (IntVec3 o in GenAdj.CardinalDirections)
                    {
                        IntVec3 n = cells[i] + o;
                        door |= DoorAt(n);
                        if (around.Contains(n) && !Solid(n) && done.Add(n))
                            cells.Add(n);
                    }

                rooms.Add(cells.Count + " tiles" + (door ? "" : ", no door"));
                wide.AddRange(cells.Where(c => !GenRadial.RadialCellsAround(c, RoofCollapseUtility.RoofMaxSupportDistance, true).Any(q => Solid(q) && !DoorAt(q))));
            }

            if (rooms.Count == 0 && d.Parts.Any(p => Draft.Wall(p.Def)))
                tips.Add("No closed room: there is a gap in the walls, or a room larger than the drawing.");
            if (rooms.Any(r => ((string)r).EndsWith("no door")))
                tips.Add("A closed room has no door.");
            if (wide.Count > 0)
                tips.Add("The roof would not hold at " + Kit.At(wide[0]) + (wide.Count > 1 ? " and " + (wide.Count - 1) + " more tiles" : "") + ": they are more than 6 tiles from a wall. Add a pillar.");
            // Power reaches six tiles from a wire or any building that passes it on.
            var live = new HashSet<IntVec3>(d.Parts.Where(p => p.Def is ThingDef t && t.EverTransmitsPower).SelectMany(p => Draft.Covers(p.Def, d.Cell(p), p.Rot).Cells));
            float watts = 0f;
            var dark = new List<string>();
            foreach (Draft.Part p in d.Parts)
            {
                var pw = (p.Def as ThingDef)?.GetCompProperties<CompProperties_Power>();
                if (pw == null)
                    continue;
                watts += Mathf.Max(0f, pw.PowerConsumption);
                if (pw.PowerConsumption > 0f && !pw.transmitsPower && !GenRadial.RadialCellsAround(d.Cell(p), 6f, true).Any(c => live.Contains(c) || c.InBounds(m) && m.powerNetGrid.TransmittedPowerNetAt(c) != null))
                    dark.Add(p.Def.label);
            }

            if (dark.Count > 0)
                tips.Add("No power line within 6 tiles of: " + string.Join(", ", dark.Distinct()) + ".");
            foreach (Draft.Part p in d.Parts.Where(p => (p.Def as ThingDef)?.hasInteractionCell == true))
            {
                IntVec3 c = ThingUtility.InteractionCellWhenAt((ThingDef)p.Def, d.Cell(p), p.Rot, m);
                if (Solid(c) || used.TryGetValue(c, out Draft.Part o) && o.Def.passability == Traversability.Impassable)
                    tips.Add("The working spot of " + p.Def.label + " at " + Kit.At(c) + " is blocked.");
            }

            var cost = new Placing(m, true);
            var moves = Moves(d, d.Parts);
            foreach (Draft.Part p in d.Parts)
                if (p.Bad != null)
                    Kit.Refuse(cost.Refused, p.Def.defName + ": " + p.Bad, d.Cell(p));
                else if (!p.There)
                    cost.Add(p.Def, p.Stuff, d.Cell(p), p.Rot, moves.ContainsKey(p));
            Row a = cost.Answer();
            a.Remove("preview");
            a.Remove("at");
            a.Remove("moreAt");
            a["name"] = d.Name;
            a["movedFromOldRoom"] = moves.Count > 0 ? (object)moves.Count : null;
            a["corner"] = Kit.At(d.Origin);
            a["size"] = d.W + "x" + d.H;
            a["closedRooms"] = rooms.Count > 0 ? rooms : null;
            a["watts"] = watts > 0f ? (object)Mathf.RoundToInt(watts) : null;
            int rock = Dig(d).Count;
            a["rockToMine"] = rock > 0 ? (object)rock : null;
            int there = d.Parts.Count(p => p.There);
            a["alreadyThere"] = there > 0 ? (object)there : null;
            a["tips"] = tips.Count > 0 ? tips.Take(12).ToList() : null;
            return a;
        }

        // Rock in the way: everything inside the drawing but its walls.
        static List<IntVec3> Dig(Draft d) => d.Parts.Where(p => p.Rock && !p.There).SelectMany(p => Draft.Covers(p.Def, d.Cell(p), p.Rot).Cells).Where(c => RockAt(c, d.Map) != null).Distinct().ToList();

        static Row Tell(Draft d)
        {
            told = Judge(d);
            return told;
        }

        static object Picture(Draft d)
        {
            var g = new char[d.H, d.W];
            for (int z = 0; z < d.H; z++)
                for (int x = 0; x < d.W; x++)
                    g[z, x] = ' ';
            var key = new Row();
            var letters = new Dictionary<string, char>();
            const string free = "abcdefghijklmnopqrstuvwxyzABCEFGHIJKLMNOPQRSTUVWXYZ0123456789";
            foreach (Draft.Part p in d.Parts.OrderBy(p => p.Def is TerrainDef ? 0 : ((ThingDef)p.Def).IsEdifice() ? 2 : 1))
            {
                char c = '.';
                if (!(p.Def is TerrainDef))
                {
                    string id = p.Def.defName + (p.Stuff == null ? "" : " of " + p.Stuff.defName) + (p.Rot.AsInt == 0 ? "" : " rot " + p.Rot.AsInt);
                    if (!letters.TryGetValue(id, out c))
                        letters[id] = c = Draft.Wall(p.Def) && !letters.ContainsValue('#') ? '#' : Draft.Door(p.Def) && !letters.ContainsValue('D') ? 'D' : free.FirstOrDefault(f => !letters.ContainsValue(f));
                    if (c == 0)
                        c = '?';
                    key[c.ToString()] = id;
                }

                foreach (IntVec3 q in Draft.Covers(p.Def, p.At, p.Rot).Cells)
                    g[q.z, q.x] = c;
            }

            return new Row
            {
                ["rows"] = Enumerable.Range(0, d.H).Select(i => (object)new string(Enumerable.Range(0, d.W).Select(x => g[d.H - 1 - i, x]).ToArray())).ToList(),
                ["key"] = key,
                ["floors"] = d.Parts.Where(p => p.Def is TerrainDef).GroupBy(p => p.Def.defName).ToDictionary(x => x.Key, x => (object)x.Count()) is Dictionary<string, object> f2 && f2.Count > 0 ? f2 : null
            };
        }

        // ---------- commands ----------

        static void Show(Draft d)
        {
            d.Fit();
            if (d.Parts.Count > 4000)
                throw new ArgumentException("that is too much for one design");
            if (Now != null)
                before = Now;
            Now = d;
            DesignPanel.Open();
        }

        public static Draft Copy(Draft d) => new Draft { Name = d.Name, Stage = d.Stage, From = d.From.ToList(), Origin = d.Origin, W = d.W, H = d.H, Map = d.Map, Parts = d.Parts.Select(p => p.Copy()).ToList() };
        public static Draft Drawn => Open;
        public static Row OpenNow(Draft d)
        {
            Show(d);
            return Tell(d);
        }

        // Finished, not only ordered. A few parts may be missing, such as what the game refused.
        public static bool Stands(Draft d) => d.Parts.Count(p => d.Cell(p).InBounds(d.Map) && (p.Def is TerrainDef ? d.Map.terrainGrid.TerrainAt(d.Cell(p)) == p.Def : d.Cell(p).GetThingList(d.Map).Any(t => t.def == p.Def && t.Faction == Faction.OfPlayer) || Draft.Wall(p.Def) && d.Cell(p).GetEdifice(d.Map)?.def.Fillage == FillCategory.Full)) >= d.Parts.Count * 0.9f;

        // Furniture of the old rooms that fits a place in the new one.
        static Dictionary<Draft.Part, Building> Moves(Draft d, IEnumerable<Draft.Part> parts)
        {
            var r = new Dictionary<Draft.Part, Building>();
            if (d.From.Count == 0)
                return r;
            var have = d.From.SelectMany(q => q.Cells).Where(c => c.InBounds(d.Map)).SelectMany(c => c.GetThingList(d.Map)).OfType<Building>().Where(b => b.def.Minifiable && b.Faction == Faction.OfPlayer && InstallBlueprintUtility.ExistingBlueprintFor(b) == null && !d.Parts.Any(p => p.There && p.Def == b.def && d.Cell(p) == b.Position)).Distinct().ToList();
            foreach (Draft.Part p in parts.Where(p => !p.There && p.Bad == null && p.Def is ThingDef t && t.Minifiable))
            {
                Building b = have.Where(x => x.def == p.Def).OrderByDescending(x => x.Stuff == p.Stuff).FirstOrDefault();
                if (b == null)
                    continue;
                have.Remove(b);
                r[p] = b;
            }

            return r;
        }

        static Draft Open => Now ?? throw new InvalidOperationException("no design is open; make one with design");

        static void Swap(Draft d, object swap)
        {
            if (!(swap is Args s))
                throw new ArgumentException("swap is like {\"BlocksGranite\":\"BlocksMarble\"}");
            foreach (var x in s)
            {
                string to = x.Value?.ToString() ?? "";
                foreach (Draft.Part p in d.Parts)
                    if (p.Stuff?.defName == x.Key)
                        p.Stuff = Material(p.Def, to, null, d.Map);
                    else if (p.Def.defName == x.Key)
                    {
                        BuildableDef n = Named(to);
                        if (n.Size != p.Def.Size || n is TerrainDef != p.Def is TerrainDef)
                            throw new ArgumentException(to + " has another size than " + x.Key);
                        p.Def = n;
                        p.Stuff = Material(n, p.Stuff != null && GenStuff.AllowedStuffsFor(n).Contains(p.Stuff) ? p.Stuff.defName : null, null, d.Map);
                    }
            }
        }

        public static void EveryFrame()
        {
            if (!Watchers.Playing)
            {
                Now = before = null;
                return;
            }

            if (Now != null && !Find.Maps.Contains(Now.Map))
                Now = null;
            if (before != null && !Find.Maps.Contains(before.Map))
                before = null;
            if (Now == null)
                return;
            DesignPanel.Open();
            if (!(Find.DesignatorManager.SelectedDesignator is DesignMove))
                Ghost(Now, Now.Origin);
        }

        public static void Check()
        {
            store.Ready();
            if (Now != null)
                Tell(Now);
            if (working.Count > 0 && !DebugSettings.godMode)
                Follow();
        }

        // Rock that was dug out makes room for the next part.
        static void Follow()
        {
            bool changed = false;
            foreach (Draft d in working.ToList())
            {
                if (!Find.Maps.Contains(d.Map))
                {
                    working.Remove(d);
                    changed = true;
                    continue;
                }

                var free = d.Parts.Where(p => !Draft.Covers(p.Def, d.Cell(p), p.Rot).Cells.Any(c => RockAt(c, d.Map) != null)).ToList();
                if (free.Count == 0)
                {
                    // Every mark was taken away by hand, so the player does not want it any more.
                    if (!d.Parts.SelectMany(p => Draft.Covers(p.Def, d.Cell(p), p.Rot).Cells).Any(c => d.Map.designationManager.DesignationAt(c, DesignationDefOf.Mine) != null))
                    {
                        working.Remove(d);
                        changed = true;
                    }

                    continue;
                }

                d.Parts.RemoveAll(free.Contains);
                d.Parts.AddRange(Order(d, free, new Placing(d.Map, false)));
                if (d.Parts.Count == 0)
                    working.Remove(d);
                changed = true;
            }

            if (changed)
                store.Save();
        }

        static readonly Color good = new Color(0.5f, 1f, 0.6f, 0.45f), bad = new Color(1f, 0.3f, 0.3f, 0.45f), rocky = new Color(1f, 0.8f, 0.4f, 0.45f), there = new Color(0.7f, 0.7f, 0.7f, 0.3f);

        public static void Ghost(Draft d, IntVec3 origin)
        {
            if (d.Map != Find.CurrentMap || Find.World.renderer.wantedMode != RimWorld.Planet.WorldRenderMode.None)
                return;
            try
            {
                CellRect view = Find.CameraDriver.CurrentViewRect.ExpandedBy(3);
                var floors = new List<IntVec3>();
                foreach (Draft.Part p in d.Parts)
                {
                    IntVec3 c = p.At + origin;
                    if (p.Def is TerrainDef)
                        floors.Add(c);
                    else if (view.Contains(c))
                        GhostDrawer.DrawGhostThing(c, p.Rot, (ThingDef)p.Def, null, p.Bad != null ? bad : p.There ? there : p.Rock ? rocky : good, AltitudeLayer.Blueprint, null, false, p.Stuff);
                }

                if (floors.Count > 0)
                    GenDraw.DrawFieldEdges(floors, new Color(0.6f, 0.85f, 1f));
            }
            catch (Exception e)
            {
                Note.Once("[Colony Link] drawing a design: " + e, 9911871);
            }
        }

        public static string Summary()
        {
            if (told == null)
                return "";
            string List(string k) => told.TryGetValue(k, out object o) && o is Dictionary<string, object> r ? string.Join(", ", r.Select(x => x.Value + " " + (DefDatabase<ThingDef>.GetNamedSilentFail(x.Key)?.label ?? x.Key))) : null;
            string cost = List("cost");
            var s = new List<string> { cost == null ? "Costs nothing." : "Needs " + cost + "." };
            if (told["notEnough"] is Dictionary<string, object> few)
                s.Add("Not enough: " + string.Join(", ", few.Keys.Select(k => DefDatabase<ThingDef>.GetNamedSilentFail(k)?.label ?? k)) + ".");
            if (told["rockToMine"] is int n)
                s.Add(n + " tiles of rock to mine first.");
            if (told["refused"] is Dictionary<string, object> no)
                s.Add("Red cannot be placed there.");
            if (told["tips"] is List<object> tips)
                s.AddRange(tips.Take(3).Select(t => t.ToString()));
            return string.Join("\n", s);
        }
    }
}
