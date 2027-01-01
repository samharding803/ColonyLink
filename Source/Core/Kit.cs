using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    internal static class Kit
    {
        public static bool Seen(Thing t)
        {
            if (t == null || t.Destroyed)
                return false;
            Map m = t.MapHeld;
            if (m == null)
                return t.Faction == Faction.OfPlayer;
            if (!t.PositionHeld.InBounds(m) || t.PositionHeld.Fogged(m))
                return false;
            if (t is Pawn p && p.Faction != Faction.OfPlayer && p.IsHiddenFromPlayer())
                return false;
            return true;
        }

        public static bool Known(ThingDef d) => !Find.HiddenItemsManager.Hidden(d);
        public static bool Mine(Thing t) => t.Faction == Faction.OfPlayer || t is Pawn p && (Prisoner(p) || Slave(p));
        // The game counts the prisoners and slaves of every player as "of the colony"; these are only your own.
        public static bool Prisoner(Pawn p) => p.IsPrisonerOfColony && !Coop.Foreign(p.HostFaction);
        public static bool Slave(Pawn p) => p.IsSlaveOfColony && !Coop.Foreign(p.Faction);
        // Things by id on any map, in inventories, beds, caskets and caravans.
        public static Thing Get(string id)
        {
            if (string.IsNullOrEmpty(id))
                throw new ArgumentException("missing id");
            Pawn who = FindPawn(id, false);
            if (who != null)
                return who;
            foreach (Map m in Maps())
            {
                Thing t = ThingKey.In(m.listerThings.AllThings, id);
                if (t != null && Seen(t))
                    return t;
            }

            var key = new ThingKey(id);
            foreach (Pawn p in Pawns())
            {
                if (!Seen(p))
                    continue;
                Thing t = p.equipment?.AllEquipmentListForReading.FirstOrDefault(x => key.Is(x)) ?? (Thing)p.apparel?.WornApparel.FirstOrDefault(x => key.Is(x));
                if (t == null && Mine(p))
                    t = p.inventory?.innerContainer.FirstOrDefault(x => key.Is(x));
                if (t != null)
                    return t;
            }

            throw new ArgumentException("no thing " + id + " in sight");
        }

        // Several things at once, in the order asked. Nothing is returned if one is missing, so an order never stops half way.
        public static List<Thing> GetMany(List<string> ids)
        {
            var found = new Dictionary<string, Thing>();
            var want = new HashSet<string>(ids);
            if (ids.Count > 1)
                foreach (Map m in Maps())
                {
                    if (found.Count == want.Count)
                        break;
                    ThingKey.Many(m.listerThings.AllThings, want, found);
                }

            return ids.ConvertAll(id => found.TryGetValue(id, out Thing t) && (Seen(t) || t is Pawn p && Mine(p)) ? t : Get(id));
        }

        // "x,z, x,z" by reason instead of one line per cell.
        public static object Refusals(Dictionary<string, List<string>> no) => no == null || no.Count == 0 ? null : no.OrderByDescending(p => p.Value.Count).Take(12).ToDictionary(p => p.Key, p => (object)(p.Value.Count + " at " + string.Join(" ", p.Value.Take(6)) + (p.Value.Count > 6 ? " ..." : "")));
        public static void Refuse(Dictionary<string, List<string>> no, string why, IntVec3 c)
        {
            if (!no.TryGetValue(why, out var l))
                no[why] = l = new List<string>();
            l.Add(c.x + "," + c.z);
        }

        /// <summary>The maps to search, the one in view first. A shared order belongs to one map and leaves the others alone.</summary>
        public static IEnumerable<Map> Maps()
        {
            Map c = Find.CurrentMap;
            if (c != null)
                yield return c;
            if (Coop.Carrying)
                yield break;
            foreach (Map m in Find.Maps)
                if (m != c)
                    yield return m;
        }

        public static IEnumerable<Pawn> Pawns() => Maps().SelectMany(m => m.mapPawns.AllPawns.ToList()).Concat(Find.WorldObjects.Caravans.Where(c => c.IsPlayerControlled && !Coop.Carrying).SelectMany(c => c.PawnsListForReading));
        /// <summary>All maps but the homes of other players.</summary>
        public static IEnumerable<Map> OwnMaps() => Find.Maps.Where(m => !Coop.Foreign(m));
        // A pawn by id, or by name for your own people.
        public static Pawn FindPawn(string id, bool must = true)
        {
            Pawn found = null;
            int named = 0;
            var key = new ThingKey(id);
            foreach (Pawn p in Pawns())
            {
                if (key.Is(p) && (Mine(p) || Seen(p)))
                    return p;
                if ((p.IsColonist || Prisoner(p) || Slave(p) || p.IsColonyMech) && string.Equals(p.LabelShort, id, StringComparison.OrdinalIgnoreCase))
                {
                    found = p;
                    named++;
                }
            }

            if (named == 1)
                return found;
            if (named > 1)
                throw new ArgumentException("several people are named " + id + "; use the id");
            return must ? throw new ArgumentException("no pawn " + id + " in sight" + (Coop.Carrying ? " on this map; use map-switch for another" : "")) : null;
        }

        public static Pawn Pawn(Args a, string k = "id") => FindPawn(Text(a, k) ?? throw new ArgumentException("missing " + k));
        public static Pawn Commanded(Pawn p)
        {
            Coop.Check(p);
            if (!p.Spawned)
                throw new ArgumentException(p.LabelShort + " is not on a map");
            if (p.Dead || p.Downed)
                throw new ArgumentException(p.LabelShort + " is down");
            if (p.InMentalState)
                throw new ArgumentException(p.LabelShort + " is in a mental state: " + p.MentalStateDef?.label);
            if (!p.IsColonistPlayerControlled && !p.IsColonyMechPlayerControlled && !p.IsPlayerControlled)
                throw new ArgumentException(p.LabelShort + " does not take your orders");
            return p;
        }

        public static List<string> Names(Args a, string many = "ids", string one = "id")
        {
            object o = Has(a, many) ? a[many] : Has(a, one) ? a[one] : throw new ArgumentException("missing " + many);
            var l = Items(o).Select(x => x?.ToString()).ToList();
            if (l.Count == 0 || l.Count > 200)
                throw new ArgumentException("give 1-200 " + many);
            return l;
        }

        // "colonists" stands for every colonist who can take orders.
        public static List<Pawn> People(Args a)
        {
            var l = new List<Pawn>();
            foreach (string s in Names(a))
                if (s == "colonists")
                    l.AddRange(CurrentMap().mapPawns.FreeColonistsSpawned);
                else
                    l.Add(FindPawn(s));
            return l.Distinct().ToList();
        }

        public static IntVec3 Cell(Args a, Map map, string x = "x", string z = "z")
        {
            var c = new IntVec3(Int(a, x), 0, Int(a, z));
            if (!c.InBounds(map))
                throw new ArgumentException("cell is off the map: " + c.x + "," + c.z);
            return c;
        }

        // {x,z} or {x,z,x2,z2} or {cells:[[x,z],...]} or {rects:[[x,z,x2,z2],...]}
        public static List<IntVec3> Cells(Args a, Map map, int max = 20000)
        {
            var set = new HashSet<IntVec3>();
            void Add(int x, int z, int x2, int z2)
            {
                CellRect r = CellRect.FromLimits(new IntVec3(x, 0, z), new IntVec3(x2, 0, z2));
                if (!r.InBounds(map))
                    throw new ArgumentException("off the map: " + r);
                if ((long)r.Width * r.Height > max)
                    throw new ArgumentException("at most " + max + " cells");
                foreach (IntVec3 c in r)
                    set.Add(c);
            }

            if (Has(a, "cells"))
                foreach (object o in Items(a["cells"]))
                {
                    var p = Items(o);
                    if (p.Count != 2)
                        throw new ArgumentException("cells are [x,z]");
                    Add(ToInt(p[0]), ToInt(p[1]), ToInt(p[0]), ToInt(p[1]));
                }

            if (Has(a, "rects"))
                foreach (object o in Items(a["rects"]))
                {
                    var p = Items(o);
                    if (p.Count != 4)
                        throw new ArgumentException("rects are [x,z,x2,z2]");
                    Add(ToInt(p[0]), ToInt(p[1]), ToInt(p[2]), ToInt(p[3]));
                }

            if (Has(a, "x"))
            {
                int x = Int(a, "x"), z = Int(a, "z");
                Add(x, z, Int(a, "x2", x), Int(a, "z2", z));
            }

            if (set.Count == 0)
                throw new ArgumentException("give x,z(,x2,z2), cells or rects");
            if (set.Count > max)
                throw new ArgumentException("at most " + max + " cells");
            return set.ToList();
        }

        public static bool HasCells(Args a) => Has(a, "x") || Has(a, "cells") || Has(a, "rects");
        public static T Def<T>(string name, string what = null)
            where T : Def
        {
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("missing " + (what ?? typeof(T).Name));
            T d = DefDatabase<T>.GetNamedSilentFail(name) ?? DefDatabase<T>.AllDefsListForReading.FirstOrDefault(x => string.Equals(x.defName, name, StringComparison.OrdinalIgnoreCase) || string.Equals(x.label, name, StringComparison.OrdinalIgnoreCase));
            if (d != null)
                return d;
            var near = DefDatabase<T>.AllDefsListForReading.Where(x => x.defName.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0 || (x.label ?? "").IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0).Take(8).Select(x => x.defName);
            throw new ArgumentException("no " + (what ?? typeof(T).Name) + " " + name + (near.Any() ? "; close ones: " + string.Join(", ", near) : ""));
        }

        // "rice" means the plant that gives rice, not the rice itself.
        public static ThingDef Plant(string name)
        {
            var all = DefDatabase<ThingDef>.AllDefsListForReading.Where(d => d.IsPlant && d.plant.sowTags.Count > 0).ToList();
            bool Same(string x) => string.Equals(x, name, StringComparison.OrdinalIgnoreCase);
            return all.FirstOrDefault(d => Same(d.defName) || Same(d.label) || Same(d.label.Replace(" plant", ""))) ?? all.FirstOrDefault(d => d.plant.harvestedThingDef != null && (Same(d.plant.harvestedThingDef.label) || Same(d.plant.harvestedThingDef.defName))) ?? Def<ThingDef>(name, "plant");
        }

        public static T Enumerated<T>(string s)
            where T : struct => Enum.TryParse(s, true, out T v) && Enum.IsDefined(typeof(T), v) ? v : throw new ArgumentException("use one of: " + string.Join(", ", Enum.GetNames(typeof(T))));
        // A table is shorter than a list of objects: column names once, then plain rows.
        public static Row Table(string[] cols, IEnumerable<object[]> rows, int limit = 0)
        {
            var all = rows.ToList();
            var show = limit > 0 && all.Count > limit ? all.GetRange(0, limit) : all;
            // Columns that are empty in every row are left out.
            var keep = Enumerable.Range(0, cols.Length).Where(i => show.Count == 0 || show.Any(x => !(x[i] == null || x[i] is string s && s.Length == 0))).ToArray();
            if (keep.Length < cols.Length)
            {
                cols = keep.Select(i => cols[i]).ToArray();
                show = show.ConvertAll(x => keep.Select(i => x[i]).ToArray());
            }

            var r = new Row
            {
                ["cols"] = cols,
                ["rows"] = show
            };
            if (limit > 0 && all.Count > limit)
                r["more"] = all.Count - limit;
            return r;
        }

        public static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s))
                return null;
            s = s.StripTags().Replace("\r", "").Trim();
            while (s.Contains("\n\n"))
                s = s.Replace("\n\n", "\n");
            return s.Length > 3000 ? s.Substring(0, 3000) + "…" : s;
        }

        public static string Clean(TaggedString s) => Clean(s.Resolve());
        public static object Try(Func<object> f)
        {
            try
            {
                return f();
            }
            catch
            {
                return null;
            }
        }

        /// <summary>How many of an item the colony can use on this map.</summary>
        public static int Stock(ThingDef d, Map m) => d == null ? 0 : d.CountAsResource ? m.resourceCounter.GetCount(d) : m.listerThings.ThingsOfDef(d).Where(t => !t.IsForbidden(Faction.OfPlayer) && !t.Position.Fogged(m)).Sum(t => t.stackCount);
        /// <summary>An area people can be kept in, by its name; null stands for unrestricted.</summary>
        public static Area AllowedArea(Map m, string name) => name == null || name.Equals("unrestricted", StringComparison.OrdinalIgnoreCase) ? null : m.areaManager.AllAreas.FirstOrDefault(x => x.AssignableAsAllowed() && string.Equals(x.Label, name, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException("no area " + name + "; there are: unrestricted, " + string.Join(", ", m.areaManager.AllAreas.Where(x => x.AssignableAsAllowed()).Select(x => x.Label)));
        /// <summary>The home map with the most people, or null.</summary>
        public static Map HomeMap() => Find.Maps.Where(x => x.IsPlayerHome).OrderByDescending(x => x.mapPawns.FreeColonistsSpawnedCount).FirstOrDefault();
        public static int Pct(float f) => (int)Math.Round(f * 100f);
        public static object At(Thing t) => t.SpawnedOrAnyParentSpawned ? t.PositionHeld.x + "," + t.PositionHeld.z : null;
        public static object At(IntVec3 c) => c.x + "," + c.z;
        // The planet's surface is layer 0; the layer is only named for places such as orbit.
        public static object At(PlanetTile t) => t.Layer == null || t.Layer.IsRootSurface ? t.tileId.ToString() : t.ToString();
        public static double Num(object o) => Convert.ToDouble(o, CultureInfo.InvariantCulture);
        public static bool Match(string find, params string[] texts) => find == null || texts.Any(t => t != null && t.IndexOf(find, StringComparison.OrdinalIgnoreCase) >= 0);
        public static string Clock(int ticks) => ticks < 0 ? null : ticks >= 60000 ? (ticks / 60000f).ToString("0.#", CultureInfo.InvariantCulture) + "d" : (ticks / 2500f).ToString("0.#", CultureInfo.InvariantCulture) + "h";
        public static object Report(AcceptanceReport r) => r.Accepted ? null : string.IsNullOrEmpty(r.Reason) ? "not allowed" : Clean(r.Reason);
        public static Caravan Caravan(Args a, string k = "caravan")
        {
            var mine = Find.WorldObjects.Caravans.Where(c => c.IsPlayerControlled).ToList();
            if (!Has(a, k))
                return mine.Count == 1 ? mine[0] : throw new ArgumentException(mine.Count == 0 ? "you have no caravan" : "give caravan: " + string.Join(", ", mine.Select(c => c.ID + " " + c.Label)));
            string s = Text(a, k);
            return mine.FirstOrDefault(c => c.ID.ToString() == s || c.Label == s) ?? throw new ArgumentException("no caravan " + s);
        }
    }
}
