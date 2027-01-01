using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Verse;

namespace ColonyLink
{
    // Where everyone was during a fight, about once a second, to watch again on the map or to learn from.
    public sealed class Tape
    {
        public enum State : byte
        {
            Fine,
            Hurt,
            Down,
            Dead
        }

        public sealed class Actor
        {
            public string Name;
            public bool Mine, Ranged;
        }

        public struct Mark
        {
            public short Who, X, Z;
            public State Is;
            public bool Close; // an enemy within 3 tiles and no wall between
            public IntVec3 At => new IntVec3(X, 0, Z);
        }

        public const int Every = 60, MostFrames = 2400;
        public Map Map;
        public string Label;
        public int Start;
        public readonly List<Actor> Actors = new List<Actor>();
        public readonly List<(int Tick, List<Mark> Marks)> Frames = new List<(int, List<Mark>)>();
        readonly Dictionary<Pawn, short> index = new Dictionary<Pawn, short>();

        public void Add(int tick)
        {
            if (Frames.Count >= MostFrames)
                return;
            var l = new List<Mark>();
            var foes = Fight.Foes(Map);
            foreach (Pawn p in Map.mapPawns.AllPawnsSpawned)
            {
                bool mine = p.IsColonist || p.IsSlaveOfColony || p.IsColonyMech;
                if (!index.TryGetValue(p, out short n))
                {
                    if (!mine && !Fight.Active(p))
                        continue;
                    index[p] = n = (short)Actors.Count;
                    Actors.Add(new Actor { Name = mine ? p.LabelShort : p.kindDef.label + " " + (Actors.Count(a => !a.Mine) + 1), Mine = mine, Ranged = p.equipment?.Primary?.def.IsRangedWeapon == true });
                }

                if (!mine && !Kit.Seen(p))
                    continue;
                l.Add(new Mark { Who = n, X = (short)p.Position.x, Z = (short)p.Position.z, Is = p.Downed ? State.Down : p.health.summaryHealth.SummaryHealthPercent < 0.85f ? State.Hurt : State.Fine, Close = mine && foes.Any(f => f.Position.DistanceTo(p.Position) <= 3f && GenSight.LineOfSight(p.Position, f.Position, Map)) });
            }

            foreach (var x in index)
                if (x.Key.Dead && x.Key.Corpse is Corpse c && c.Spawned && c.Map == Map && !c.Position.Fogged(Map))
                    l.Add(new Mark { Who = x.Value, X = (short)c.Position.x, Z = (short)c.Position.z, Is = State.Dead });
            Frames.Add((tick, l));
        }

        public static string Clock(int ticks) => ticks / 3600 + ":" + (ticks / 60 % 60).ToString("00");

        /// <summary>What stands out in the movements, person by person.</summary>
        public List<object> Lessons()
        {
            var r = new List<object>();
            for (short i = 0; i < Actors.Count; i++)
            {
                Actor a = Actors[i];
                if (!a.Mine)
                    continue;
                int close = 0, alone = 0, seen = 0, firstClose = -1, hurtAt = -1;
                float nearest = 999f;
                foreach (var f in Frames)
                {
                    int at = f.Marks.FindIndex(m => m.Who == i);
                    if (at < 0 || f.Marks[at].Is >= State.Down)
                        continue;
                    IntVec3 here = f.Marks[at].At;
                    var foes = f.Marks.Where(m => !Actors[m.Who].Mine && m.Is < State.Down).Select(m => m.At.DistanceTo(here)).ToList();
                    if (hurtAt < 0 && f.Marks[at].Is == State.Hurt)
                        hurtAt = f.Tick - Start;
                    if (foes.Count == 0)
                        continue;
                    seen++;
                    float d = foes.Min();
                    nearest = Mathf.Min(nearest, d);
                    if (f.Marks[at].Close)
                    {
                        close++;
                        if (firstClose < 0)
                            firstClose = f.Tick - Start;
                    }

                    if (d <= 30f && !f.Marks.Any(m => m.Who != i && Actors[m.Who].Mine && m.Is < State.Down && m.At.DistanceTo(here) <= 8f))
                        alone++;
                }

                var s = new List<string>();
                if (a.Ranged && close >= 3)
                    s.Add("enemies within 3 tiles for " + close + " s, first at " + Clock(firstClose));
                if (alone >= 5)
                    s.Add("alone with an enemy within 30 tiles for " + alone + " s");
                if (a.Ranged && seen > 20 && nearest > 45f)
                    s.Add("never closer than " + Mathf.RoundToInt(nearest) + " tiles to an enemy, too far for most guns");
                if (hurtAt >= 0)
                    s.Add("hurt from " + Clock(hurtAt));
                if (s.Count > 0)
                    r.Add(a.Name + ": " + string.Join("; ", s));
            }

            return r;
        }
    }
}
