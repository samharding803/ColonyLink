using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    public static partial class WorldCommands
    {
        [Command("world", "settlements, sites, caravans and other places on the world {find?, near?: tile, within?: default 40, all?: true}", "Read", Menu = true)]
        public static object Places(Args a)
        {
            string find = Text(a, "find");
            PlanetTile c = Has(a, "near") ? Tile(a, "near") : Find.CurrentMap?.Tile ?? (W != null ? Find.WorldInterface.SelectedTile : PlanetTile.Invalid);
            int within = Int(a, "within", 40);
            bool all = Bool(a, "all") ?? find != null;
            var rows = Find.WorldObjects.AllWorldObjects.Where(o => o.Tile.Valid && Kit.Match(find, o.Label, o.def.label, o.Faction?.Name)).Select(o => (o, d: c.Valid && o.Tile.Layer == c.Layer ? W.grid.ApproxDistanceInTiles(c, o.Tile) : -1f)).Where(x => all || x.d < 0 || x.d <= within).OrderBy(x => x.d).Select(x => new object[] { x.o.ID, Kit.Clean(x.o.LabelCap), x.o.def.label, Kit.At(x.o.Tile), x.d < 0 ? null : (object)Mathf.RoundToInt(x.d), x.o.Faction?.Name, Relation(x.o.Faction) });
            return Kit.Table(new[] { "id", "name", "kind", "tile", "dist", "faction", "relation" }, rows, 80);
        }

        [Command("world-object", "one place on the world in full {id}: what the info panel says, what traders there have when you are there, timers", "Read")]
        public static object Place(Args a)
        {
            int id = Int(a, "id");
            WorldObject o = Find.WorldObjects.AllWorldObjects.FirstOrDefault(x => x.ID == id) ?? throw new ArgumentException("no world object " + id);
            return new Row
            {
                ["name"] = Kit.Clean(o.LabelCap),
                ["tile"] = Kit.At(o.Tile),
                ["faction"] = o.Faction?.Name,
                ["relation"] = Relation(o.Faction),
                ["about"] = Kit.Clean(o.GetInspectString()),
                ["description"] = Kit.Clean(o.GetDescription()),
                ["place"] = Describe(o.Tile, false),
                ["travel"] = Find.CurrentMap == null || o.Tile == Find.CurrentMap.Tile ? null : o.Tile.Layer != Find.CurrentMap.Tile.Layer ? "not reachable on foot; it is on another layer, such as orbit" : (object)Kit.Try(() => Kit.Clock(CaravanArrivalTimeEstimator.EstimatedTicksToArrive(Find.CurrentMap.Tile, o.Tile, null)) + " on foot")
            };
        }

        [Command("world-info", "the planet: name, seed, coverage, climate settings, factions on it", "Read", Menu = true)]
        public static object Info(Args a)
        {
            WorldInfo i = W.info;
            return new Row
            {
                ["name"] = i.name,
                ["seed"] = i.seedString,
                ["coverage"] = i.planetCoverage,
                ["rain"] = i.overallRainfall.ToString(),
                ["temperature"] = i.overallTemperature.ToString(),
                ["population"] = i.overallPopulation.ToString(),
                ["tiles"] = W.grid.TilesCount,
                ["mapSize"] = i.initialMapSize.x,
                ["factions"] = Find.FactionManager.AllFactionsVisible.Where(f => f != RimWorld.Faction.OfPlayerSilentFail).Select(f => (object)(f.Name + " (" + f.def.label + ", " + f.def.techLevel + ", " + Relation(f) + ", " + Find.WorldObjects.Settlements.Count(s => s.Faction == f) + " bases)")).ToList()
            };
        }
    }
}
