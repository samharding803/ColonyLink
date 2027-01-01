using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // Standing orders: the mod carries them out by itself once an hour of game time, without any assistant.
    // The assistant only sets them up and changes the numbers. They are kept in a file for each colony, not in the save.
    public static class Standing
    {
        public sealed class Entry
        {
            public int N, Count;
            public string Kind, Thing;
            public bool Each, Over, On = true;
            // Not kept: how it goes now.
            public string State;
            public bool Stuck;
            public int Best = -1, Since;
        }

        public static readonly string[] Kinds = { "make", "chop", "mine", "hunt", "blight", "allow", "warn" };
        const int Most = 30, Hour = 2500, Day = 60000;
        static readonly List<Entry> list = new List<Entry>();
        static int session;
        static int last;
        static bool dirty;
        static readonly Store store = new Store(".orders.json", () =>
        {
            list.Clear();
            dirty = true;
        }, d => list.AddRange(Parse(d)), () => Pack(list));

        public static List<Entry> All => store.Ready() ? list : new List<Entry>();

        public static IEnumerable<Entry> Parse(Dictionary<string, object> data) => Store.List(data, "orders").Cast<Dictionary<string, object>>().Select(d => new Entry
        {
            N = Store.Int(d, "n"),
            Kind = Store.Str(d, "kind"),
            Thing = Store.Str(d, "thing"),
            Count = Store.Int(d, "count"),
            Each = Store.Bool(d, "each"),
            Over = Store.Bool(d, "over"),
            On = Store.Bool(d, "on")
        }).Where(x => Kinds.Contains(x.Kind));

        public static Row Pack(IEnumerable<Entry> l) => new Row { ["orders"] = l.Select(x => (object)new Row { ["n"] = x.N, ["kind"] = x.Kind, ["thing"] = x.Thing, ["count"] = x.Count, ["each"] = x.Each, ["over"] = x.Over, ["on"] = x.On }).ToList() };

        public static void Save()
        {
            dirty = true;
            store.Save();
        }

        public static void Check()
        {
            if (!Watchers.Playing || Memory.Colony == null || !LinkMod.Settings.enabled || Find.TickManager.TicksGame < 10)
                return;
            int tick = Find.TickManager.TicksGame;
            if (session != Memory.Session)
            {
                session = Memory.Session;
                foreach (Entry e in All)
                {
                    e.State = null;
                    e.Stuck = false;
                    e.Best = -1;
                }

                last = tick;
                dirty = true;
            }

            if (All.Count == 0 || !dirty && tick - last < Hour && tick >= last)
                return;
            dirty = false;
            last = tick;
            Map m = Kit.HomeMap();
            foreach (Entry e in All.ToList())
            {
                if (!e.On || m == null)
                {
                    e.State = e.On ? "waiting for a home" : "off";
                    e.Stuck = false;
                    e.Best = -1;
                    continue;
                }

                bool was = e.Stuck;
                try
                {
                    e.Stuck = false;
                    e.State = Do(e, m, tick);
                }
                catch (Exception x)
                {
                    e.Stuck = true;
                    e.State = "went wrong: " + x.Message;
                    Note.Once("[Colony Link] standing order " + e.N + ": " + x, 9911840 + e.N);
                }

                if (e.Stuck && !was)
                    Lookout.Happened("order " + e.N, 10, false, (e.Kind == "warn" ? "" : "Standing order " + e.N + " (" + Label(e, m) + ") needs a look: ") + e.State + ".");
            }
        }

        static int People(Map m) => m.mapPawns.FreeColonistsAndPrisonersSpawned.Concat(m.mapPawns.SlavesOfColonySpawned).Distinct().Count();
        static int Want(Entry e, Map m) => e.Each ? e.Count * Mathf.Max(1, m == null ? 1 : People(m)) : e.Count;
        static ThingDef Def(Entry e) => DefDatabase<ThingDef>.GetNamedSilentFail(e.Thing) ?? throw new InvalidOperationException(e.Thing + " is not in the game any more, maybe because a mod is gone");
        static bool Meat(ThingDef d) => d.IsMeat && d.ingestible?.sourceDef?.race is RaceProperties r && !r.Humanlike && r.FleshType != FleshTypeDefOf.Insectoid;

        public static string Label(Entry e, Map m)
        {
            string each = e.Each ? " (" + e.Count + " each)" : "";
            string thing = e.Thing == null ? null : DefDatabase<ThingDef>.GetNamedSilentFail(e.Thing)?.label ?? e.Thing;
            switch (e.Kind)
            {
                case "make":
                    return "Keep " + Want(e, m) + " " + thing + each;
                case "chop":
                    return "Chop to " + Want(e, m) + " wood" + each;
                case "mine":
                    return "Mine to " + Want(e, m) + " " + thing + each;
                case "hunt":
                    return "Hunt to " + Want(e, m) + " meat" + each;
                case "blight":
                    return "Cut blighted plants";
                case "allow":
                    return "Allow dropped things";
                default:
                    return "Warn: " + thing + (e.Over ? " over " : " under ") + Want(e, m) + each;
            }
        }

        static bool Calm(Map m) => m.dangerWatcher.DangerRating == StoryDanger.None;

        // Below half and no better for a day: something is in the way that the mod cannot see.
        static string Slow(Entry e, int have, int want, int tick, string why)
        {
            if (have >= want || have > e.Best || e.Best < 0 || tick < e.Since)
            {
                e.Best = have;
                e.Since = tick;
            }
            else if (have * 2 < want && tick - e.Since > Day)
            {
                e.Stuck = true;
                return "have " + have + " of " + want + " and it has not grown for a day; " + why;
            }

            return "have " + have + " of " + want;
        }

        static string Do(Entry e, Map m, int tick)
        {
            switch (e.Kind)
            {
                case "make":
                    return Make(e, m, tick);
                case "chop":
                    return Chop(e, m, tick);
                case "mine":
                    return Mine(e, m, tick);
                case "hunt":
                    return Hunt(e, m, tick);
                case "blight":
                    return Blight(m);
                case "allow":
                    return Allow(m);
                default:
                    int want = Want(e, m), have = e.Thing == "wealth" ? (int)m.wealthWatcher.WealthTotal : Kit.Stock(Def(e), m);
                    string name = e.Thing == "wealth" ? "The colony's wealth" : Def(e).LabelCap.ToString();
                    e.Stuck = e.Over ? have > want : have < want;
                    return name + " is " + have + (e.Stuck ? ", " + (e.Over ? "over" : "under") + " your limit of " + want : "");
            }
        }

        static IEnumerable<(Building b, BillStack s)> Benches(Map m) => m.listerBuildings.allBuildingsColonist.Where(b => b is IBillGiver g && g.BillStack != null).Select(b => (b, ((IBillGiver)b).BillStack));

        static string Make(Entry e, Map m, int tick)
        {
            ThingDef d = Def(e);
            int want = Want(e, m), have = Kit.Stock(d, m);
            var bills = Benches(m).SelectMany(x => x.s.Bills.OfType<Bill_Production>().Where(b => b.recipe.ProducedThingDef == d && b.repeatMode != BillRepeatModeDefOf.RepeatCount)).ToList();
            var live = bills.Where(b => !b.suspended).ToList();
            if (bills.Count > 0 && live.Count == 0)
            {
                e.Stuck = have < want;
                return "have " + have + " of " + want + ", but its bill is suspended";
            }

            foreach (Bill_Production b in live)
            {
                if (!b.recipe.WorkerCounter.CanCountProducts(b))
                    continue;
                b.repeatMode = BillRepeatModeDefOf.TargetCount;
                b.targetCount = want;
                b.unpauseWhenYouHave = Mathf.Min(b.unpauseWhenYouHave, Mathf.Max(0, want - 1));
            }

            if (live.Count == 0)
            {
                var fit = Benches(m).Where(x => x.s.Count < BillStack.MaxCount).SelectMany(x => x.b.def.AllRecipes.Where(r => r.ProducedThingDef == d && r.AvailableNow).Select(r => (x.b, x.s, r))).ToList();
                if (fit.Count == 0)
                {
                    e.Stuck = true;
                    return "no workbench here can make " + d.label + " now (missing the bench, the research, or room for a bill)";
                }

                var able = fit.Where(x => m.mapPawns.FreeColonistsSpawned.Any(p => x.r.PawnSatisfiesSkillRequirements(p))).ToList();
                if (able.Count == 0)
                {
                    e.Stuck = true;
                    return "nobody has the skill to make " + d.label;
                }

                var best = able.OrderByDescending(x => ((IBillGiver)x.b).CurrentlyUsableForBills()).ThenBy(x => x.r.products.Count == 0 ? 1 : x.r.products[0].count).First();
                var bill = best.r.MakeNewBill() as Bill_Production;
                if (bill == null || !best.r.WorkerCounter.CanCountProducts(bill))
                {
                    e.Stuck = true;
                    return d.label + " cannot be counted by a bill";
                }

                bill.repeatMode = BillRepeatModeDefOf.TargetCount;
                bill.targetCount = want;
                best.s.AddBill(bill);
            }

            return Slow(e, have, want, tick, "look at the ingredients, the workbench and who has that work switched on");
        }

        // The middle of what the colony has built, to work near home first.
        static IntVec3 Home(Map m)
        {
            var l = m.mapPawns.FreeColonistsSpawned;
            var b = m.listerBuildings.allBuildingsColonist;
            if (b.Count > 0)
                return new IntVec3((int)b.Average(x => x.Position.x), 0, (int)b.Average(x => x.Position.z));
            return l.Count > 0 ? l[0].Position : m.Center;
        }

        const int Reach = 70;

        static string Chop(Entry e, Map m, int tick)
        {
            int want = Want(e, m), have = Kit.Stock(ThingDefOf.WoodLog, m);
            DesignationManager dm = m.designationManager;
            int coming = dm.SpawnedDesignationsOfDef(DesignationDefOf.HarvestPlant).Concat(dm.SpawnedDesignationsOfDef(DesignationDefOf.CutPlant)).Where(x => x.target.Thing is Plant p && p.def.plant.harvestedThingDef == ThingDefOf.WoodLog).Sum(x => ((Plant)x.target.Thing).YieldNow());
            if (have + coming < want && Calm(m))
            {
                IntVec3 home = Home(m);
                int goal = want + want / 5, added = 0;
                foreach (Plant p in m.listerThings.ThingsInGroup(ThingRequestGroup.Plant).OfType<Plant>().Where(p => Tree(p, m) && p.Position.InHorDistOf(home, Reach)).OrderBy(p => p.Position.DistanceToSquared(home)))
                {
                    if (have + coming >= goal || added >= 25)
                        break;
                    if (dm.HasMapDesignationOn(p) || !m.reachability.CanReachColony(p.Position))
                        continue;
                    dm.AddDesignation(new Designation(p, DesignationDefOf.HarvestPlant));
                    coming += p.YieldNow();
                    added++;
                }

                if (coming == 0)
                {
                    e.Stuck = true;
                    return "have " + have + " of " + want + ", and there are no grown trees left within " + Reach + " tiles";
                }
            }

            return Slow(e, have, want, tick, "look at who has plant cutting switched on") + (coming > 0 ? ", " + coming + " more marked" : "");
        }

        // Grown, ordinary trees outside of growing zones. Anima, gauranlen and other special trees are left alone.
        static bool Tree(Plant p, Map m) => p.def.plant.IsTree && p.def.plant.treeCategory != TreeCategory.Super && p.def.plant.harvestedThingDef == ThingDefOf.WoodLog && p.CanYieldNow() && p.YieldNow() > 0 && !p.Position.Fogged(m) && !p.IsForbidden(Faction.OfPlayer) && !(m.zoneManager.ZoneAt(p.Position) is Zone_Growing) && p.TryGetComp<CompPlantPreventCutting>()?.PreventCutting != true && p.Position.GetEdifice(m) == null;

        static string Mine(Entry e, Map m, int tick)
        {
            ThingDef d = Def(e);
            int want = Want(e, m), have = Kit.Stock(d, m), coming = 0;
            DesignationManager dm = m.designationManager;
            var ores = DefDatabase<ThingDef>.AllDefsListForReading.Where(x => x.mineable && x.building?.mineableThing == d && x.building.mineableDropChance > 0.5f).ToList();
            var all = ores.SelectMany(o => m.listerThings.ThingsOfDef(o)).Where(t => !t.Position.Fogged(m)).ToList();
            bool Marked(Thing t) => dm.DesignationAt(t.Position, DesignationDefOf.Mine) != null || dm.DesignationAt(t.Position, DesignationDefOf.MineVein) != null;
            coming = all.Where(Marked).Sum(t => t.def.building.EffectiveMineableYield);
            if (have + coming < want && Calm(m))
            {
                IntVec3 home = Home(m);
                int goal = want + want / 5, added = 0, close = 0;
                foreach (Thing t in all.Where(t => !Marked(t)).OrderBy(t => t.Position.DistanceToSquared(home)))
                {
                    if (have + coming >= goal || added >= 15)
                        break;
                    if (NearBase(t.Position, m))
                    {
                        close++;
                        continue;
                    }

                    if (!m.reachability.CanReachColony(t.Position) && !GenAdj.CellsAdjacent8Way(t).Any(c => c.InBounds(m) && c.Standable(m) && !c.Fogged(m) && m.reachability.CanReachColony(c)))
                        continue;
                    dm.AddDesignation(new Designation(t.Position, DesignationDefOf.Mine));
                    coming += t.def.building.EffectiveMineableYield;
                    added++;
                }

                if (coming == 0)
                {
                    e.Stuck = true;
                    return "have " + have + " of " + want + ", and there is no " + d.label + " in sight to mine" + (close > 0 ? " except " + close + " pieces right beside your walls, which are left alone" : "");
                }
            }

            return Slow(e, have, want, tick, "look at who has mining switched on") + (coming > 0 ? ", " + coming + " more marked" : "");
        }

        // Digging beside the base could open a wall to raiders.
        static bool NearBase(IntVec3 c, Map m)
        {
            foreach (IntVec3 n in GenRadial.RadialCellsAround(c, 3.9f, true))
            {
                if (!n.InBounds(m))
                    continue;
                if (n.GetEdifice(m)?.Faction == Faction.OfPlayer)
                    return true;
                Room r = n.GetRoom(m);
                if (r != null && r.ProperRoom && !r.PsychologicallyOutdoors)
                    return true;
            }

            return false;
        }

        static string Hunt(Entry e, Map m, int tick)
        {
            int want = Want(e, m), have = m.resourceCounter.AllCountedAmounts.Where(x => Meat(x.Key)).Sum(x => x.Value);
            DesignationManager dm = m.designationManager;
            int Gives(Pawn p) => Mathf.RoundToInt(p.GetStatValue(StatDefOf.MeatAmount));
            int coming = dm.SpawnedDesignationsOfDef(DesignationDefOf.Hunt).Where(x => x.target.Thing is Pawn).Sum(x => Gives((Pawn)x.target.Thing));
            if (have + coming < want && Calm(m))
            {
                if (!m.mapPawns.FreeColonistsSpawned.Any(p => !p.Downed && p.workSettings != null && p.workSettings.WorkIsActive(WorkTypeDefOf.Hunting) && WorkGiver_HunterHunt.HasHuntingWeapon(p)))
                {
                    e.Stuck = true;
                    return "have " + have + " of " + want + ", but nobody with hunting switched on has a fitting weapon";
                }

                IntVec3 home = Home(m);
                int added = 0;
                foreach (Pawn p in m.mapPawns.AllPawnsSpawned.Where(p => Huntable(p, m)).OrderBy(p => p.Position.DistanceToSquared(home)).ToList())
                {
                    if (have + coming >= want || added >= 4)
                        break;
                    if (!m.reachability.CanReachColony(p.Position))
                        continue;
                    dm.AddDesignation(new Designation(p, DesignationDefOf.Hunt));
                    coming += Gives(p);
                    added++;
                }

                if (coming == 0)
                    return "have " + have + " of " + want + ", waiting for harmless animals to come by";
            }

            return Slow(e, have, want, tick, "look at the hunters and who has cooking switched on for butchering") + (coming > 0 ? ", about " + coming + " more marked" : "");
        }

        // Wild animals that hardly ever fight back: no predators, nothing that explodes, nothing holy.
        static bool Huntable(Pawn p, Map m) => p.RaceProps.Animal && p.Faction == null && !p.Dead && !p.Downed && !p.InMentalState && !p.Position.Fogged(m) && !p.IsHiddenFromPlayer() && !p.RaceProps.predator && !p.RaceProps.Insect && p.RaceProps.IsFlesh && p.RaceProps.deathAction?.workerClass == null | p.RaceProps.deathAction?.workerClass == typeof(DeathActionWorker_Simple) && PawnUtility.GetManhunterOnDamageChance(p) < 0.03f && m.designationManager.DesignationOn(p, DesignationDefOf.Hunt) == null && m.designationManager.DesignationOn(p, DesignationDefOf.Tame) == null && !m.mapPawns.FreeColonistsSpawned.Any(c => c.Ideo != null && c.Ideo.IsVeneratedAnimal(p));

        static string Blight(Map m)
        {
            DesignationManager dm = m.designationManager;
            int n = 0;
            foreach (Plant p in m.listerThings.ThingsOfDef(ThingDefOf.Blight).Select(b => b.Position.GetPlant(m)).Where(p => p != null && p.Blighted && !p.Position.Fogged(m)).Distinct().ToList())
            {
                n++;
                if (dm.DesignationOn(p, DesignationDefOf.CutPlant) != null)
                    continue;
                dm.RemoveAllDesignationsOn(p);
                dm.AddDesignation(new Designation(p, DesignationDefOf.CutPlant));
            }

            return n == 0 ? "no blight" : n + " blighted plants marked to cut";
        }

        static string Allow(Map m)
        {
            if (!Calm(m))
                return "waiting until the danger is over";
            int n = 0;
            foreach (Thing t in m.listerThings.ThingsInGroup(ThingRequestGroup.HaulableEver).Where(t => t.def.category == ThingCategory.Item && !(t is Corpse) && m.areaManager.Home[t.Position] && !t.Position.Fogged(m) && t.IsForbidden(Faction.OfPlayer)).ToList())
            {
                t.SetForbidden(false, false);
                n++;
            }

            return n == 0 ? "nothing forbidden in the home area" : n + " things allowed";
        }

        static Row Show(Entry e) => new Row { ["n"] = e.N, ["order"] = Label(e, Find.CurrentMap), ["kind"] = e.Kind, ["thing"] = e.Thing, ["count"] = e.Kind == "blight" || e.Kind == "allow" ? null : (object)e.Count, ["each"] = e.Each ? (object)true : null, ["on"] = e.On, ["now"] = e.State, ["stuck"] = e.Stuck ? (object)true : null };

        [Command("standing", "the standing orders the mod carries out by itself once an hour of game time, and how each one goes", "Read")]
        public static object List(Args a) => All.Select(e => (object)Show(e)).ToList();

        [Command("standing-set", "add a standing order the mod carries out by itself, or change one with n {n?, kind: make (keep a stock with bills)|chop (wood)|mine (ore in sight, never beside your walls)|hunt (harmless animals, count is meat)|blight (cut sick plants)|allow (allow dropped things in the home area when it is calm)|warn (say when a stock or the wealth passes a limit), thing?: item def for make, mine and warn, or wealth for warn, count?, each?: true counts per person, over?: true for warn, default under, on?: bool}", "Act")]
        public static object Set(Args a)
        {
            store.Need();
            var l = list;
            foreach (string k in a.Keys)
                if (!new[] { "n", "kind", "thing", "count", "each", "over", "on" }.Contains(k))
                    throw new ArgumentException("no option " + k);
            Entry old = null;
            if (Has(a, "n"))
            {
                int n = Int(a, "n");
                old = l.FirstOrDefault(x => x.N == n) ?? throw new ArgumentException("no standing order " + n + "; see standing");
            }
            else if (l.Count >= Most)
                throw new InvalidOperationException("there are " + Most + " standing orders already");
            var e = new Entry { N = old?.N ?? l.Select(x => x.N).DefaultIfEmpty(0).Max() + 1, Kind = Text(a, "kind") ?? old?.Kind ?? throw new ArgumentException("missing kind"), Each = Bool(a, "each") ?? old?.Each ?? false, Over = Bool(a, "over") ?? old?.Over ?? false, On = Bool(a, "on") ?? old?.On ?? true };
            if (!Kinds.Contains(e.Kind))
                throw new ArgumentException("kind is " + string.Join(", ", Kinds));
            bool counts = e.Kind != "blight" && e.Kind != "allow";
            if (counts)
            {
                e.Count = Has(a, "count") ? Int(a, "count") : old != null && old.Count > 0 ? old.Count : throw new ArgumentException("missing count");
                if (e.Count < 1 || e.Count > (e.Thing == "wealth" || e.Kind == "warn" ? 10000000 : 20000))
                    throw new ArgumentException("count is too small or too big");
            }

            if (e.Kind == "make" || e.Kind == "mine" || e.Kind == "warn")
            {
                string thing = Text(a, "thing") ?? old?.Thing ?? throw new ArgumentException("missing thing");
                if (e.Kind == "warn" && thing == "wealth")
                    e.Thing = thing;
                else
                {
                    ThingDef d = Kit.Def<ThingDef>(thing, "item");
                    e.Thing = d.defName;
                    if (e.Kind == "make" && !DefDatabase<RecipeDef>.AllDefsListForReading.Any(r => r.ProducedThingDef == d))
                        throw new ArgumentException("nothing makes " + d.label + " at a workbench");
                    if (e.Kind == "mine" && !DefDatabase<ThingDef>.AllDefsListForReading.Any(x => x.mineable && x.building?.mineableThing == d))
                        throw new ArgumentException(d.label + " does not come from an ore");
                }
            }

            Entry twin = l.FirstOrDefault(x => x != old && x.Kind == e.Kind && x.Thing == e.Thing && x.Over == e.Over);
            if (twin != null)
                throw new ArgumentException("standing order " + twin.N + " does this already; change it with n");
            if (old != null)
                l[l.IndexOf(old)] = e;
            else
                l.Add(e);
            Save();
            Check();
            Row r = Show(e);
            r["note"] = "the mod does this by itself from now on; the player has a switch for it under Colony in the chat window";
            return r;
        }

        [Command("standing-remove", "end a standing order {n}; bills and marks it made stay", "Act")]
        public static object Remove(Args a)
        {
            int n = Int(a, "n");
            store.Need();
            if (list.RemoveAll(x => x.N == n) == 0)
                throw new ArgumentException("no standing order " + n + "; see standing");
            Save();
            return new Row { ["left"] = All.Count };
        }
    }
}
