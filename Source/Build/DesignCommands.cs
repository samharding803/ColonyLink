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

    // What the assistant can do with drawings.
    public static partial class Designs
    {
        [Command("design", "draw a room or building on the map as a see-through design; nothing is ordered until design-build {x,z: lower left corner, rows: text lines, top line is north, one letter a tile: ' ' nothing, '.' only floor, others as in key, and a big thing has its letter once at the lower left tile it covers with '.' on its other tiles, key: {\"#\":\"Wall\",\"b\":{def,stuff?,rot?}}, stuff?: usual material, floor?: under everything but walls, more?:[{def,stuff?,rot?,x,z,x2?,z2?}] map cells, for wires and lamps on top, name?} or {saved: name, x,z, swap?: {material or def: another}} or {from:{x,z,x2,z2}: takes a room that stands, x,z?: where to}; answers with cost, what is missing, closed rooms and tips", "Act")]
        public static object Design(Args a)
        {
            Map m = CurrentMap();
            Draft d;
            var lost = new List<string>();
            if (Has(a, "rows"))
            {
                d = Rows(a, m);
                d.Origin = Kit.Cell(a, m);
                if (Has(a, "more"))
                    d.Parts.AddRange(More(a["more"], Has(a, "stuff") ? Kit.Def<ThingDef>(Text(a, "stuff"), "material") : null, m, d.Origin));
            }
            else if (Has(a, "saved"))
            {
                string f = FileOf(Text(a, "saved"));
                if (!System.IO.File.Exists(f))
                    throw new ArgumentException("no saved design " + Text(a, "saved") + "; see designs");
                d = Unpack(Store.ReadFile(f), lost);
                d.Map = m;
                d.Origin = Kit.Cell(a, m);
            }
            else if (Has(a, "from"))
            {
                d = Taken(a["from"] as Args ?? throw new ArgumentException("from is {x,z,x2,z2}"), m);
                d.Fit();
                if (Has(a, "x"))
                    d.Origin = Kit.Cell(a, m);
            }
            else
                throw new ArgumentException("give rows, saved or from");
            if (Has(a, "swap"))
                Swap(d, a["swap"]);
            d.Name = Text(a, "name") ?? (d.Name == "Design" ? "Design" : d.Name);
            Show(d);
            Row r = Tell(d);
            if (lost.Count > 0)
                r["leftOut"] = "not in this game, maybe a missing mod: " + string.Join(", ", lost.Distinct());
            return r;
        }

        [Command("design-edit", "change the open design {clear?: [{x,z,x2?,z2?,floors?: true also floors}], put?: [{def,stuff?,rot?,x,z,x2?,z2?}] map cells, a big thing by the lower left tile it covers, move?: [dx,dz], turn?: quarter turns clockwise, swap?: {material or def: another}, name?, back?: true takes back the last change}", "Act")]
        public static object Edit(Args a)
        {
            if (Bool(a, "back") == true)
            {
                Draft was = before ?? throw new InvalidOperationException("there is nothing to take back");
                before = Now;
                Now = was;
                DesignPanel.Open();
                return Tell(was);
            }

            Draft d = Copy(Open);
            if (Has(a, "clear"))
                foreach (object o in Items(a["clear"]))
                {
                    var c = o as Args ?? throw new ArgumentException("clear is a list of {x,z,x2?,z2?}");
                    CellRect r = CellRect.FromLimits(Int(c, "x"), Int(c, "z"), Int(c, "x2", Int(c, "x")), Int(c, "z2", Int(c, "z")));
                    bool floors = Bool(c, "floors") ?? false;
                    d.Parts.RemoveAll(p => (floors || !(p.Def is TerrainDef)) && Draft.Covers(p.Def, d.Cell(p), p.Rot).Overlaps(r));
                }

            if (Has(a, "put"))
                foreach (Draft.Part p in More(a["put"], d.Parts.Where(q => Draft.Wall(q.Def)).Select(q => q.Stuff).FirstOrDefault(), d.Map, d.Origin).ToList())
                {
                    CellRect r = Draft.Covers(p.Def, p.At, p.Rot);
                    // A new floor takes the place of the old one, and a door that of a wall.
                    d.Parts.RemoveAll(q => p.Def is TerrainDef ? q.Def is TerrainDef && q.At == p.At : q.Def is ThingDef t && t.IsEdifice() && ((ThingDef)p.Def).IsEdifice() && Draft.Covers(q.Def, q.At, q.Rot).Overlaps(r));
                    d.Parts.Add(p);
                }

            if (Has(a, "swap"))
                Swap(d, a["swap"]);
            d.Fit();
            for (int i = 0; i < (Int(a, "turn", 0) % 4 + 4) % 4; i++)
                d.Turn();
            if (Has(a, "move"))
            {
                var by = Items(a["move"]);
                if (by.Count != 2)
                    throw new ArgumentException("move is [dx,dz]");
                d.Origin += new IntVec3(ToInt(by[0]), 0, ToInt(by[1]));
            }

            d.Name = Text(a, "name") ?? d.Name;
            Show(d);
            return Tell(d);
        }

        [Command("designs", "the open design as text with its cost and tips, designs that still wait for rock to be mined, and the names of saved designs, which work in every colony {open?: false leaves out the open one}", "Read")]
        public static object List(Args a)
        {
            Row r = Now == null || Bool(a, "open") == false ? new Row() : Judge(Now);
            if (r.Count > 0)
                r["picture"] = Picture(Now);
            return new Row
            {
                ["open"] = r.Count > 0 ? r : null,
                ["waiting"] = working.Count > 0 ? working.Select(d => (object)(d.Name + " at " + Kit.At(d.Origin) + ": " + d.Parts.Count + " parts left")).ToList() : null,
                ["saved"] = Directory.Exists(Dir) ? new DirectoryInfo(Dir).GetFiles("*.json").OrderBy(f => f.Name).Select(f => (object)Path.GetFileNameWithoutExtension(f.Name)).ToList() : new List<object>()
            };
        }

        [Command("design-build", "order everything in the open design, once the player said yes; where rock is in the way it is marked for mining first, and the rest follows by itself as the rock goes", "Act")]
        public static object Build(Args a)
        {
            if (Coop.On)
                throw new InvalidOperationException("building a design does not work in multiplayer; ask for the rooms in the chat instead");
            if (DebugSettings.godMode)
                throw new InvalidOperationException("turn god mode off first");
            Draft d = Open;
            if (d.Map != Find.CurrentMap)
                throw new InvalidOperationException("the design is on another map");
            Judge(d);
            WindSpacing.Check(d.Map, d.Parts.Where(p => !p.There).Select(p => (p.Def,d.Cell(p),p.Rot)));
            var done = new Placing(d.Map, false);
            foreach (IntVec3 c in Dig(d))
                if (d.Map.designationManager.DesignationAt(c, DesignationDefOf.Mine) == null)
                    d.Map.designationManager.AddDesignation(new Designation(c, DesignationDefOf.Mine));
            Draft rest = Copy(d);
            rest.Parts = Order(d, d.Parts, done);
            if (done.Count == 0 && rest.Parts.Count == 0)
                throw new InvalidOperationException(done.Refused.Count > 0 ? "nothing could be ordered: " + string.Join("; ", done.Refused.Keys.Take(4)) : "all of it is there already");
            if (rest.Parts.Count > 0)
            {
                store.Ready();
                working.Add(rest);
                store.Save();
            }

            if (d.Stage != null)
                Stages.Ordered(d);
            Now = null;
            Row r = done.Answer();
            r["afterMining"] = rest.Parts.Count > 0 ? (object)rest.Parts.Count : null;
            return r;
        }

        // Orders what can be ordered now and gives back what has to wait for mining.
        static List<Draft.Part> Order(Draft d, List<Draft.Part> parts, Placing done)
        {
            var wait = new List<Draft.Part>();
            foreach (Draft.Part p in d.Parts)
                Look(d, p);
            var moves = Moves(d, parts);
            foreach (Draft.Part p in parts.OrderBy(p => p.Def is TerrainDef ? 0 : p.Def is ThingDef t && t.building != null && t.building.isAttachment ? 3 : Draft.Wall(p.Def) || Draft.Door(p.Def) ? 1 : 2).ToList())
            {
                Look(d, p);
                if (p.There)
                    continue;
                if (p.Rock)
                {
                    wait.Add(p);
                    continue;
                }

                IntVec3 c = d.Cell(p);
                if (p.Bad != null)
                {
                    Kit.Refuse(done.Refused, p.Def.defName + ": " + p.Bad, c);
                    continue;
                }

                if (moves.TryGetValue(p, out Building old) && old.Spawned)
                {
                    GenConstruct.PlaceBlueprintForReinstall(old, c, d.Map, p.Rot, Faction.OfPlayer);
                    done.Add(p.Def, p.Stuff, c, p.Rot, true);
                    continue;
                }

                var precept = DesignateCommands.Button(p.Def.defName)?.sourcePrecept;
                if (p.Def.GetStatValueAbstract(StatDefOf.WorkToBuild, p.Stuff) == 0f)
                    DesignateCommands.Spot(p.Def, p.Stuff, c, p.Rot, precept);
                else
                    GenConstruct.PlaceBlueprintForBuild(p.Def, c, d.Map, p.Rot, Faction.OfPlayer, p.Stuff, precept as Precept_ThingStyle);
                done.Add(p.Def, p.Stuff, c, p.Rot);
            }

            return wait;
        }

        [Command("design-save", "keep the open design under a name, to use in any colony {name}; with overwrite:true it takes the place of an older one", "Act")]
        public static object SaveAs(Args a)
        {
            string name = Text(a, "name") ?? throw new ArgumentException("missing name");
            Draft d = Open;
            if (System.IO.File.Exists(FileOf(name)) && Bool(a, "overwrite") != true)
                throw new InvalidOperationException("a design with that name exists; add overwrite:true to replace it");
            SaveNow(d, name);
            return new Row { ["saved"] = name };
        }

        [Command("design-drop", "take the open design off the map {waiting?: true stops the designs that wait for mining instead, saved?: name, deletes that saved design}", "Act")]
        public static object Drop(Args a)
        {
            if (Has(a, "saved"))
            {
                string f = FileOf(Text(a, "saved"));
                if (!System.IO.File.Exists(f))
                    throw new ArgumentException("no saved design " + Text(a, "saved"));
                System.IO.File.Delete(f);
                return new Row { ["deleted"] = Text(a, "saved") };
            }

            if (Bool(a, "waiting") == true)
            {
                store.Ready();
                int n = working.Count;
                working.Clear();
                store.Save();
                return new Row { ["stopped"] = n };
            }

            before = Open;
            Now = null;
            return new Row { ["note"] = "design-edit {back:true} brings it back" };
        }

        [Command("design-spot", "free places for a building {w,h: size with its walls, x,z: near here, dig?: true also in rock that must be mined, reach?: tiles, default 40}; nearest first, with the lower left corner", "Read")]
        public static object Spot(Args a)
        {
            Map m = CurrentMap();
            int w = Int(a, "w"), h = Int(a, "h"), reach = Mathf.Clamp(Int(a, "reach", 40), 5, 120);
            if (w < 1 || h < 1 || w > 60 || h > 60)
                throw new ArgumentException("w and h are 1 to 60");
            IntVec3 near = Kit.Cell(a, m);
            bool dig = Bool(a, "dig") ?? false;
            int X = m.Size.x, Z = m.Size.z;
            // Sums from the corner, so each place is judged with a few numbers instead of cell by cell.
            int[,] bad = new int[X + 1, Z + 1], rock = new int[X + 1, Z + 1];
            for (int z = 0; z < Z; z++)
                for (int x = 0; x < X; x++)
                {
                    var c = new IntVec3(x, 0, z);
                    bool r = RockAt(c, m) != null;
                    bool no = c.Fogged(m) || c.InNoBuildEdgeArea(m) || r && !dig || !r && c.GetEdifice(m) != null || c.GetThingList(m).Any(t => t is Blueprint || t is Frame) || m.zoneManager.ZoneAt(c) != null || Stages.Kept(c, m) || !r && !c.GetTerrain(m).affordances.Contains(TerrainAffordanceDefOf.Heavy);
                    bad[x + 1, z + 1] = (no ? 1 : 0) + bad[x, z + 1] + bad[x + 1, z] - bad[x, z];
                    rock[x + 1, z + 1] = (r ? 1 : 0) + rock[x, z + 1] + rock[x + 1, z] - rock[x, z];
                }

            int Sum(int[,] s, int x, int z) => s[x + w, z + h] - s[x, z + h] - s[x + w, z] + s[x, z];
            var fits = new List<(int x, int z, float d, int rock)>();
            for (int z = Mathf.Max(0, near.z - reach - h); z + h <= Mathf.Min(Z, near.z + reach + h); z++)
                for (int x = Mathf.Max(0, near.x - reach - w); x + w <= Mathf.Min(X, near.x + reach + w); x++)
                    if (Sum(bad, x, z) == 0)
                    {
                        float dx = Mathf.Max(0, x - near.x, near.x - (x + w - 1)), dz = Mathf.Max(0, z - near.z, near.z - (z + h - 1));
                        float d = Mathf.Sqrt(dx * dx + dz * dz);
                        if (d <= reach)
                            fits.Add((x, z, d, Sum(rock, x, z)));
                    }

            var pick = new List<(int x, int z, float d, int rock)>();
            foreach (var f in fits.OrderBy(f => f.d + f.rock * 0.02f))
            {
                if (pick.Any(p => Math.Abs(p.x - f.x) < w && Math.Abs(p.z - f.z) < h))
                    continue;
                pick.Add(f);
                if (pick.Count == 6)
                    break;
            }

            return pick.Select(p => (object)new Row { ["x"] = p.x, ["z"] = p.z, ["tilesAway"] = Mathf.RoundToInt(p.d), ["rock"] = p.rock > 0 ? (object)p.rock : null }).ToList();
        }

        // ---------- on the screen ----------
    }
}
