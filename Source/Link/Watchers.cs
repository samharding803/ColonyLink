using System;
using UnityEngine;
using Verse;

namespace ColonyLink
{
    // Everything the mod does by itself, in one list, so its cost is easy to see and to keep low.
    public static class Watchers
    {
        sealed class Watcher
        {
            public readonly string Name;
            public readonly float Seconds; // real seconds between two runs; 0: every frame
            public readonly bool Playing; // only with a colony open and nothing loading
            public readonly bool Acts; // changes the colony, so it rests in multiplayer, where the other games would not follow
            public readonly Action Run;
            public float Next;
            public Watcher(string name, float seconds, bool playing, Action run, bool acts = false)
            {
                Name = name;
                Seconds = seconds;
                Playing = playing;
                Run = run;
                Acts = acts;
            }
        }

        static readonly Watcher[] all =
        {
            new Watcher("clock", 0f, false, Clock.EveryFrame),
            new Watcher("leaving the game", 0f, false, ProgramCommands.EveryFrame),
            new Watcher("loading a practice copy", 0f, false, Practice.EveryFrame),
            new Watcher("designs", 0f, false, Designs.EveryFrame),
            new Watcher("pictures for the story", 0f, false, Story.EveryFrame),
            new Watcher("practice", 0.5f, true, Practice.Check, true),
            new Watcher("standing orders", 0.5f, true, Standing.Check, true),
            new Watcher("buttons", 0.7f, false, HelperBar.Check),
            new Watcher("battle stations", 1f, true, Stations.Check, true),
            new Watcher("restart for mods", 1f, false, ModCommands.Check),
            new Watcher("weapons", 1.5f, true, Weapons.Check, true),
            new Watcher("building designs", 1.5f, true, Designs.Check, true),
            new Watcher("trouble", 2f, false, Lookout.Check),
            new Watcher("work spread", 2f, true, Crew.Check, true),
            new Watcher("story", 3f, true, Story.Check),
            new Watcher("trade list", 5f, true, TradeList.Check, true),
            new Watcher("goals", 10f, true, Goals.Check),
            new Watcher("base plan", 15f, true, Stages.Check, true)
        };

        /// <summary>True with a colony open and nothing loading.</summary>
        public static bool Playing => Current.ProgramState == ProgramState.Playing && Current.Game != null && !LongEventHandler.AnyEventNowOrWaiting;

        // At most one of the timed ones in a frame, the one that waited longest, so they never add up to a hitch.
        public static void EveryFrame()
        {
            float now = Time.realtimeSinceStartup;
            bool playing = Playing, together = Coop.On;
            int due = -1;
            for (int i = 0; i < all.Length; i++)
            {
                Watcher w = all[i];
                if (w.Playing && !playing || w.Acts && together)
                    continue;
                if (w.Seconds == 0f)
                    Run(i);
                else if (now >= w.Next && (due < 0 || w.Next < all[due].Next))
                    due = i;
            }

            if (due < 0)
                return;
            all[due].Next = now + all[due].Seconds;
            Run(due);
        }

        // One that fails does not stop the others.
        static void Run(int i)
        {
            try
            {
                all[i].Run();
            }
            catch (Exception e)
            {
                Note.Once("[Colony Link] " + all[i].Name + ": " + e, 9911950 + i);
            }
        }
    }
}
