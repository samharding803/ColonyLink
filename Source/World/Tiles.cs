using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // The world map. It works while a new game is set up too, before there is a colony.
    public static partial class WorldCommands
    {
        static World W => (Current.Game != null ? Find.World : null) ?? throw new InvalidOperationException("there is no world yet; make one on the Create World page first");

        internal static PlanetTile Tile(Args a, string k = "tile")
        {
            WorldGrid g = W.grid;
            string s = Text(a, k) ?? throw new ArgumentException("missing " + k);
            if (!PlanetTile.TryParse(s, out PlanetTile t) && int.TryParse(s, out int n))
                t = n;
            if (!t.Valid || !g.InBounds(t))
                throw new ArgumentException("no tile " + s);
            return t;
        }

        static Row Describe(PlanetTile t, bool full)
        {
            Tile d = t.Tile;
            Vector2 ll = W.grid.LongLatOf(t);
            var r = new Row
            {
                ["tile"] = Kit.At(t),
                ["biome"] = d.PrimaryBiome.label,
                ["hills"] = d.hilliness.ToString(),
                ["avgC"] = d.temperature,
                ["rain"] = Mathf.RoundToInt(d.rainfall),
                ["lat"] = ll.y,
                ["long"] = ll.x
            };
            if (d.WaterCovered)
                r["water"] = true;
            var m = d.Mutators;
            if (m != null && m.Count > 0)
                r["features"] = m.Select(x => Kit.Try(() => Kit.Clean(x.Label(t))) ?? x.defName).ToList();
            if (d is SurfaceTile st)
            {
                r["river"] = st.Rivers.NullOrEmpty() ? null : (object)st.Rivers.OrderByDescending(x => x.river.widthOnWorld).First().river.label;
                r["road"] = st.Roads.NullOrEmpty() ? null : (object)st.Roads[0].road.label;
            }

            if (!full)
                return r;
            r["stone"] = Kit.Try(() => W.NaturalRockTypesIn(t).Select(x => (object)x.label).ToList());
            r["growing"] = Kit.Try(() => Zone_Growing.GrowingQuadrumsDescription(t));
            r["coldestC"] = Kit.Try(() => GenTemperature.MinTemperatureAtTile(t));
            r["hottestC"] = Kit.Try(() => GenTemperature.MaxTemperatureAtTile(t));
            r["coast"] = Kit.Try(() =>
            {
                Rot4 c = W.CoastDirectionAt(t);
                return c.IsValid ? c.ToStringHuman() : null;
            });
            r["caves"] = Kit.Try(() => W.HasCaves(t) ? (object)true : null);
            r["elevation"] = d.elevation;
            r["swamp"] = d.swampiness;
            r["pollution"] = d.pollution;
            r["animalsCanGraze"] = Kit.Try(() => VirtualPlantsUtility.EnvironmentAllowsEatingVirtualPlantsNowAt(t));
            r["disease"] = d.PrimaryBiome.diseaseMtbDays;
            r["moveDifficulty"] = Kit.Try(() => WorldPathGrid.CalculatedMovementDifficultyAt(t, false));
            r["here"] = Find.WorldObjects.AllWorldObjects.Where(o => o.Tile == t).Select(o => (object)Kit.Clean(o.LabelCap)).ToList();
            var sb = new System.Text.StringBuilder();
            r["canSettle"] = Kit.Try(() => TileFinder.IsValidTileForNewSettlement(t, sb) ? (object)true : Kit.Clean(sb.ToString()) ?? "no");
            return r;
        }

        [Command("world-tile", "one or more world tiles in detail {tile or tiles:[..]; none = the tile the player picked}: climate, stone, growing season, coast, features, nearest settlements", "Read", Menu = true)]
        public static object TileInfo(Args a)
        {
            List<PlanetTile> l;
            if (Has(a, "tiles"))
                l = Items(a["tiles"]).Select(x => Tile(new Row { ["tile"] = x?.ToString() })).Take(20).ToList();
            else if (Has(a, "tile"))
                l = new List<PlanetTile>
                {
                    Tile(a)
                };
            else
            {
                PlanetTile s = W != null ? Find.WorldInterface.SelectedTile : default;
                if (!s.Valid)
                    s = Find.CurrentMap?.Tile ?? PlanetTile.Invalid;
                if (!s.Valid)
                    throw new ArgumentException("no tile is picked; give tile");
                l = new List<PlanetTile>
                {
                    s
                };
            }

            return l.Select(t =>
            {
                Row r = Describe(t, true);
                r["neighbors"] = Near(t, l.Count == 1 ? 8 : 4);
                return (object)r;
            }).ToList();
        }

        static object Near(PlanetTile t, int n) => Find.WorldObjects.Settlements.Where(s => s.Tile != t && s.Tile.Layer == t.Layer).Select(s => (s, d: W.grid.ApproxDistanceInTiles(t, s.Tile))).OrderBy(x => x.d).Take(n).Select(x => (object)(Kit.Clean(x.s.Label) + " (" + x.s.Faction?.Name + ", " + Relation(x.s.Faction) + ") " + Mathf.RoundToInt(x.d) + " tiles, tile " + Kit.At(x.s.Tile))).ToList();
        static string Relation(Faction f) => f == null ? "none" : f == Faction.OfPlayerSilentFail ? "you" : f.IsPlayer ? "another player" : Faction.OfPlayerSilentFail == null ? f.def.permanentEnemy ? "always hostile" : "unknown" : f.PlayerRelationKind + " " + f.PlayerGoodwill;
        [Command("world-find", "search the world for tiles {biome?, hills?: Flat|SmallHills|LargeHills|Mountainous, minC?, maxC?: average temperature, growAll?: grows all year, stone?: granite, river?, road?: true|false, coast?, caves?, feature?: part of a feature name, near?: tile, within?: tiles, from?: at least this many tiles from any settlement, limit?: default 15}", "Read", Menu = true)]
        public static object FindTiles(Args a)
        {
            WorldGrid g = W.grid;
            string biome = Text(a, "biome"), feature = Text(a, "feature"), stone = Text(a, "stone");
            Hilliness? hills = Has(a, "hills") ? Kit.Enumerated<Hilliness>(Text(a, "hills")) : (Hilliness? )null;
            double min = Has(a, "minC") ? Kit.Num(a["minC"]) : -999, max = Has(a, "maxC") ? Kit.Num(a["maxC"]) : 999;
            bool? river = Bool(a, "river"), road = Bool(a, "road"), coast = Bool(a, "coast"), caves = Bool(a, "caves"), grow = Bool(a, "growAll");
            PlanetTile near = Has(a, "near") ? Tile(a, "near") : PlanetTile.Invalid;
            int within = Int(a, "within", 60), from = Int(a, "from", 0), limit = Mathf.Clamp(Int(a, "limit", 15), 1, 60);
            var hits = new List<(PlanetTile t, float d)>();
            var towns = Find.WorldObjects.Settlements.Where(o => o.Tile.Layer == ((PlanetTile)0).Layer).Select(o => (tile: o.Tile, at: g.GetTileCenter(o.Tile).normalized)).ToArray();
            int total = g.TilesCount, i = 0;
            World world = W;
            // Only the nearest town is measured the exact way; a direction compare finds it.
            bool Remote(PlanetTile t)
            {
                if (towns.Length == 0)
                    return true;
                Vector3 v = g.GetTileCenter(t).normalized;
                int best = 0;
                float high = -2f;
                for (int k = 0; k < towns.Length; k++)
                {
                    float dot = Vector3.Dot(v, towns[k].at);
                    if (dot > high)
                    {
                        high = dot;
                        best = k;
                    }
                }

                return g.ApproxDistanceInTiles(towns[best].tile, t) >= from;
            }

            void Check(int n)
            {
                SurfaceTile d = g[n];
                if (d.WaterCovered || d.hilliness == Hilliness.Impassable)
                    return;
                if (hills != null && d.hilliness != hills || d.temperature < min || d.temperature > max || biome != null && !Kit.Match(biome, d.PrimaryBiome.label, d.PrimaryBiome.defName))
                    return;
                if (river != null && river == d.Rivers.NullOrEmpty() || road != null && road == d.Roads.NullOrEmpty())
                    return;
                if (feature != null && !d.Mutators.Any(m => Kit.Match(feature, m.defName, m.label)))
                    return;
                PlanetTile t = n;
                float dist = near.Valid ? g.ApproxDistanceInTiles(near, t) : 0;
                if (near.Valid && dist > within)
                    return;
                if (coast != null && coast != world.CoastDirectionAt(t).IsValid || caves != null && caves != world.HasCaves(t))
                    return;
                if (from > 0 && !Remote(t))
                    return;
                hits.Add((t, dist));
            }

            // A big world has over 100,000 tiles, so a little is done each frame and the game keeps running smoothly.
            return new Later(() =>
            {
                if (Current.Game == null || Find.World != world)
                    throw new InvalidOperationException("the world changed during the search");
                var slice = System.Diagnostics.Stopwatch.StartNew();
                while (i < total)
                {
                    Check(i++);
                    if ((i & 63) == 0 && slice.ElapsedMilliseconds >= 8)
                        return null;
                }

                return Finish();
            }, 60);
            Row Finish()
            {
                // The slow checks run last, on a spread of what is left.
                if (!near.Valid && hits.Count > 400)
                {
                    int step = hits.Count / 400;
                    hits = hits.Where((x, k) => k % step == 0).ToList();
                }

                var good = new List<object[]>();
                foreach (var(t, d)in hits.OrderBy(x => x.d))
                {
                    if (!TileFinder.IsValidTileForNewSettlement(t))
                        continue;
                    if (grow == true && GenTemperature.TwelfthsInAverageTemperatureRange(t, 6f, 42f).Count < 12)
                        continue;
                    var rock = W.NaturalRockTypesIn(t).Select(x => x.label).ToList();
                    if (stone != null && !rock.Any(r => Kit.Match(stone, r)))
                        continue;
                    Tile x = t.Tile;
                    good.Add(new object[] { Kit.At(t), x.PrimaryBiome.label, x.hilliness.ToString(), x.temperature, Zone_Growing.GrowingQuadrumsDescription(t), string.Join(" ", rock), string.Join(", ", x.Mutators.Select(m => m.label)), near.Valid ? (object)Mathf.RoundToInt(d) : null });
                    if (good.Count >= limit)
                        break;
                }

                var res = Kit.Table(new[] { "tile", "biome", "hills", "avgC", "growing", "stone", "features", "dist" }, good);
                if (good.Count >= limit)
                    res["note"] = "more exist; narrow the search";
                return res;
            }
        }

        // The landing site last picked here. A click by the player elsewhere on the world clears the game's own pick.
        internal static PlanetTile Picked = PlanetTile.Invalid;
        [Command("world-pick", "select a tile on the world and show it to the player {tile}; on the landing page this picks the landing site, and pressing Next stays separate", "Act", Menu = true)]
        public static object PickTile(Args a)
        {
            PlanetTile t = Tile(a);
            if (Current.ProgramState == ProgramState.Playing)
                CameraJumper.TryShowWorld();
            Find.WorldInterface.SelectedTile = t;
            Picked = t;
            Find.WorldCameraDriver.JumpTo(t);
            return Describe(t, true);
        }
    }
}
