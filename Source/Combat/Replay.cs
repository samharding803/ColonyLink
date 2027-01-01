using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // The fights kept since the game was opened, for the replay window and for advice.
    public static class Replays
    {
        static readonly List<Tape> tapes = new List<Tape>(); // newest last
        static Tape running;
        public static void Forget()
        {
            tapes.Clear();
            running = null;
            ReplayWindow.Show = null;
        }

        public static void Begin(Map m, int tick)
        {
            running = new Tape { Map = m, Start = tick };
        }

        public static void End(bool keep, string label)
        {
            if (keep && running != null)
            {
                running.Label = label ?? "fight";
                tapes.Add(running);
                if (tapes.Count > 5)
                    tapes.RemoveAt(0);
            }

            running = null;
        }

        /// <summary>Runs after each game tick.</summary>
        public static void AfterTick()
        {
            if (running == null)
                return;
            int tick = Find.TickManager.TicksGame;
            if (tick % Tape.Every != 0)
                return;
            try
            {
                if (Find.Maps.Contains(running.Map))
                    running.Add(tick);
                else
                    running = null;
            }
            catch (Exception e)
            {
                running = null;
                Note.Once("[Colony Link] recording a fight: " + e, 9911911);
            }
        }

        public static bool Any => tapes.Count > 0;

        static Tape Get(Args a)
        {
            int n = Int(a, "fight", 1);
            if (n >= 1 && n <= tapes.Count)
                return tapes[tapes.Count - n];
            throw new ArgumentException(tapes.Count == 0 ? "no fight was recorded since the game was loaded" : "fight is 1 to " + tapes.Count + ", 1 is the last");
        }

        [Command("raid-replay", "where everyone was during a recorded fight {fight?: 1 is the last, up to 5 back, from?, to?: seconds, step?: seconds between two looks, default fits the fight, who?: only names with this}; also what stands out for each of yours. Use it with raid-review for tips", "Read")]
        public static object Read(Args a)
        {
            Tape t = Get(a);
            string who = Text(a, "who");
            int length = t.Frames.Count == 0 ? 0 : (t.Frames[t.Frames.Count - 1].Tick - t.Start) / 60, from = Mathf.Clamp(Int(a, "from", 0), 0, length), to = Mathf.Clamp(Int(a, "to", length), from, length);
            int step = Mathf.Max(1, Int(a, "step", Mathf.Max(5, (to - from) / 12)));
            step = Mathf.Max(step, (to - from) / 40);
            var looks = new Row();
            int next = from;
            foreach (var f in t.Frames)
            {
                int s = (f.Tick - t.Start) / 60;
                if (s < next || s > to)
                    continue;
                next = s + step;
                string Side(bool mine) => string.Join(", ", f.Marks.Where(m => t.Actors[m.Who].Mine == mine && Kit.Match(who, t.Actors[m.Who].Name)).Take(40).Select(m => t.Actors[m.Who].Name + " " + Kit.At(m.At) + (m.Is == Tape.State.Fine ? "" : " " + m.Is.ToString().ToLowerInvariant())));
                looks[Tape.Clock(f.Tick - t.Start)] = new Row { ["yours"] = Side(true), ["enemies"] = Side(false) };
            }

            return new Row { ["fight"] = t.Label, ["length"] = Tape.Clock(length * 60), ["standsOut"] = t.Lessons(), ["looks"] = looks, ["others"] = tapes.Count > 1 ? tapes.Count - 1 : (object)null };
        }

        [Command("raid-replay-show", "play a recorded fight on the map for the player {fight?: 1 is the last, at?: second to start from, off?: true closes it}", "Act")]
        public static object Play(Args a)
        {
            if (Bool(a, "off") == true)
            {
                ReplayWindow.Show = null;
                return null;
            }

            Tape t = Get(a);
            if (t.Map != Find.CurrentMap)
                throw new InvalidOperationException("that fight was on another map");
            ReplayWindow.Open(t, Int(a, "at", 0));
            return new Row { ["playing"] = t.Label };
        }
    }
}
