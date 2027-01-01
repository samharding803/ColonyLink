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

    // Things worth stopping or waking up for. Only what the player could notice.
    public sealed class Watch
    {
        public static readonly string[] Kinds =
        {
            "threat",
            "death",
            "down",
            "near",
            "break",
            "bleeding",
            "hungry",
            "fire",
            "enemy",
            "letter",
            "built",
            "idle",
            "research",
            "healthy"
        };
        static readonly string[] Usual =
        {
            "threat",
            "death",
            "down",
            "near"
        };
        readonly HashSet<string> kinds;
        readonly string find;
        readonly int threats, deaths, letters;
        readonly HashSet<int> down, broken, bleeding, hungry, idle, near;
        readonly int enemies, fires;
        readonly string project;
        int nextTick;
        public Watch(Args a, bool usual)
        {
            kinds = new HashSet<string>(usual ? Usual : new string[0]);
            if (Has(a, "until"))
                foreach (object o in Items(a["until"]))
                    if (Kinds.Contains(o?.ToString()))
                        kinds.Add(o.ToString());
                    else
                        throw new ArgumentException("until is any of: " + string.Join(", ", Kinds));
            find = Text(a, "find");
            threats = Events.Threats;
            deaths = Events.Deaths;
            letters = Events.LastLetter;
            down = Who(p => p.Downed);
            broken = Who(p => p.InMentalState);
            bleeding = Who(Bleeding);
            hungry = Who(Hungry);
            idle = Who(Idle);
            near = new HashSet<int>(kinds.Contains("near") ? Near().Select(p => p.thingIDNumber) : new int[0]);
            if (kinds.Contains("enemy"))
                enemies = Enemies();
            if (kinds.Contains("fire"))
                fires = Fires();
            project = Find.ResearchManager.GetProject()?.defName;
        }

        static IEnumerable<Pawn> People => Kit.OwnMaps().SelectMany(m => m.mapPawns.FreeColonistsSpawned).Concat(Kit.OwnMaps().SelectMany(m => m.mapPawns.SlavesOfColonySpawned)).Distinct();

        static HashSet<int> Who(Func<Pawn, bool> f) => new HashSet<int>(People.Where(f).Select(p => p.thingIDNumber));
        static bool Bleeding(Pawn p) => p.health.hediffSet.BleedRateTotal > 0.1f;
        static bool Hungry(Pawn p) => p.needs?.food != null && p.needs.food.CurCategory >= HungerCategory.UrgentlyHungry;
        static bool Idle(Pawn p) => !p.Drafted && !p.Downed && p.mindState.IsIdle && p.Awake();
        static int Enemies() => Kit.OwnMaps().Sum(m => m.mapPawns.AllPawnsSpawned.Count(p => !p.Downed && !Kit.Mine(p) && p.HostileTo(Faction.OfPlayer) && Kit.Seen(p)));
        // Enemies that came close to one of your people, so a fight can be led from its start.
        static IEnumerable<Pawn> Near() => Kit.OwnMaps().SelectMany(m => m.mapPawns.AllPawnsSpawned.Where(p => !p.Downed && !Kit.Mine(p) && p.HostileTo(Faction.OfPlayer) && Kit.Seen(p) && m.mapPawns.FreeColonistsSpawned.Any(c => c.Position.InHorDistOf(p.Position, 30f))));
        static int Fires() => Kit.OwnMaps().Sum(m => m.listerThings.ThingsOfDef(ThingDefOf.Fire).Count(Kit.Seen));
        static string New(HashSet<int> before, Func<Pawn, bool> f)
        {
            Pawn p = People.FirstOrDefault(x => f(x) && !before.Contains(x.thingIDNumber));
            return p?.LabelShort;
        }

        /// <summary>Why to stop now, or null.</summary>
        public string Check(bool now = false)
        {
            if (kinds.Contains("threat") && Events.Threats != threats)
                return "threat: " + Events.LastThreat;
            if (kinds.Contains("death") && Events.Deaths != deaths)
                return "death: " + Events.LastDeath;
            int t = Find.TickManager.TicksGame;
            if (!now && t < nextTick)
                return null;
            nextTick = t + 30;
            string s;
            if (kinds.Contains("letter"))
            {
                Letter l = Find.LetterStack.LettersListForReading.FirstOrDefault(x => x.ID > letters && Kit.Match(find, x.Label.Resolve()));
                if (l != null)
                    return "letter: " + Kit.Clean(l.Label);
            }

            if (kinds.Contains("down") && (s = New(down, p => p.Downed)) != null)
                return "down: " + s;
            if (kinds.Contains("near"))
            {
                Pawn e = Near().FirstOrDefault(p => !near.Contains(p.thingIDNumber));
                if (e != null)
                    return "enemy near: " + e.LabelShort;
            }

            if (kinds.Contains("break") && (s = New(broken, p => p.InMentalState)) != null)
                return "mental break: " + s;
            if (kinds.Contains("bleeding") && (s = New(bleeding, Bleeding)) != null)
                return "bleeding: " + s;
            if (kinds.Contains("hungry") && (s = New(hungry, Hungry)) != null)
                return "very hungry: " + s;
            if (kinds.Contains("idle") && (s = New(idle, Idle)) != null)
                return "idle: " + s;
            if (kinds.Contains("enemy") && Enemies() > enemies)
                return "new enemy in sight";
            if (kinds.Contains("fire") && Fires() > fires)
                return "fire";
            if (kinds.Contains("research") && project != null && Find.ResearchManager.GetProject()?.defName != project)
                return "research finished: " + project;
            if (kinds.Contains("built") && !Kit.OwnMaps().Any(m => m.listerThings.ThingsInGroup(ThingRequestGroup.Blueprint).Concat(m.listerThings.ThingsInGroup(ThingRequestGroup.BuildingFrame)).Any(b => b.Faction == Faction.OfPlayer)))
                return "everything ordered is built";
            if (kinds.Contains("healthy") && !People.Any(p => p.health.HasHediffsNeedingTend() || p.health.hediffSet.hediffs.Any(h => h.Visible && h.TryGetComp<HediffComp_Immunizable>()is HediffComp_Immunizable c && !c.FullyImmune)))
                return "nobody needs care";
            return null;
        }

        [Command("wait", "wait while the player plays, without touching the clock {until: any of threat death down near break bleeding hungry fire enemy letter built idle research healthy, find?: words in the letter, seconds?: 1-50, default 40}; tick takes the same until", "Read")]
        public static object Wait(Args a)
        {
            if (!Has(a, "until"))
                throw new ArgumentException("missing until");
            var w = new Watch(a, false);
            int s = Mathf.Clamp(Int(a, "seconds", 40), 1, 50);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Game g = Current.Game;
            return new Later(() =>
            {
                if (Current.Game != g || Current.ProgramState != ProgramState.Playing)
                    return new Row
                    {
                        ["happened"] = "the game changed"
                    };
                string why = w.Check();
                return why != null ? new Row
                {
                    ["happened"] = why
                }

                : clock.Elapsed.TotalSeconds >= s ? new Row
                {
                    ["happened"] = null,
                    ["note"] = "nothing yet"
                }

                : null;
            }, s + 5)
            {
                Park = true
            };
        }
    }
}
