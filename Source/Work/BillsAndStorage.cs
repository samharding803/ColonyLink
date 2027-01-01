using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RimWorld;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    // The same bill and storage options a player sees in the bill's Details window and the Storage tab.
    public static class SettingsCommands
    {
        [Command("settings", "full bill or storage settings {ids:[workbench, shelf, zone:<label> or zone#number]}", "Read")]
        public static object Show(IDictionary<string, object> args)
        {
            Map map = CurrentMap();
            var rows = new List<object>();
            foreach (string id in Ids(args))
            {
                if (TryBench(map, id, out IBillGiver bench))
                    rows.Add(new Dictionary<string, object> { ["id"] = id, ["bills"] = bench.BillStack.Bills.Select((b, i) => (object)DescribeBill(b, i)).ToList() });
                else
                    rows.Add(DescribeStorage(id, Storage(map, id)));
            }

            return rows;
        }

        [Command("bill-set", "change one workbench bill, or add one with recipe {id, index?|recipe?: from recipes, style?: with recipe, the name of a religious version from recipes, all?: true|false, allow?:[], disallow?:[], suspended?, repeat?: forever|count|until, count?, radius?: tiles or 'unlimited', worker?: pawn id or 'any', skill?:[min,max], move?: -1 up, 1 down, condition?:[min%,max%] of the items used up, counts?:{condition?:[min%,max%], tainted?, worn?} for what an until bill counts as in stock}; allow and disallow take item, category or special filter names such as AllowRotten", "Act")]
        public static object BillSet(IDictionary<string, object> args)
        {
            Map map = CurrentMap();
            string id = Text(args, "id") ?? throw new ArgumentException("missing id");
            if (!TryBench(map, id, out IBillGiver bench))
                throw new ArgumentException(id + " is not one of your workbenches");
            // Check everything first, so a mistake changes nothing.
            string recipeName = Text(args, "recipe");
            RecipeDef recipe = null;
            Bill bill = null;
            if (recipeName != null)
            {
                recipe = ((Thing)bench).def.AllRecipes.FirstOrDefault(r => r.defName == recipeName && r.AvailableNow && r.AvailableOnNow((Thing)bench)) ?? throw new ArgumentException("this workbench cannot do " + recipeName);
                if (bench.BillStack.Count >= BillStack.MaxCount)
                    throw new ArgumentException("this workbench has no room for another bill");
            }
            else
            {
                int index = Int(args, "index");
                if (index < 0 || index >= bench.BillStack.Count)
                    throw new ArgumentException("no bill " + index + "; there are " + bench.BillStack.Count);
                bill = bench.BillStack[index];
                recipe = bill.recipe;
            }

            Precept_ThingStyle style = null;
            string styleName = Text(args, "style");
            if (styleName != null)
            {
                if (bill != null)
                    throw new ArgumentException("style goes with recipe, for a new bill");
                var all = Styles(recipe).ToList();
                var hits = all.Where(p => string.Equals(Kit.Clean(p.LabelCap), styleName, StringComparison.OrdinalIgnoreCase)).ToList();
                if (hits.Count == 0)
                    hits = all.Where(p => Kit.Match(styleName, Kit.Clean(p.LabelCap))).ToList();
                if (hits.Count != 1)
                    throw new ArgumentException((hits.Count == 0 ? "no style " : "several styles fit ") + styleName + "; " + (all.Count == 0 ? recipe.defName + " has no religious version" : "there are: " + string.Join(", ", all.Select(p => Kit.Clean(p.LabelCap)))));
                style = hits[0];
            }

            Change change = ReadChange(args);
            bool? suspended = Bool(args, "suspended");
            string repeat = Text(args, "repeat");
            BillRepeatModeDef mode = repeat == null ? null : repeat == "forever" ? BillRepeatModeDefOf.Forever : repeat == "count" ? BillRepeatModeDefOf.RepeatCount : repeat == "until" ? BillRepeatModeDefOf.TargetCount : throw new ArgumentException("repeat must be forever, count or until");
            if (mode == BillRepeatModeDefOf.TargetCount && !recipe.WorkerCounter.CanCountProducts(bill as Bill_Production ?? (Bill_Production)null))
                throw new ArgumentException("this recipe makes nothing that can be counted; use forever or count");
            int? count = Has(args, "count") ? Int(args, "count") : (int? )null;
            if (count < 0 || count > 99999)
                throw new ArgumentException("count must be 0-99999");
            float? radius = null;
            string radiusText = Text(args, "radius");
            if (radiusText != null)
            {
                if (radiusText == "unlimited")
                    radius = Bill.MaxIngredientSearchRadius;
                else if (float.TryParse(radiusText, NumberStyles.Float, CultureInfo.InvariantCulture, out float r) && r >= 3f && r <= Bill.MaxIngredientSearchRadius)
                    radius = r;
                else
                    throw new ArgumentException("radius must be 3-" + Bill.MaxIngredientSearchRadius + " or 'unlimited'");
            }

            string worker = Text(args, "worker");
            Pawn pawn = null;
            if (worker != null && worker != "any")
                pawn = map.mapPawns.FreeColonistsAndPrisonersSpawned.FirstOrDefault(p => p.ThingID == worker && p.IsColonist) ?? throw new ArgumentException("no colonist " + worker);
            IntRange? skill = null;
            if (Has(args, "skill"))
            {
                List<object> pair = Items(args["skill"]);
                if (pair.Count != 2)
                    throw new ArgumentException("skill must be [min,max]");
                int lo = ToInt(pair[0]), hi = ToInt(pair[1]);
                if (lo < 0 || hi > 20 || lo > hi)
                    throw new ArgumentException("skill must be within 0-20");
                skill = new IntRange(lo, hi);
            }

            IDictionary<string, object> counts = null;
            FloatRange? stock = null;
            if (Has(args, "counts"))
            {
                counts = args["counts"] as IDictionary<string, object> ?? throw new ArgumentException("counts must be an object");
                stock = Condition(counts);
                if ((bill?.recipe ?? recipe).ProducedThingDef == null)
                    throw new ArgumentException("this recipe makes nothing that can be counted");
            }

            if (bill != null && !(bill is Bill_Production) && (counts != null || mode != null || count != null))
                throw new ArgumentException("this bill has no repeat setting");
            if (bill == null)
            {
                bill = recipe.MakeNewBill(style);
                bench.BillStack.AddBill(bill);
            }

            if (change.Any)
                Apply(change, bill.ingredientFilter, recipe.fixedIngredientFilter, true);
            if (suspended != null)
                bill.suspended = suspended.Value;
            if (radius != null)
                bill.ingredientSearchRadius = radius.Value;
            if (skill != null)
                bill.allowedSkillRange = skill.Value;
            if (pawn != null)
                bill.SetPawnRestriction(pawn);
            else if (worker == "any")
                bill.SetAnyPawnRestriction();
            if (bill is Bill_Production made)
            {
                if (mode != null)
                    made.repeatMode = mode;
                if (count != null)
                {
                    if (made.repeatMode == BillRepeatModeDefOf.TargetCount)
                        made.targetCount = count.Value;
                    else
                        made.repeatCount = count.Value;
                }

                if (stock != null)
                    made.hpRange = stock.Value;
                if (counts != null)
                {
                    made.includeTainted = Bool(counts, "tainted") ?? made.includeTainted;
                    made.includeEquipped = Bool(counts, "worn") ?? made.includeEquipped;
                }

                made.paused = false;
            }

            bill.nextTickToSearchForIngredients = 0;
            int move = Int(args, "move", 0), at = bench.BillStack.IndexOf(bill);
            if (move != 0 && at + move >= 0 && at + move < bench.BillStack.Count)
                bench.BillStack.Reorder(bill, move);
            var answer = DescribeBill(bill, bench.BillStack.IndexOf(bill));
            if (!map.mapPawns.FreeColonistsSpawned.Concat(map.mapPawns.SlavesOfColonySpawned).Any(p => recipe.PawnSatisfiesSkillRequirements(p)))
                answer["warning"] = "nobody here has the skill for this: " + Kit.Clean(recipe.MinSkillString);
            return answer;
        }

        [Command("storage-set", "change shelves and stockpiles together {ids:[shelf id, zone:<label> or zone#number], all?: true|false, allow?:[], disallow?:[], priority?: Low|Normal|Preferred|Important|Critical, condition?:[min%,max%]}; allow and disallow take item, category or special filter names such as AllowRotten", "Act")]
        public static object StorageSet(IDictionary<string, object> args)
        {
            Map map = CurrentMap();
            var targets = Ids(args).Select(id => new KeyValuePair<string, IStoreSettingsParent>(id, Storage(map, id))).ToList();
            Change change = ReadChange(args);
            StoragePriority? priority = null;
            string wanted = Text(args, "priority");
            if (wanted != null)
            {
                if (!Enum.TryParse(wanted, true, out StoragePriority p) || p == StoragePriority.Unstored || !Enum.IsDefined(typeof(StoragePriority), p))
                    throw new ArgumentException("unknown priority " + wanted);
                priority = p;
            }

            if (!change.Any && priority == null)
                throw new ArgumentException("nothing to change");
            foreach (IStoreSettingsParent t in targets.Select(t => t.Value))
            {
                StorageSettings s = t.GetStoreSettings();
                if (change.Any)
                    Apply(change, s.filter, t.GetParentStoreSettings()?.filter, false);
                if (priority != null)
                    s.Priority = priority.Value;
            }

            return targets.Select(t => (object)DescribeStorage(t.Key, t.Value)).ToList();
        }

        internal sealed class Change
        {
            public bool? All;
            public readonly List<Def> Allow = new List<Def>(), Disallow = new List<Def>();
            public FloatRange? Worn;
            public bool Any => All != null || Allow.Count > 0 || Disallow.Count > 0 || Worn != null;
        }

        internal static Change ReadChange(IDictionary<string, object> args)
        {
            var c = new Change
            {
                All = Bool(args, "all"),
                Worn = Condition(args)
            };
            if (Has(args, "allow"))
                c.Allow.AddRange(Items(args["allow"]).Select(FindFilterDef));
            if (Has(args, "disallow"))
                c.Disallow.AddRange(Items(args["disallow"]).Select(FindFilterDef));
            return c;
        }

        // Hit points in whole percent, like the slider in the game's own filter window.
        static FloatRange? Condition(IDictionary<string, object> args)
        {
            if (!Has(args, "condition"))
                return null;
            List<object> pair = Items(args["condition"]);
            if (pair.Count != 2)
                throw new ArgumentException("condition must be [min,max] in percent");
            int lo = ToInt(pair[0]), hi = ToInt(pair[1]);
            if (lo < 0 || hi > 100 || lo > hi)
                throw new ArgumentException("condition must be within 0-100");
            return new FloatRange(lo / 100f, hi / 100f);
        }

        static List<object> Percent(FloatRange r) => new List<object>
        {
            (int)Math.Round(r.min * 100f),
            (int)Math.Round(r.max * 100f)
        };
        static Def FindFilterDef(object o)
        {
            string name = o?.ToString() ?? "";
            return (Def)DefDatabase<SpecialThingFilterDef>.GetNamedSilentFail(name) ?? (Def)DefDatabase<ThingCategoryDef>.GetNamedSilentFail(name) ?? (Def)DefDatabase<ThingDef>.GetNamedSilentFail(name) ?? throw new ArgumentException("no item, category or special filter named " + name);
        }

        internal static void Apply(Change c, ThingFilter filter, ThingFilter parent, bool bill)
        {
            if (c.All == true)
                filter.SetAllowAll(parent, bill);
            else if (c.All == false)
                filter.SetDisallowAll(null, null);
            foreach (Def d in c.Allow)
                SetItems(filter, d, true);
            foreach (Def d in c.Disallow)
                SetItems(filter, d, false);
            if (c.Worn != null)
            {
                if (!filter.allowedHitPointsConfigurable)
                    throw new ArgumentException("this has no condition setting");
                filter.AllowedHitPointsPercents = c.Worn.Value;
            }

            // Special filters last: turning a category on or off also flips the special filters inside it.
            foreach (SpecialThingFilterDef d in c.Allow.OfType<SpecialThingFilterDef>())
                filter.SetAllow(d, true);
            foreach (SpecialThingFilterDef d in c.Disallow.OfType<SpecialThingFilterDef>())
                filter.SetAllow(d, false);
            // Never allow what the workbench or shelf cannot take, just as the game's own window does not offer it.
            if (parent != null)
                foreach (ThingDef d in filter.AllowedThingDefs.Where(d => !parent.Allows(d)).ToList())
                    filter.SetAllow(d, false);
        }

        static void SetItems(ThingFilter filter, Def d, bool allow)
        {
            if (d is ThingCategoryDef cat)
                filter.SetAllow(cat, allow, null, null);
            else if (d is ThingDef thing)
                filter.SetAllow(thing, allow);
        }

        static Dictionary<string, object> DescribeBill(Bill b, int index)
        {
            var row = new Dictionary<string, object>
            {
                ["index"] = index,
                ["label"] = b.LabelCap,
                ["recipe"] = b.recipe.defName,
                ["suspended"] = b.suspended,
                ["radius"] = b.ingredientSearchRadius >= Bill.MaxIngredientSearchRadius ? (object)"unlimited" : b.ingredientSearchRadius,
                ["worker"] = b.PawnRestriction?.ThingID ?? (b.SlavesOnly ? "any slave" : b.MechsOnly ? "any mech" : b.NonMechsOnly ? "any non-mech" : "any"),
                ["skill"] = new List<object>
                {
                    b.allowedSkillRange.min,
                    b.allowedSkillRange.max
                }
            };
            if (b is Bill_Production p)
            {
                row["repeat"] = p.repeatMode == BillRepeatModeDefOf.Forever ? "forever" : p.repeatMode == BillRepeatModeDefOf.TargetCount ? "until" : "count";
                if (p.repeatMode != BillRepeatModeDefOf.Forever)
                    row["count"] = p.repeatMode == BillRepeatModeDefOf.TargetCount ? p.targetCount : p.repeatCount;
                if (p.repeatMode == BillRepeatModeDefOf.TargetCount)
                    row["counts"] = new Dictionary<string, object>
                    {
                        ["condition"] = Percent(p.hpRange),
                        ["tainted"] = p.includeTainted,
                        ["worn"] = p.includeEquipped
                    };
            }

            DescribeFilter(row, b.ingredientFilter, b.recipe.fixedIngredientFilter);
            return row;
        }

        // Religious buildings, such as a named sculpture, use the same recipe as the plain one.
        static IEnumerable<Precept_ThingStyle> Styles(RecipeDef r) => Faction.OfPlayer.ideos == null || r.ProducedThingDef == null ? Enumerable.Empty<Precept_ThingStyle>() : Faction.OfPlayer.ideos.AllIdeos.SelectMany(i => i.cachedPossibleBuildings).Where(p => p.ThingDef == r.ProducedThingDef);

        [Command("recipes", "what a workbench can make {id, find?}, with the religious versions of a recipe, which bill-set takes as style", "Read")]
        public static object Recipes(IDictionary<string, object> args)
        {
            Map map = CurrentMap();
            string id = Text(args, "id") ?? throw new ArgumentException("missing id"), find = Text(args, "find");
            if (!TryBench(map, id, out IBillGiver bench))
                throw new ArgumentException(id + " is not one of your workbenches");
            var t = (Thing)bench;
            return t.def.AllRecipes.Where(r => r.AvailableNow && r.AvailableOnNow(t)).Select(r => (r, styles: Styles(r).Select(p => Kit.Clean(p.LabelCap)).ToList())).Where(x => Kit.Match(find, new[] { x.r.defName, x.r.label }.Concat(x.styles).ToArray())).Select(x => (object)new Dictionary<string, object>
            {
                ["recipe"] = x.r.defName,
                ["label"] = Kit.Clean(x.r.LabelCap),
                ["styles"] = x.styles.Count == 0 ? null : x.styles.Select(s => (object)s).ToList(),
                ["skill"] = x.r.skillRequirements == null || x.r.skillRequirements.Count == 0 ? null : string.Join(", ", x.r.skillRequirements.Select(s => s.skill.label + " " + s.minLevel))
            }).ToList();
        }

        [Command("storage-link", "link shelves so they share one setting, as the Link settings button does {ids:[shelves], the first one's settings are used} or unlink them {ids, unlink: true}", "Act")]
        public static object StorageLink(IDictionary<string, object> args)
        {
            Map map = CurrentMap();
            var ids = Ids(args).Distinct().ToList();
            bool unlink = Bool(args, "unlink") ?? false;
            // Every shelf is checked first, so a mistake links nothing.
            var l = ids.Select(id => (id, m: Storage(map, id) as IStorageGroupMember ?? throw new ArgumentException(id + " cannot be linked; only shelves and other storage buildings can"))).ToList();
            if (!unlink)
            {
                if (l.Count < 2)
                    throw new ArgumentException("give two or more ids");
                foreach (var x in l)
                    if (x.m.StorageGroupTag != l[0].m.StorageGroupTag)
                        throw new ArgumentException(x.id + " is another kind of storage than " + l[0].id + ", so the game does not link them");
                StorageGroup g = l[0].m.Group;
                if (g == null)
                {
                    g = map.storageGroups.NewGroup();
                    g.InitFrom(l[0].m);
                }

                foreach (var x in l)
                    x.m.SetStorageGroup(g);
                return new Dictionary<string, object>
                {
                    ["linked"] = g.members.OfType<Thing>().Select(t => (object)t.ThingID).ToList(),
                    ["priority"] = g.GetStoreSettings().Priority.ToString()
                };
            }

            var was = l.Where(x => x.m.Group != null).ToList();
            if (was.Count == 0)
                throw new InvalidOperationException("none of these are linked");
            foreach (var x in was)
                x.m.SetStorageGroup(null);
            return new Dictionary<string, object>
            {
                ["unlinked"] = was.Select(x => (object)x.id).ToList()
            };
        }

        static Dictionary<string, object> DescribeStorage(string id, IStoreSettingsParent t)
        {
            StorageSettings s = t.GetStoreSettings();
            var row = new Dictionary<string, object>
            {
                ["id"] = id,
                ["priority"] = s.Priority.ToString()
            };
            if (t is IStorageGroupMember member && member.Group != null)
                row["linkedWith"] = member.Group.members.OfType<Thing>().Where(x => x != t).Select(x => (object)x.ThingID).ToList();
            if (t is ISlotGroupParent place && place.Map is Map at)
            {
                var cells = place.AllSlotCells().ToList();
                row["stacks"] = cells.Sum(c => c.GetItemCount(at)) + " of " + cells.Sum(c => c.GetMaxItemsAllowedInCell(at));
            }

            DescribeFilter(row, s.filter, t.GetParentStoreSettings()?.filter);
            return row;
        }

        internal static void DescribeFilter(Dictionary<string, object> row, ThingFilter f, ThingFilter parent)
        {
            List<ThingDef> on = f.AllowedThingDefs.Where(d => parent == null || parent.Allows(d)).ToList();
            row["allowedCount"] = on.Count;
            if (f.allowedHitPointsConfigurable)
                row["condition"] = Percent(f.AllowedHitPointsPercents);
            row["allowedByCategory"] = on.GroupBy(d => d.FirstThingCategory?.defName ?? "other").OrderByDescending(g => g.Count()).ToDictionary(g => g.Key, g => (object)g.Count());
            if (on.Count <= 25)
                row["allowed"] = on.Select(d => (object)d.defName).ToList();
            row["specialOff"] = DefDatabase<SpecialThingFilterDef>.AllDefsListForReading.Where(d => d.configurable && !f.Allows(d)).Select(d => (object)d.defName).ToList();
        }

        static bool TryBench(Map map, string id, out IBillGiver bench)
        {
            bench = null;
            if (id.StartsWith("zone"))
                return false;
            Thing t = Mine(map, id);
            if (t is Pawn || !(t is IBillGiver giver) || giver.BillStack == null)
                return false;
            bench = giver;
            return true;
        }

        static IStoreSettingsParent Storage(Map map, string id)
        {
            object found;
            if (id.StartsWith("zone:"))
            {
                string label = id.Substring(5);
                found = map.zoneManager.AllZones.OfType<Zone_Stockpile>().FirstOrDefault(z => z.label == label) ?? throw new ArgumentException("no stockpile named " + label);
            }
            else if (id.StartsWith("zone@"))
            {
                string[] p = id.Substring(5).Split(',');
                if (p.Length != 2 || !int.TryParse(p[0], out int x) || !int.TryParse(p[1], out int z))
                    throw new ArgumentException("use zone@x,z");
                var cell = new IntVec3(x, 0, z);
                if (!cell.InBounds(map))
                    throw new ArgumentException("cell is off the map: " + cell);
                found = map.zoneManager.ZoneAt(cell) as Zone_Stockpile ?? throw new ArgumentException("no stockpile at " + p[0] + "," + p[1]);
            }
            else
                found = Mine(map, id);
            if (!(found is IStoreSettingsParent parent) || !parent.StorageTabVisible || parent.GetStoreSettings() == null)
                throw new ArgumentException(id + " has no storage settings");
            return parent;
        }
    }
}
