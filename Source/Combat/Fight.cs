using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // Follows a fight from the first enemy in sight to the last, so it can be looked back on.
    public static class Fight
    {
        sealed class Mine
        {
            public Pawn P;
            public float Dealt, Taken, Shots, Kills, DealtEnd, TakenEnd, ShotsEnd, KillsEnd;
            public bool WasDown, Down, Dead;
            public string Weapon;
            public bool Ranged;
        }

        sealed class Foe
        {
            public string Kind;
            public IntVec3 First, Last;
            public string End;
        }

        sealed class Record
        {
            public Map Map;
            public int Start, End = -1, Calm = -1;
            public string Label;
            public bool Letter;
            public readonly Dictionary<Pawn, Mine> Yours = new Dictionary<Pawn, Mine>();
            public readonly Dictionary<Pawn, Foe> Foes = new Dictionary<Pawn, Foe>();
            public Dictionary<Thing, (string def, IntVec3 at)> Buildings;
            public readonly List<string> Told = new List<string>();
        }

        static Record now, last;
        static int threats = -1;
        public static void Forget()
        {
            now = last = null;
            threats = -1;
            Replays.Forget();
        }

        // Someone who still wants to fight: not down, not asleep, not running away.
        public static bool Active(Pawn p) => !Kit.Mine(p) && !p.Dead && !p.Downed && p.HostileTo(Faction.OfPlayer) && Kit.Seen(p) && GenHostility.IsActiveThreatToPlayer(p) && !Leaving(p);
        /// <summary>The enemies who still want to fight, from the game's own short list of hostile targets instead of everyone on the map.</summary>
        public static List<Pawn> Foes(Map m)
        {
            var l = new List<Pawn>();
            foreach (IAttackTarget t in m.attackTargetsCache.TargetsHostileToColony)
                if (t.Thing is Pawn p && p.Spawned && Active(p))
                    l.Add(p);
            l.Sort((a, b) => a.thingIDNumber.CompareTo(b.thingIDNumber));
            return l;
        }

        public static bool Leaving(Pawn p) => p.MentalStateDef == MentalStateDefOf.PanicFlee || p.GetLord()?.CurLordToil is LordToil t && (t is LordToil_PanicFlee || t is LordToil_ExitMap);

        // Every two seconds.
        public static void Watch()
        {
            try
            {
                int tick = Find.TickManager.TicksGame;
                if (now != null && !Find.Maps.Contains(now.Map))
                {
                    now = null;
                    Replays.End(false, null);
                }

                bool letter = threats >= 0 && Events.Threats != threats;
                if (now == null)
                {
                    foreach (Map m in Find.Maps)
                    {
                        if (!m.mapPawns.AnyColonistSpawned)
                            continue;
                        if (Foes(m).Count == 0)
                            continue;
                        now = new Record { Map = m, Start = tick, Buildings = m.listerBuildings.allBuildingsColonist.ToDictionary(b => (Thing)b, b => (b.def.label, b.Position)) };
                        Replays.Begin(m, tick);
                        break;
                    }
                }

                if (now == null)
                {
                    if (threats < 0)
                        threats = Events.Threats;
                    return;
                }

                if (letter)
                {
                    now.Letter = true;
                    now.Label = Events.LastThreat;
                }

                threats = Events.Threats;
                Follow(now, tick);
            }
            catch (Exception e)
            {
                now = null;
                Note.Once("[Colony Link] " + e, 9911828);
            }
        }

        static void Follow(Record r, int tick)
        {
            List<Pawn> active = Foes(r.Map);
            var fighting = new HashSet<Pawn>(active);
            foreach (Pawn p in active)
                if (!r.Foes.ContainsKey(p))
                    r.Foes[p] = new Foe { Kind = p.kindDef.label, First = p.Position, Last = p.Position };
            foreach (var f in r.Foes)
            {
                Pawn p = f.Key;
                if (p.Spawned && f.Value.End != "killed")
                    f.Value.Last = p.Position;
                f.Value.End = p.Dead ? "killed" : p.IsPrisonerOfColony || p.Downed && p.MapHeld != null ? "down or captured" : p.MapHeld == null ? "got away" : Leaving(p) ? "running away" : fighting.Contains(p) ? "still fighting" : "no longer fighting";
                if (p.Dead && p.Corpse != null && p.Corpse.Spawned)
                    f.Value.Last = p.Corpse.Position;
            }

            foreach (Pawn p in r.Map.mapPawns.FreeColonistsSpawned.Concat(r.Map.mapPawns.SlavesOfColonySpawned).ToList())
                if (!r.Yours.ContainsKey(p))
                    r.Yours[p] = new Mine { P = p, Dealt = Rec(p, RecordDefOf.DamageDealt), Taken = Rec(p, RecordDefOf.DamageTaken), Shots = Rec(p, RecordDefOf.ShotsFired), Kills = Rec(p, RecordDefOf.Kills), WasDown = p.Downed };
            foreach (Mine m in r.Yours.Values)
            {
                Pawn p = m.P;
                if (m.Dead)
                    continue;
                m.DealtEnd = Rec(p, RecordDefOf.DamageDealt);
                m.TakenEnd = Rec(p, RecordDefOf.DamageTaken);
                m.ShotsEnd = Rec(p, RecordDefOf.ShotsFired);
                m.KillsEnd = Rec(p, RecordDefOf.Kills);
                if (!p.Dead && p.equipment?.Primary is ThingWithComps w)
                {
                    m.Weapon = w.LabelNoCount;
                    m.Ranged = w.def.IsRangedWeapon;
                }

                bool fell = p.Dead || p.Downed && !m.WasDown && !m.Down;
                if (fell)
                {
                    IntVec3 at = p.PositionHeld;
                    Pawn near = active.Where(f => f.Spawned).OrderBy(f => f.Position.DistanceToSquared(at)).FirstOrDefault();
                    float d = near == null ? 999f : near.Position.DistanceTo(at);
                    int friends = r.Yours.Values.Count(o => o != m && o.P.Spawned && !o.P.Downed && o.P.Position.DistanceTo(at) <= 12f);
                    r.Told.Add(Lookout.Hours(tick - r.Start) + " in: " + p.LabelShort + (p.Dead ? " died" : " went down") + " at " + Kit.At(at) + (near == null ? "" : ", nearest enemy a " + near.kindDef.label + " " + Mathf.RoundToInt(d) + " tiles away") + (friends == 0 ? ", with none of yours within 12 tiles" : ""));
                }

                m.Down |= p.Downed && !m.WasDown;
                m.Dead = p.Dead;
            }

            if (active.Count > 0)
            {
                r.Calm = -1;
                return;
            }

            if (r.Calm < 0)
                r.Calm = tick;
            if (tick - r.Calm < 1250 && tick >= r.Calm)
                return;
            r.End = r.Calm;
            now = null;
            bool hurt = r.Yours.Values.Any(m => m.Down || m.Dead || m.TakenEnd - m.Taken > 5f);
            bool matters = hurt || r.Letter || r.Foes.Count >= 4;
            Replays.End(matters, r.Label);
            if (!matters)
                return;
            last = r;
            string dead = string.Join(", ", r.Yours.Values.Where(m => m.Dead).Select(m => m.P.LabelShort)), down = string.Join(", ", r.Yours.Values.Where(m => m.Down && !m.Dead).Select(m => m.P.LabelShort));
            string text = "Fight" + (r.Label == null ? "" : " (" + r.Label + ")") + " against " + Kinds(r) + ": " + Ends(r) + (dead == "" ? "; nobody of yours died" : "; you lost " + dead) + (down == "" ? "" : "; went down: " + down) + ".";
            Memory.Log(text);
            Lookout.Happened("fight " + r.Start, 8, false, "The fight is over. " + text + " raid-review and raid-replay have the details, and the player can watch it with Replay under Colony.");
        }

        static float Rec(Pawn p, RecordDef d) => p.records?.GetValue(d) ?? 0f;
        static string Kinds(Record r) => string.Join(", ", r.Foes.Values.GroupBy(f => f.Kind).OrderByDescending(g => g.Count()).Take(8).Select(g => g.Count() + " " + g.Key));
        static string Ends(Record r) => string.Join(", ", r.Foes.Values.GroupBy(f => f.End).OrderByDescending(g => g.Count()).Select(g => g.Count() + " " + g.Key));

        [Command("raid-review", "look back on the last fight, or the one going on: how each enemy ended and where, who of yours did what, who fell where and how, what was destroyed, and what stands out; forgotten when the game closes", "Read")]
        public static object Review(Args a)
        {
            Record r = now != null && (now.Letter || last == null) ? now : last ?? throw new InvalidOperationException("no fight since the game was loaded; memory has older ones");
            var hints = new List<object>();
            foreach (Mine m in r.Yours.Values.Where(m => m.Ranged && !m.WasDown))
                if (m.ShotsEnd - m.Shots < 1f)
                    hints.Add(m.P.LabelShort + " has a " + m.Weapon + " and never fired");
            foreach (Mine m in r.Yours.Values.Where(m => m.ShotsEnd - m.Shots >= 15f && (m.DealtEnd - m.Dealt) / (m.ShotsEnd - m.Shots) < 1f))
                hints.Add(m.P.LabelShort + " did very little damage for " + Mathf.RoundToInt(m.ShotsEnd - m.Shots) + " shots: too far away, bad light or weather, or too little skill");
            if (r.Told.Any(t => t.Contains("with none of yours")))
                hints.Add("someone fell alone, away from the others");
            var fell = r.Foes.Values.Where(f => f.End == "killed" || f.End == "down or captured").Select(f => new IntVec3(f.Last.x / 12, 0, f.Last.z / 12)).GroupBy(c => c).OrderByDescending(g => g.Count()).Take(5).Select(g => (object)(g.Count() + " around " + (g.Key.x * 12 + 6) + "," + (g.Key.z * 12 + 6))).ToList();
            var gone = r.Buildings.Where(b => b.Key.Destroyed).GroupBy(b => b.Value.def).OrderByDescending(g => g.Count()).Take(20).ToDictionary(g => g.Key, g => (object)(g.Count() + " at " + string.Join(" ", g.Take(5).Select(b => Kit.At(b.Value.at)))));
            return new Row
            {
                ["what"] = r.Label,
                ["going"] = r.End < 0 ? (object)true : null,
                ["lasted"] = Lookout.Hours((r.End < 0 ? Find.TickManager.TicksGame : r.End) - r.Start),
                ["ended"] = r.End < 0 ? null : Kit.Clock(Find.TickManager.TicksGame - r.End) + " ago",
                ["enemies"] = Kinds(r),
                ["howTheyEnded"] = Ends(r),
                ["firstSeenAround"] = r.Foes.Count == 0 ? null : Kit.At(new IntVec3((int)r.Foes.Values.Average(f => f.First.x), 0, (int)r.Foes.Values.Average(f => f.First.z))),
                ["fell"] = fell,
                ["yours"] = Kit.Table(new[] { "name", "weapon", "shots", "damageDone", "damageTaken", "kills", "end" }, r.Yours.Values.OrderByDescending(m => m.DealtEnd - m.Dealt).Select(m => new object[] { m.P.LabelShort, m.Weapon, Mathf.RoundToInt(m.ShotsEnd - m.Shots), Mathf.RoundToInt(m.DealtEnd - m.Dealt), Mathf.RoundToInt(m.TakenEnd - m.Taken), Mathf.RoundToInt(m.KillsEnd - m.Kills), m.Dead ? "died" : m.Down ? "went down" : m.TakenEnd - m.Taken > 1f ? "hurt" : "fine" })),
                ["yourLosses"] = r.Told.Cast<object>().ToList(),
                ["buildingsGone"] = gone.Count == 0 ? null : gone,
                ["standsOut"] = hints.Take(12).ToList(),
                ["note"] = "Turrets and traps are not in damageDone. buildingsGone also counts what your own people took down meanwhile."
            };
        }
    }
}
