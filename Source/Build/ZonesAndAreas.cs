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

    public static class ZoneCommands
    {
        [Command("zones", "growing zones, stockpiles and other zones, plus allowed areas", "Read")]
        public static object Zones(Args a)
        {
            Map m = CurrentMap();
            return new Row
            {
                ["zones"] = m.zoneManager.AllZones.Where(z => !z.Hidden && z.Cells.Count > 0).Select(z =>
                {
                    var r = new Row
                    {
                        ["name"] = z.label,
                        ["id"] = "zone#" + z.ID,
                        ["at"] = Kit.At(z.Cells[0]),
                        ["kind"] = z.GetType().Name.Replace("Zone_", ""),
                        ["cells"] = z.CellCount,
                        ["box"] = z.Cells.Min(c => c.x) + "," + z.Cells.Min(c => c.z) + " to " + z.Cells.Max(c => c.x) + "," + z.Cells.Max(c => c.z)
                    };
                    if (z is Zone_Growing g)
                    {
                        r["plant"] = g.GetPlantDefToGrow()?.defName;
                        r["sow"] = g.allowSow;
                        r["cut"] = g.allowCut;
                        var p = g.AllContainedThings.OfType<Plant>().Where(x => x.def == g.GetPlantDefToGrow()).ToList();
                        r["planted"] = p.Count;
                        if (p.Count > 0)
                            r["grown%"] = Kit.Pct(p.Average(x => x.Growth));
                        r["fertility%"] = Kit.Pct(g.Cells.Average(c => m.fertilityGrid.FertilityAt(c)));
                    }

                    if (z is Zone_Stockpile s)
                    {
                        r["priority"] = s.settings.Priority.ToString();
                        r["used"] = s.Cells.Count(c => c.GetFirstItem(m) != null);
                    }

                    return (object)r;
                }).ToList(),
                ["areas"] = m.areaManager.AllAreas.Where(x => x.TrueCount > 0 || x.AssignableAsAllowed()).Select(x => (object)(x.Label + " " + x.TrueCount + " cells" + (x.AssignableAsAllowed() ? ", can be assigned" : ""))).ToList()
            };
        }

        [Command("zone-create", "make a zone {type: grow|stockpile|dump|fish, x,z,x2,z2 or cells/rects, name?, plant?, sow?, cut?: grow only}; cells the game refuses are skipped", "Act")]
        public static object Create(Args a)
        {
            Map m = CurrentMap();
            var cells = Kit.Cells(a, m);
            ThingDef plant = Has(a, "plant") ? Kit.Plant(Text(a, "plant")) : null;
            string t = Text(a, "type");
            bool? sow = Bool(a, "sow"), cut = Bool(a, "cut");
            if (t != "grow" && (sow.HasValue || cut.HasValue))
                throw new ArgumentException("sow and cut require a growing zone");
            Designator_ZoneAdd d = t switch
            {
                "grow" => new Designator_ZoneAdd_Growing(),
                "stockpile" => new Designator_ZoneAddStockpile_Resources(),
                "dump" => new Designator_ZoneAddStockpile_Dumping(),
                "fish" => new Designator_ZoneAdd_Fishing(),
                _ => throw new ArgumentException("type is grow, stockpile, dump or fish")};
            Find.Selector.ClearSelection();
            // Cells that already have a zone are left alone; the game's tool would make that zone bigger instead of a new one.
            var fit = cells.Where(c => c.GetZone(m) == null && d.CanDesignateCell(c).Accepted).ToList();
            if (fit.Count == 0)
                throw new ArgumentException(cells.All(c => c.GetZone(m) != null) ? "there is a zone already; use zone-edit or zone-set" : "the game allows no zone there");
            if (plant != null && (t != "grow" || !plant.IsPlant || !Command_SetPlantToGrow.IsPlantAvailable(plant, m) || !plant.plant.sowTags.Contains("Ground")))
                throw new ArgumentException("you cannot sow " + plant.defName + " in a growing zone");
            d.DesignateMultiCell(fit);
            Zone z = fit[0].GetZone(m) ?? throw new InvalidOperationException("the game made no zone");
            Find.Selector.ClearSelection();
            if (Has(a, "name"))
                z.label = Text(a, "name");
            var growing = z as Zone_Growing;
            if (plant != null) growing.SetPlantDefToGrow(plant);
            if (sow.HasValue) growing.allowSow = sow.Value;
            if (cut.HasValue) growing.allowCut = cut.Value;
            return new Row
            {
                ["id"] = "zone#" + z.ID,
                ["at"] = Kit.At(z.Cells[0]),
                ["name"] = z.label,
                ["cells"] = z.CellCount,
                ["plant"] = growing?.GetPlantDefToGrow()?.defName,
                ["sow"] = growing?.allowSow, ["cut"] = growing?.allowCut,
                ["skipped"] = cells.Count - z.CellCount
            };
        }

        [Command("zone-edit", "add cells to a zone or take them away {id: zone#number from zones, or zone@x,z, add?: {x,z,x2,z2} or remove?: {x,z,x2,z2}}; use zone-set for plant, name and delete", "Act")]
        public static object Edit(Args a)
        {
            Map m = CurrentMap();
            var p = (Text(a, "id") ?? "").Replace("zone@", "").Split(',');
            if (p.Length != 2)
                throw new ArgumentException("id is zone@x,z");
            Zone z = m.zoneManager.ZoneAt(new IntVec3(int.Parse(p[0]), 0, int.Parse(p[1]))) ?? throw new ArgumentException("no zone there");
            int n = 0;
            if (Has(a, "add"))
            {
                Designator_ZoneAdd d = z is Zone_Growing ? new Designator_ZoneAdd_Growing_Expand() : z is Zone_Stockpile ? new Designator_ZoneAddStockpile_Expand() : z is Zone_Fishing ? new Designator_ZoneAdd_Fishing_Expand() : throw new ArgumentException("this zone cannot grow");
                Find.Selector.ClearSelection();
                Find.Selector.Select(z, false);
                var fit = Kit.Cells((Args)a["add"], m).Where(c => c.GetZone(m) == null && d.CanDesignateCell(c).Accepted).ToList();
                foreach (IntVec3 c in fit)
                {
                    z.AddCell(c);
                    n++;
                }
            }

            if (Has(a, "remove"))
                foreach (IntVec3 c in Kit.Cells((Args)a["remove"], m))
                    if (c.GetZone(m) == z)
                    {
                        z.RemoveCell(c);
                        n++;
                    }

            if (n == 0)
                throw new ArgumentException("no cell could change");
            if (z.CellCount > 0)
                z.CheckContiguous();
            return new Row
            {
                ["changed"] = n,
                ["cells"] = z.CellCount
            };
        }

        [Command("area-edit", "change an area {area: Home|Roof|NoRoof|Snow|Pollution or an allowed area's name, add?: {x,z,x2,z2}, remove?: {..}, invert?, clear?, create?: true makes a new allowed area, rename?, delete?}", "Act")]
        public static object AreaEdit(Args a)
        {
            Map m = CurrentMap();
            AreaManager am = m.areaManager;
            string n = Text(a, "area") ?? throw new ArgumentException("missing area");
            Area area = n switch
            {
                "Home" => am.Home,
                "Roof" => am.BuildRoof,
                "NoRoof" => am.NoRoof,
                "Snow" => am.SnowOrSandClear,
                "Pollution" => am.PollutionClear,
                _ => am.AllAreas.FirstOrDefault(x => string.Equals(x.Label, n, StringComparison.OrdinalIgnoreCase))};
            if (Bool(a, "create") == true)
            {
                if (area != null)
                    throw new ArgumentException("area " + n + " exists");
                if (!am.TryMakeNewAllowed(out Area_Allowed made))
                    throw new InvalidOperationException("the game allows no more areas");
                made.RenamableLabel = n;
                area = made;
            }

            if (area == null)
                throw new ArgumentException("no area " + n);
            if (Bool(a, "delete") == true)
            {
                if (!area.Mutable)
                    throw new ArgumentException("this area cannot be deleted");
                area.Delete();
                return new Row
                {
                    ["deleted"] = n
                };
            }

            if (Bool(a, "clear") == true)
                area.Clear();
            if (Bool(a, "invert") == true)
                area.Invert();
            if (Has(a, "rename"))
            {
                if (!area.Mutable)
                    throw new ArgumentException("this area keeps its name");
                area.RenamableLabel = Text(a, "rename");
            }

            int c1 = 0;
            Designator roofTool = area == am.BuildRoof ? new Designator_AreaBuildRoof() : area == am.NoRoof ? new Designator_AreaNoRoof() : null;
            if (Has(a, "add"))
                foreach (IntVec3 c in Kit.Cells((Args)a["add"], m, 65000))
                {
                    if (area[c])
                        continue;
                    if (area == am.BuildRoof)
                    {
                        if (!roofTool.CanDesignateCell(c).Accepted)
                            continue;
                        am.NoRoof[c] = false;
                    }

                    if (area == am.NoRoof)
                    {
                        if (!roofTool.CanDesignateCell(c).Accepted)
                            continue;
                        am.BuildRoof[c] = false;
                    }

                    area[c] = true;
                    c1++;
                }

            if (Has(a, "remove"))
                foreach (IntVec3 c in Kit.Cells((Args)a["remove"], m, 65000))
                    if (area[c])
                    {
                        area[c] = false;
                        c1++;
                    }

            return new Row
            {
                ["area"] = area.Label,
                ["changed"] = c1,
                ["cells"] = area.TrueCount
            };
        }
    }
}
