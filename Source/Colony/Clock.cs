using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    public static class Clock
    {
        sealed class Run
        {
            public int Start, End;
            public Watch Watch;
            public string Why;
            public Game Game;
        }

        static Run run;
        static int frame;
        public static void Forget() => run = null;
        public static void EveryFrame()
        {
            try
            {
                if (run == null)
                {
                    if (++frame % 15 == 0)
                        Events.Watch();
                    return;
                } // four times a second is enough while nobody waits

                Events.Watch();
                if (Current.ProgramState != ProgramState.Playing || Current.Game != run.Game)
                {
                    run = null;
                    return;
                }

                TickManager t = Find.TickManager;
                string why = run.Why ?? (t.TicksGame >= run.End ? "time is up" : run.Watch.Check()) ?? (Find.WindowStack.WindowsForcePause ? "a window needs an answer" : t.CurTimeSpeed == TimeSpeed.Paused ? "paused by the player or the game" : null);
                if (why == null)
                    return;
                run.Why = why;
                if (why != "paused by the player or the game")
                    t.Pause();
            }
            catch (Exception e)
            {
                run = null;
                Note.Once("[Colony Link] " + e, 9911823);
            }
        }

        // Runs after every single game tick, so a run ends exactly on time even at full speed.
        public static void AfterTick()
        {
            Replays.AfterTick();
            Run r = run;
            if (r == null || r.Why != null || Current.Game != r.Game)
                return;
            TickManager t = Find.TickManager;
            string why;
            try
            {
                Events.Watch();
                why = t.TicksGame >= r.End ? "time is up" : r.Watch.Check();
            }
            catch (Exception e)
            {
                Note.Once("[Colony Link] " + e, 9911825);
                why = null;
            }

            if (why == null)
                return;
            r.Why = why;
            t.Pause();
        }

        [Command("status", "what the game is doing now; works everywhere, also while loading", "Read", Menu = true)]
        public static object Status(Args a)
        {
            var r = new Row
            {
                ["mod"] = LinkMod.Version,
                ["testing"] = TestTools.On ? (object)true : null,
                ["practice"] = Practice.On ? (object)true : null,
                ["lookOnly"] = LinkMod.Settings.readOnly ? (object)true : null,
                ["multiplayer"] = Coop.On ? "orders go to all players; yours are only your own faction, never the colony of another player. Time, windows, trade, caravans and what the mod does by itself are left to the player" : null,
                ["loading"] = LongEventHandler.AnyEventNowOrWaiting ? (object)true : null
            };
            if (Current.ProgramState != ProgramState.Playing)
            {
                r["screen"] = Current.ProgramState == ProgramState.Entry ? "main menu" : "making a map";
                if (Current.ProgramState == ProgramState.Entry)
                    r["windows"] = Find.WindowStack.Windows.Where(w => !(w is ImmediateWindow) && !(w is ChatWindow)).Select(w => (object)w.GetType().Name).ToList();
                return r;
            }

            foreach (var p in Now())
                r[p.Key] = p.Value;
            return r;
        }

        public static Row Now()
        {
            TickManager t = Find.TickManager;
            Map m = Find.CurrentMap;
            var r = new Row
            {
                ["tick"] = t.TicksGame,
                ["speed"] = t.Paused ? "paused" : t.CurTimeSpeed.ToString()
            };
            if (m != null)
            {
                r["colony"] = m.Parent?.Label;
                r["map"] = m.Size.x + "x" + m.Size.z;
                r["date"] = GenDate.DateFullStringAt(GenTicks.TicksAbs, Find.WorldGrid.LongLatOf(m.Tile));
                r["hour"] = GenLocalDate.HourOfDay(m);
                r["season"] = GenLocalDate.Season(m).Label();
                r["weather"] = m.weatherManager.CurWeatherPerceived.label;
                r["outdoorC"] = m.mapTemperature.OutdoorTemp;
                r["danger"] = m.dangerWatcher.DangerRating.ToString();
                var c = m.gameConditionManager.ActiveConditions.Where(x => !x.HiddenByOtherCondition(m)).Select(x => (object)(x.LabelCap + (x.Permanent ? "" : " " + Kit.Clock(x.TicksLeft)))).ToList();
                if (c.Count > 0)
                    r["conditions"] = c;
                if (Find.Maps.Count > 1)
                    r["maps"] = Find.Maps.Select(x => (object)(x.uniqueID + " " + x.Parent?.Label)).ToList();
            }

            if (Find.World.renderer.wantedMode != WorldRenderMode.None)
                r["view"] = "world";
            Screens.After(r);
            return r;
        }

        [Command("pause", "pause the game", "Act", Always = true)]
        public static object Pause(Args a)
        {
            Find.TickManager.Pause();
            return new Row
            {
                ["tick"] = Find.TickManager.TicksGame
            };
        }

        static TimeSpeed Speed(Args a, int fallback) => Int(a, "speed", fallback) switch
        {
            1 => TimeSpeed.Normal,
            2 => TimeSpeed.Fast,
            3 => TimeSpeed.Superfast,
            _ => throw new ArgumentException("speed is 1, 2 or 3")};
        [Command("play", "let the game run {speed?: 1-3}; it keeps running until someone pauses it, so tick is usually safer", "Act", Always = true)]
        public static object Play(Args a)
        {
            if (Find.WindowStack.WindowsForcePause)
                throw new InvalidOperationException("a window needs an answer first");
            Find.TickManager.CurTimeSpeed = Speed(a, 1);
            return new Row
            {
                ["speed"] = Find.TickManager.CurTimeSpeed.ToString()
            };
        }

        [Command("tick", "run the game for a while, then pause {hours? or ticks?: 2500 ticks = 1 hour, speed?: 1-3, default 3, until?: also stop for any of break bleeding hungry fire enemy letter built idle research healthy, find?: words in the letter, threat?: false stops only for until}; threats, deaths, people going down and enemies coming near always stop it otherwise", "Act", Always = true)]
        public static object Tick(Args a)
        {
            if (Find.WindowStack.WindowsForcePause)
                throw new InvalidOperationException("a window needs an answer first");
            int n = Has(a, "hours") ? (int)(Kit.Num(a["hours"]) * 2500) : Int(a, "ticks", 2500);
            if (n < 1 || n > 180000)
                throw new ArgumentException("at most 3 days at once");
            TickManager t = Find.TickManager;
            var real = System.Diagnostics.Stopwatch.StartNew();
            var mine = run = new Run
            {
                Start = t.TicksGame,
                End = t.TicksGame + n,
                Watch = new Watch(a, Bool(a, "threat") ?? true),
                Game = Current.Game
            };
            t.CurTimeSpeed = Speed(a, 3);
            return new Later(() =>
            {
                if (run != mine)
                    return new Row
                    {
                        ["stopped"] = "the game changed"
                    };
                if (mine.Why == null)
                {
                    if (real.Elapsed.TotalSeconds < 85)
                        return null;
                    t.Pause();
                    mine.Why = "85 seconds passed; run tick again for the rest";
                }

                run = null;
                var r = Now();
                r["ran"] = t.TicksGame - mine.Start;
                r["stopped"] = mine.Why;
                return r;
            }, 95, () =>
            {
                run = null;
                Find.TickManager.Pause();
            });
        }

        [Command("look-at", "move the camera {id? or x,z, zoom?: 11 close - 60 far, tile?: world tile}", "Act", Always = true)]
        public static object LookAt(Args a)
        {
            if (Has(a, "tile"))
            {
                CameraJumper.TryJump(WorldCommands.Tile(a));
                return null;
            }

            Map m = CurrentMap();
            Thing t = Has(a, "id") ? Kit.Get(Text(a, "id")) : null;
            if (t?.MapHeld != null && t.MapHeld != m)
            {
                Current.Game.CurrentMap = t.MapHeld;
                m = t.MapHeld;
            }

            CameraJumper.TryHideWorld();
            IntVec3 c = t?.PositionHeld ?? Kit.Cell(a, m);
            if (Has(a, "zoom"))
                Find.CameraDriver.SetRootPosAndSize(c.ToVector3Shifted(), Mathf.Clamp(Int(a, "zoom"), 11, 60));
            else
                Find.CameraDriver.JumpToCurrentMapLoc(c);
            if (t != null && t.Spawned)
            {
                Find.Selector.ClearSelection();
                Find.Selector.Select(t, false);
            }

            return null;
        }

        [Command("map-switch", "look at another of your maps {map: number from status}", "Act", Always = true)]
        public static object Switch(Args a)
        {
            int id = Int(a, "map");
            Map m = Find.Maps.FirstOrDefault(x => x.uniqueID == id) ?? throw new ArgumentException("maps: " + string.Join(", ", Find.Maps.Select(x => x.uniqueID + " " + x.Parent?.Label)));
            Current.Game.CurrentMap = m;
            CameraJumper.TryHideWorld();
            return Now();
        }

        [Command("selected", "what the player has selected or is pointing the camera at", "Read")]
        public static object Selected(Args a)
        {
            CellRect v = Find.CameraDriver.CurrentViewRect;
            return new Row
            {
                ["selected"] = Find.Selector.SelectedObjects.Select(o => (object)(o is Thing t ? t.ThingID + " " + t.LabelShort + " " + Kit.At(t) : o is Zone z ? "zone " + z.label : o.ToString())).ToList(),
                ["view"] = v.minX + "," + v.minZ + " to " + v.maxX + "," + v.maxZ
            };
        }
    }
}
