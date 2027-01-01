using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI.Group;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // Testing tools do what a player cannot do by hand. Only the player can turn them on, in the mod settings, which the assistant cannot open or press.
    // The switch is off each time the game starts, and never works in commitment mode.
    public static class TestTools
    {
        public static bool On;
        public static void Check()
        {
            if (!On)
                throw new InvalidOperationException("testing tools are off. Only the player can turn them on: Options, Mod settings, Colony Link");
            if (Find.GameInfo.permadeathMode)
                throw new InvalidOperationException("testing tools never work in a commitment mode game");
        }

        [Command("test-event", "testing tools only: make an event happen now, such as RaidEnemy, OrbitalTraderArrival, TraderCaravanArrival, Infestation, ManhunterPack, ToxicFallout, Eclipse {name, points?: raid size, default what the colony would get now, faction?: name} or {find?: word} to list events", "Act", Test = true)]
        public static object Event(Args a)
        {
            Map m = CurrentMap();
            string name = Text(a, "name"), find = Text(a, "find");
            if (name == null)
                return Kit.Table(new[] { "name", "label", "kind" }, DefDatabase<IncidentDef>.AllDefsListForReading.Where(d => Kit.Match(find, d.defName, d.label)).OrderBy(d => d.defName).Select(d => new object[] { d.defName, d.label, d.category?.defName }), 200);
            var def = Kit.Def<IncidentDef>(name, "event");
            IIncidentTarget target = def.TargetAllowed(m) ? (IIncidentTarget)m : def.TargetAllowed(Find.World) ? Find.World : m;
            IncidentParms p = StorytellerUtility.DefaultParmsNow(def.category, target);
            p.forced = true;
            if (Has(a, "points"))
            {
                double points = Kit.Num(a["points"]);
                if (points < 35 || points > 20000)
                    throw new ArgumentException("points is 35 to 20000");
                p.points = (float)points;
            }

            if (Has(a, "faction"))
                p.faction = FactionNamed(Text(a, "faction"));
            if (!def.Worker.TryExecute(p))
                throw new InvalidOperationException("the game could not make " + def.defName + " happen here now");
            return new Row
            {
                ["happened"] = def.defName,
                ["points"] = p.points > 0 ? (object)(int)p.points : null,
                ["faction"] = p.faction?.Name
            };
        }

        [Command("test-spawn", "testing tools only: put things, finished buildings, animals or people on the map {def: thing or person/animal kind, x, z, count?, stuff?, rot?: 0-3 for buildings, side?: mine|enemy|none for people and animals}", "Act", Test = true)]
        public static object Spawn(Args a)
        {
            Map m = CurrentMap();
            IntVec3 c = Kit.Cell(a, m);
            string name = Text(a, "def") ?? throw new ArgumentException("missing def");
            int count = Int(a, "count", 1);
            ThingDef d = DefDatabase<ThingDef>.GetNamedSilentFail(name);
            PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamedSilentFail(name);
            var made = new List<Thing>();
            if (kind != null && (d == null || d.race != null))
            {
                if (count < 1 || count > 50)
                    throw new ArgumentException("count is 1 to 50 for people and animals");
                string side = (Text(a, "side") ?? "none").ToLowerInvariant();
                if (side != "mine" && side != "enemy" && side != "none")
                    throw new ArgumentException("side is mine, enemy or none");
                bool person = kind.RaceProps.Humanlike;
                Faction own = kind.defaultFactionDef == null ? null : Find.FactionManager.FirstFactionOfDef(kind.defaultFactionDef);
                Faction f = side == "mine" ? Faction.OfPlayer : side == "enemy" ? own != null && own.HostileTo(Faction.OfPlayer) ? own : Find.FactionManager.RandomEnemyFaction() : person ? own != null && !own.IsPlayer ? own : Find.FactionManager.RandomNonHostileFaction() : null;
                if (side == "enemy" && f == null)
                    throw new InvalidOperationException("this world has no enemy faction");
                for (int i = 0; i < count; i++)
                {
                    Pawn p = PawnGenerator.GeneratePawn(kind, f);
                    if (!CellFinder.TryFindRandomSpawnCellForPawnNear(c, m, out IntVec3 at))
                        throw new InvalidOperationException("no room near " + Kit.At(c) + "; " + made.Count + " placed");
                    GenSpawn.Spawn(p, at, m);
                    made.Add(p);
                }

                if (side == "enemy")
                    LordMaker.MakeNewLord(f, new LordJob_AssaultColony(f), m, made.Cast<Pawn>());
            }
            else
            {
                if (d == null)
                    d = Kit.Def<ThingDef>(name, "thing or kind");
                if (d.category == ThingCategory.Building ? d.blueprintDef == null && !DebugThingPlaceHelper.IsDebugSpawnable(d) : !DebugThingPlaceHelper.IsDebugSpawnable(d))
                    throw new ArgumentException(d.defName + " cannot be placed like this");
                ThingDef stuff = !d.MadeFromStuff ? null : Has(a, "stuff") ? Kit.Def<ThingDef>(Text(a, "stuff"), "material") : GenStuff.DefaultStuffFor(d);
                if (stuff != null && !(stuff.stuffProps?.CanMake(d) ?? false))
                    throw new ArgumentException(d.defName + " cannot be made of " + stuff.defName);
                if (d.category == ThingCategory.Building)
                {
                    if (count != 1)
                        throw new ArgumentException("place buildings one at a time");
                    int rot = Int(a, "rot", 0);
                    if (rot < 0 || rot > 3)
                        throw new ArgumentException("rot is 0 to 3");
                    var r = new Rot4(rot);
                    if (!GenAdj.OccupiedRect(c, r, d.Size).InBounds(m))
                        throw new ArgumentException("it does not fit on the map there");
                    Thing t = ThingMaker.MakeThing(d, stuff);
                    if (d.CanHaveFaction)
                        t.SetFactionDirect(Faction.OfPlayer);
                    made.Add(GenSpawn.Spawn(t, c, m, r));
                }
                else
                {
                    if (count < 1 || count > 5000)
                        throw new ArgumentException("count is 1 to 5000");
                    while (count > 0)
                    {
                        Thing t = ThingMaker.MakeThing(d, stuff);
                        t.stackCount = Math.Min(count, Math.Max(1, d.stackLimit));
                        count -= t.stackCount;
                        if (made.Count >= 100 || !GenPlace.TryPlaceThing(t, c, m, ThingPlaceMode.Near, out Thing placed))
                            throw new InvalidOperationException("no more room; " + made.Count + " stacks placed");
                        made.Add(placed);
                    }
                }
            }

            return new Row
            {
                ["placed"] = made.Distinct().Take(50).Select(t => (object)(t.ThingID + " " + Kit.Clean(t.LabelCap) + " " + Kit.At(t))).ToList()
            };
        }

        [Command("test-person", "testing tools only: change people or animals {ids, do: heal | down | kill | recruit, or needs%?: 0-100 sets every need}", "Act", Test = true)]
        public static object Person(Args a)
        {
            string what = Text(a, "do")?.ToLowerInvariant();
            bool needs = Has(a, "needs%");
            if (what == null && !needs)
                throw new ArgumentException("give do or needs%");
            if (what != null && what != "heal" && what != "down" && what != "kill" && what != "recruit")
                throw new ArgumentException("do is heal, down, kill or recruit");
            double level = needs ? Kit.Num(a["needs%"]) : 0;
            if (level < 0 || level > 100)
                throw new ArgumentException("needs% is 0 to 100");
            var people = Kit.Names(a).Select(id => Kit.FindPawn(id)).ToList();
            if (what == "recruit" && people.Any(p => !p.RaceProps.Humanlike && !p.RaceProps.Animal))
                throw new ArgumentException("only people and animals can be recruited");
            foreach (Pawn p in people)
            {
                if (what == "heal" && !p.Dead)
                {
                    foreach (Hediff h in p.health.hediffSet.hediffs.Where(h => h.def.isBad || h is Hediff_Injury || h is Hediff_MissingPart).ToList())
                        if (h is Hediff_MissingPart part)
                        {
                            if (p.health.hediffSet.hediffs.Contains(h))
                                p.health.RestorePart(part.Part);
                        }
                        else if (p.health.hediffSet.hediffs.Contains(h))
                            p.health.RemoveHediff(h);
                }
                else if (what == "down" && !p.Downed)
                    HealthUtility.DamageUntilDowned(p, false);
                else if (what == "kill" && !p.Dead)
                    p.Kill(null);
                else if (what == "recruit" && p.Faction != Faction.OfPlayer)
                    InteractionWorker_RecruitAttempt.DoRecruit(CurrentMap().mapPawns.FreeColonistsSpawned.FirstOrDefault() ?? p, p, false);
                if (needs && !p.Dead && p.needs != null)
                    foreach (Need n in p.needs.AllNeeds)
                        n.CurLevelPercentage = (float)(level / 100);
            }

            return new Row
            {
                ["changed"] = people.Select(p => (object)(p.ThingID + " " + p.LabelShort + (p.Dead ? " (dead)" : p.Downed ? " (down)" : ""))).ToList()
            };
        }

        [Command("test-research", "testing tools only: finish a research project and what it needs {project}", "Act", Test = true)]
        public static object Research(Args a)
        {
            var d = Kit.Def<ResearchProjectDef>(Text(a, "project") ?? throw new ArgumentException("missing project"), "project");
            if (d.IsFinished)
                throw new InvalidOperationException(d.defName + " is finished already");
            Find.ResearchManager.FinishProject(d);
            return new Row
            {
                ["finished"] = d.defName
            };
        }

        [Command("test-build", "testing tools only: finish the building plans in an area at once, without materials {x,z,x2?,z2?}", "Act", Test = true)]
        public static object Finish(Args a)
        {
            Map m = CurrentMap();
            int done = 0, floors = 0;
            foreach (Thing plan in Kit.Cells(a, m).SelectMany(c => c.GetThingList(m)).Where(t => (t is Blueprint_Build || t is Frame) && t.Faction == Faction.OfPlayer).Distinct().ToList())
            {
                if (plan.Destroyed)
                    continue;
                BuildableDef b = plan.def.entityDefToBuild;
                IntVec3 c = plan.Position;
                Rot4 rot = plan.Rotation;
                ThingDef stuff = plan is Blueprint_Build bp ? bp.stuffToUse : plan.Stuff;
                plan.Destroy(DestroyMode.Cancel);
                if (b is TerrainDef floor)
                {
                    m.terrainGrid.SetTerrain(c, floor);
                    floors++;
                }
                else
                {
                    Thing t = ThingMaker.MakeThing((ThingDef)b, stuff);
                    if (t.def.CanHaveFaction)
                        t.SetFactionDirect(Faction.OfPlayer);
                    GenSpawn.Spawn(t, c, m, rot);
                    done++;
                }
            }

            return new Row
            {
                ["buildings"] = done,
                ["floors"] = floors
            };
        }

        internal static Faction FactionNamed(string name)
        {
            var l = Find.FactionManager.AllFactionsVisible.Where(f => !f.IsPlayer && Kit.Match(name, f.Name, f.def.defName)).ToList();
            if (l.Count != 1)
                throw new ArgumentException((l.Count == 0 ? "no faction " : "several factions fit ") + name + ": " + string.Join(", ", (l.Count == 0 ? Find.FactionManager.AllFactionsVisible.Where(f => !f.IsPlayer) : l).Select(f => f.Name)));
            return l[0];
        }
    }
}
