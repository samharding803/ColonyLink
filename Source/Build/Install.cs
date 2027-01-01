using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    // Installing things and laying floors, through the game's own Architect tools so all of its rules still apply.
    public static class PlacingCommands
    {
        static readonly FieldInfo Rotation = typeof(Designator_Place).GetField("placingRot", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        [Command("install", "install a packed item, or move a building that can be moved, by placing its install blueprint {id, x,z, rot=0..3, preview?: true only checks it}", "Act")]
        public static object Install(IDictionary<string, object> args)
        {
            Map map = CurrentMap();
            NoGodMode();
            string id = Text(args, "id") ?? throw new ArgumentException("missing id");
            Thing thing = ThingKey.In(map.listerThings.AllThings, id);
            if (thing == null || thing.Position.Fogged(map))
                throw new ArgumentException("no thing " + id);
            if (!(thing is MinifiedThing) && !(thing is Building b && b.def.Minifiable && b.Faction == Faction.OfPlayer))
                throw new ArgumentException(id + " cannot be installed or moved");
            if (thing.Faction != null && thing.Faction != Faction.OfPlayer)
                throw new ArgumentException(id + " is not yours");
            if (Rotation == null)
                throw new InvalidOperationException("cannot read the install tool");
            IntVec3 cell = Cell(map, Int(args, "x"), Int(args, "z"));
            int rot = Int(args, "rot", 0);
            if (rot < 0 || rot > 3)
                throw new ArgumentException("rot must be 0..3");
            List<object> selected = Find.Selector.SelectedObjects.ToList();
            try
            {
                Find.Selector.ClearSelection();
                Find.Selector.Select(thing, false, false);
                var tool = new Designator_Install();
                if (!tool.Visible || tool.PlacingDef == null)
                    throw new ArgumentException(id + " cannot be installed now");
                Rotation.SetValue(tool, new Rot4(rot));
                AcceptanceReport ok = tool.CanDesignateCell(cell);
                if (!ok.Accepted)
                    throw new ArgumentException("cannot place: " + (string.IsNullOrEmpty(ok.Reason) ? "the game refused that spot" : ok.Reason));
                bool preview = Bool(args, "preview") == true;
                var done = new Placing(map, preview);
                done.Add(tool.PlacingDef, null, cell, new Rot4(rot), true);
                var row = done.Answer();
                row["thing"] = thing.LabelCap;
                if (!preview)
                    tool.DesignateSingleCell(cell);
                return row;
            }
            finally
            {
                Find.Selector.ClearSelection();
                foreach (object o in selected)
                    if (!(o is Thing t) || t.Spawned)
                        Find.Selector.Select(o, false, false);
            }
        }

        [Command("floor", "order floor over a rectangle {floor: e.g. TileGranite|CarpetRed|SterileTile, x,z, x2?,z2?, preview?: true only counts}; cells where the game refuses it are skipped", "Act")]
        public static object Floor(IDictionary<string, object> args)
        {
            Map map = CurrentMap();
            NoGodMode();
            string name = Text(args, "floor") ?? throw new ArgumentException("missing floor");
            TerrainDef def = DefDatabase<TerrainDef>.AllDefsListForReading.FirstOrDefault(d => Same(d.defName, name)) ?? DefDatabase<TerrainDef>.AllDefsListForReading.FirstOrDefault(d => d.BuildableByPlayer && Same(d.label, name)) ?? throw new ArgumentException("no floor " + name);
            if (!def.BuildableByPlayer)
                throw new ArgumentException(def.label + " cannot be built");
            int x = Int(args, "x"), z = Int(args, "z");
            CellRect rect = CellRect.FromLimits(x, z, Int(args, "x2", x), Int(args, "z2", z));
            if (rect.Area > 2500)
                throw new ArgumentException("at most 2500 cells at once");
            var tool = new Designator_Build(def);
            if (!tool.Visible)
                throw new ArgumentException(def.label + " is not available yet; it may need research");
            bool preview = Bool(args, "preview") == true;
            var done = new Placing(map, preview);
            foreach (IntVec3 c in rect.Cells.ToList())
            {
                string why = !c.InBounds(map) ? "off the map" : c.Fogged(map) ? "not explored" : null;
                if (why == null)
                {
                    AcceptanceReport ok = tool.CanDesignateCell(c);
                    if (ok.Accepted)
                    {
                        done.Add(def, null, c, Rot4.North);
                        if (!preview)
                            tool.DesignateSingleCell(c);
                        continue;
                    }

                    why = string.IsNullOrEmpty(ok.Reason) ? "refused" : ok.Reason;
                }

                Kit.Refuse(done.Refused, why, c);
            }

            return done.Answer();
        }

        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        static IntVec3 Cell(Map map, int x, int z)
        {
            var c = new IntVec3(x, 0, z);
            if (!c.InBounds(map))
                throw new ArgumentException("cell is off the map");
            if (c.Fogged(map))
                throw new ArgumentException("cell is not explored");
            return c;
        }

        // God mode would build at once, which a normal player cannot do.
        static void NoGodMode()
        {
            if (DebugSettings.godMode)
                throw new InvalidOperationException("turn god mode off first");
        }
    }
}
