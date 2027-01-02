using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    // Many blueprints in one order. Every one goes through the game's own Architect tool, so cost, research and placing rules all still apply.
    public static class BuildingCommands
    {
        static readonly FieldInfo Rotation = typeof(Designator_Place).GetField("placingRot", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        struct Piece
        {
            public BuildableDef Def;
            public ThingDef Stuff;
            public IntVec3 Cell;
            public Rot4 Rot;
        }

        [Command("copy-area", "order a copy of a finished or planned room {x,z,x2,z2: area to copy, tx,tz: where its lower-left corner goes, floors?: default true, only?:[defNames], skip?:[defNames], preview?: true only counts}; copies buildings, furniture, wires and floors, and skips cells the game refuses", "Act")]
        public static object CopyArea(IDictionary<string, object> args)
        {
            Map map = Ready();
            CellRect from = Rect(args);
            IntVec3 shift = new IntVec3(Int(args, "tx") - from.minX, 0, Int(args, "tz") - from.minZ);
            if (shift == IntVec3.Zero)
                throw new ArgumentException("the copy would land on the original");
            List<string> only = Names(args, "only"), skip = Names(args, "skip");
            bool Wanted(Def d) => (only == null || only.Contains(d.defName)) && (skip == null || !skip.Contains(d.defName));
            bool floors = Bool(args, "floors") ?? true;
            var pieces = new List<Piece>();
            var seen = new HashSet<int>();
            foreach (IntVec3 c in from.Cells)
            {
                if (!c.InBounds(map) || c.Fogged(map))
                    throw new ArgumentException("part of the area to copy is off the map or not explored");
                TerrainDef ground = map.terrainGrid.TerrainAt(c);
                foreach (Thing t in c.GetThingList(map))
                {
                    if (t.Faction != Faction.OfPlayer || t.Position != c || !seen.Add(t.thingIDNumber))
                        continue;
                    BuildableDef d = t.def.entityDefToBuild ?? (t is Building ? t.def : null);
                    if (d is TerrainDef planned)
                    {
                        ground = planned;
                        continue;
                    }

                    if (d == null || t is Blueprint_Install || !d.BuildableByPlayer || !Wanted(d))
                        continue;
                    pieces.Add(new Piece { Def = d, Stuff = t is Blueprint_Build b ? b.stuffToUse : t.Stuff, Cell = c + shift, Rot = t.Rotation });
                }

                if (floors && ground != null && ground.BuildableByPlayer && Wanted(ground))
                    pieces.Add(new Piece { Def = ground, Cell = c + shift, Rot = Rot4.North });
            }

            if (pieces.Count == 0)
                throw new ArgumentException("nothing there that can be copied");
            return Place(map, pieces, Bool(args, "preview") == true);
        }

        [Command("build-area", "order one kind of building along a line or over a rectangle {def, stuff?, x,z, x2?,z2?, outline?: only the edge, every?: 2 = every second tile, rot=0..3, preview?: true only counts}; cells the game refuses are skipped", "Act")]
        public static object BuildArea(IDictionary<string, object> args)
        {
            Map map = Ready();
            string name = Text(args, "def") ?? throw new ArgumentException("missing def");
            ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(name);
            if (def == null || !def.BuildableByPlayer)
                throw new ArgumentException("no building " + name);
            string stuffName = Text(args, "stuff");
            ThingDef stuff = stuffName == null ? null : DefDatabase<ThingDef>.GetNamedSilentFail(stuffName) ?? throw new ArgumentException("no material " + stuffName);
            if (def.MadeFromStuff && (stuff?.stuffProps == null || !stuff.stuffProps.CanMake(def)))
                throw new ArgumentException(def.label + " needs a stuff it can be made of");
            if (!def.MadeFromStuff && stuff != null)
                throw new ArgumentException(def.label + " has no choice of material");
            int rot = Int(args, "rot", 0), every = Int(args, "every", 1);
            if (rot < 0 || rot > 3)
                throw new ArgumentException("rot must be 0..3");
            if (every < 1 || every > 50)
                throw new ArgumentException("every must be 1-50");
            CellRect r = Rect(args);
            bool outline = Bool(args, "outline") == true;
            List<Piece> pieces = r.Cells.Where(c => (!outline || c.x == r.minX || c.x == r.maxX || c.z == r.minZ || c.z == r.maxZ) && (c.x - r.minX + c.z - r.minZ) % every == 0).Select(c => new Piece { Def = def, Stuff = stuff, Cell = c, Rot = new Rot4(rot) }).ToList();
            return Place(map, pieces, Bool(args, "preview") == true);
        }

        static object Place(Map map, List<Piece> pieces, bool preview)
        {
            var tools = new Dictionary<string, Designator_Build>();
            WindSpacing.Check(map, pieces.Select(p => (p.Def,p.Cell,p.Rot)));
            var done = new Placing(map, preview);
            // Floors, then walls and doors, then the rest, and things that hang on a wall last.
            foreach (Piece p in pieces.OrderBy(p => p.Def is TerrainDef ? 0 : !(p.Def is ThingDef t) ? 1 : t.building != null && t.building.isAttachment ? 3 : t.passability == Traversability.Impassable || t.IsDoor ? 1 : 2))
            {
                string key = p.Def.defName + "/" + p.Stuff?.defName;
                if (!tools.TryGetValue(key, out Designator_Build tool))
                {
                    tool = new Designator_Build(p.Def);
                    if (p.Stuff != null)
                        tool.SetStuffDef(p.Stuff);
                    tools[key] = tool;
                }

                Rotation.SetValue(tool, p.Rot);
                string why = !tool.Visible ? "needs research" : !p.Cell.InBounds(map) ? "off the map" : p.Cell.Fogged(map) ? "not explored" : null;
                if (why == null)
                {
                    AcceptanceReport ok = tool.CanDesignateCell(p.Cell);
                    if (!ok.Accepted)
                        why = string.IsNullOrEmpty(ok.Reason) ? "refused" : ok.Reason;
                }

                if (why != null)
                {
                    Kit.Refuse(done.Refused, p.Def.defName + ": " + why, p.Cell);
                    continue;
                }

                if (!preview)
                    tool.DesignateSingleCell(p.Cell);
                done.Add(p.Def, p.Stuff, p.Cell, p.Rot);
            }

            return done.Answer();
        }

        static List<string> Names(IDictionary<string, object> args, string k) => Has(args, k) ? Items(args[k]).Select(o => o?.ToString()).ToList() : null;
        static CellRect Rect(IDictionary<string, object> args)
        {
            int x = Int(args, "x"), z = Int(args, "z");
            CellRect r = CellRect.FromLimits(x, z, Int(args, "x2", x), Int(args, "z2", z));
            if (r.Area > 1600)
                throw new ArgumentException("at most 1600 cells at once");
            return r;
        }

        static Map Ready()
        {
            Map map = CurrentMap();
            // God mode would build at once, which a normal player cannot do.
            if (DebugSettings.godMode)
                throw new InvalidOperationException("turn god mode off first");
            if (Rotation == null)
                throw new InvalidOperationException("cannot read the build tool");
            return map;
        }
    }
}
