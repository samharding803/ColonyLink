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

    // Remembers what each building or map order added, so a whole batch can be taken back while nobody has finished it.
    public static class Undo
    {
        sealed class Plan
        {
            public Thing Thing;
            public BuildableDef Def;
            public IntVec3 Cell;
        }

        sealed class Batch
        {
            public string Cmd;
            public int Tick;
            public Map Map;
            public List<Plan> Plans;
            public List<Designation> Marks;
        }

        static readonly HashSet<string> Watched = new HashSet<string> { "build", "build-area", "copy-area", "floor", "install", "designate", "design-build" };
        static readonly List<Batch> batches = new List<Batch>();
        static Game game;
        static IEnumerable<Thing> Planned(Map m) => m.listerThings.ThingsInGroup(ThingRequestGroup.Blueprint).Concat(m.listerThings.ThingsInGroup(ThingRequestGroup.BuildingFrame)).Where(t => t.Faction == Faction.OfPlayer);

        // Spots are there at once, without a blueprint, and can be taken away at once too.
        static IEnumerable<Thing> Spots(Map m) => m.listerBuildings.allBuildingsColonist.Where(t => t.def.BuildableByPlayer && t.def.GetStatValueAbstract(StatDefOf.WorkToBuild, t.Stuff) == 0f);
        /// <summary>Runs a command and notes what it added to the map. Not in multiplayer, where each game would remember something else.</summary>
        public static object Watch(string cmd, Args a, Func<Args, object> run)
        {
            Map m = Find.CurrentMap;
            if (Coop.On || !Watched.Contains(cmd) || m == null || Bool(a, "preview") == true)
                return run(a);
            var things = new HashSet<Thing>(Planned(m).Concat(Spots(m)));
            var marks = new HashSet<Designation>(m.designationManager.AllDesignations);
            object result = run(a);
            var b = new Batch
            {
                Cmd = cmd,
                Tick = Find.TickManager.TicksGame,
                Map = m,
                Plans = Planned(m).Concat(Spots(m)).Where(t => !things.Contains(t)).Select(t => new Plan { Thing = t, Def = t.def.entityDefToBuild ?? t.def, Cell = t.Position }).ToList(),
                Marks = m.designationManager.AllDesignations.Where(d => !marks.Contains(d)).ToList()
            };
            if (b.Plans.Count + b.Marks.Count == 0)
                return result;
            Forget();
            batches.Add(b);
            if (batches.Count > 20)
                batches.RemoveAt(0);
            if (result is Row r)
            {
                if (b.Plans.Count > 0)
                {
                    r["placed"] = b.Plans.Take(60).Select(p => (object)(p.Thing.ThingID + " " + Kit.At(p.Cell))).ToList();
                    if (b.Plans.Count > 60)
                        r["morePlaced"] = b.Plans.Count - 60;
                }

                r["undo"] = "undo takes this back";
            }

            return result;
        }

        /// <summary>Lets go of a closed game and its maps.</summary>
        public static void Leave()
        {
            batches.Clear();
            game = null;
        }

        static void Forget()
        {
            if (game != Current.Game)
                batches.Clear();
            game = Current.Game;
            batches.RemoveAll(b => !Find.Maps.Contains(b.Map));
        }

        // A blueprint turns into a frame once materials arrive, so the frame on the same spot counts too.
        static Thing Now(Batch b, Plan p) => !p.Thing.Destroyed && p.Thing.Spawned ? p.Thing : p.Cell.GetThingList(b.Map).FirstOrDefault(t => t is Frame && t.Faction == Faction.OfPlayer && t.Position == p.Cell && t.def.entityDefToBuild == p.Def);

        [Command("undo", "take back the last build, build-area, copy-area, floor, install, designate or design-build order, as far as it is not carried out yet {steps?: how many orders back, default 1, preview?: true only counts, list?: true shows what can be undone}; used materials are returned, finished work stays, and a plan that was replaced does not come back", "Act")]
        public static object UndoLast(Args a)
        {
            Forget();
            if (Bool(a, "list") == true)
                return new Row
                {
                    ["newestFirst"] = Enumerable.Reverse(batches).Select(b => (object)(b.Cmd + ": " + (b.Plans.Count + b.Marks.Count) + " orders, " + Kit.Clock(Find.TickManager.TicksGame - b.Tick) + " ago")).ToList()
                };
            int steps = Int(a, "steps", 1);
            if (steps < 1)
                throw new ArgumentException("steps is 1 or more");
            if (batches.Count == 0)
                throw new InvalidOperationException("nothing to undo; only building and map orders given since the game was loaded can be undone");
            bool preview = Bool(a, "preview") ?? false;
            int plans = 0, marks = 0, gone = 0;
            var what = new List<object>();
            foreach (Batch b in Enumerable.Reverse(batches).Take(steps).ToList())
            {
                what.Add(b.Cmd);
                foreach (Plan p in b.Plans)
                {
                    Thing t = Now(b, p);
                    if (t == null)
                    {
                        gone++;
                        continue;
                    }

                    if (!preview)
                        t.Destroy(t is Blueprint || t is Frame ? DestroyMode.Cancel : DestroyMode.Deconstruct);
                    plans++;
                }

                var open = new HashSet<Designation>(b.Map.designationManager.AllDesignations);
                foreach (Designation d in b.Marks)
                {
                    if (!open.Contains(d))
                    {
                        gone++;
                        continue;
                    }

                    if (!preview)
                        b.Map.designationManager.RemoveDesignation(d);
                    marks++;
                }

                if (!preview)
                    batches.Remove(b);
            }

            return new Row
            {
                ["preview"] = preview ? true : (object)null,
                ["orders"] = what,
                ["buildingPlans"] = plans,
                ["mapOrders"] = marks,
                ["alreadyDoneOrGone"] = gone,
                ["canStillUndo"] = batches.Count
            };
        }
    }
}
