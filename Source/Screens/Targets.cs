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

    public static partial class Screens
    {
        // ---- targets: the game's own click code runs, only the mouse position is replaced ----
        static LocalTargetInfo? forced;
        static GlobalTargetInfo? forcedWorld;
        static bool OnTarget(ref LocalTargetInfo __result)
        {
            if (forced == null)
                return true;
            taken = true;
            __result = forced.Value;
            return false;
        }

        static bool OnWorldTarget(ref GlobalTargetInfo __result)
        {
            if (forcedWorld == null)
                return true;
            taken = true;
            __result = forcedWorld.Value;
            return false;
        }

        static void Click(Action run)
        {
            Event was = Event.current;
            taken = false;
            try
            {
                Event.current = new Event
                {
                    type = EventType.MouseDown,
                    button = 0
                };
                run();
            }
            finally
            {
                Event.current = was;
                forced = null;
                forcedWorld = null;
            }

            if (!taken)
                throw new InvalidOperationException("the game stopped waiting for a target; press the button again");
        }

        [Command("target", "give the target the game is waiting for {id? or x,z}; used after gizmo", "Act")]
        public static object Target(Args a)
        {
            NeedHooks();
            Targeter t = Find.Targeter;
            if (!t.IsTargeting)
                throw new InvalidOperationException(Find.WorldTargeter.IsTargeting || Find.TilePicker.Active ? "the game waits for a place on the world; use world-target" : "the game is not waiting for a target");
            Map map = CurrentMap();
            LocalTargetInfo info = Has(a, "id") ? new LocalTargetInfo(Kit.Get(Text(a, "id"))) : new LocalTargetInfo(Kit.Cell(a, map));
            Coop.Check(info.Thing);
            if (info.Thing == null && info.Cell.Fogged(map))
                throw new ArgumentException("you cannot see that cell");
            var tp = t.targetingSource?.targetParams ?? (TargetingParameters)typeof(Targeter).GetField("targetParams", Any).GetValue(t);
            if (tp != null && !tp.CanTarget(info.ToTargetInfo(map), t.targetingSource))
                throw new ArgumentException("the game does not accept that target");
            if (t.targetingSource != null && !t.targetingSource.IsMeleeAttack && !(info.Thing is Pawn) && !t.targetingSource.CanHitTarget(info))
                throw new ArgumentException("out of range or no clear line");
            if (t.targetingSource != null && !t.targetingSource.ValidateTarget(info, true))
                throw new ArgumentException("the game does not accept that target; see events for the reason");
            forced = info;
            Click(t.ProcessInputEvents);
            return After();
        }

        [Command("world-target", "give the place on the world the game is waiting for {tile, object?: world object id}; used for shuttles, pods, gravship and settling", "Act")]
        public static object WorldTarget(Args a)
        {
            GlobalTargetInfo info;
            if (Has(a, "object"))
            {
                int id = Int(a, "object");
                info = new GlobalTargetInfo(Find.WorldObjects.AllWorldObjects.FirstOrDefault(o => o.ID == id) ?? throw new ArgumentException("no world object " + id));
            }
            else
                info = new GlobalTargetInfo(WorldCommands.Tile(a));
            TilePicker p = Find.TilePicker;
            if (p.Active)
            {
                object F(string n) => typeof(TilePicker).GetField(n, Any).GetValue(p);
                if (F("validator")is Func<PlanetTile, bool> v && !v(info.Tile))
                    throw new ArgumentException("the game does not accept that tile; see events for the reason");
                var chosen = (Action<PlanetTile>)F("tileChosen");
                typeof(TilePicker).GetMethod("StopTargetingInt", Any).Invoke(p, null);
                chosen?.Invoke(info.Tile);
                return After();
            }

            if (!Find.WorldTargeter.IsTargeting)
                throw new InvalidOperationException("the game is not waiting for a place on the world");
            NeedHooks();
            forcedWorld = info;
            Click(Find.WorldTargeter.ProcessInputEvents);
            return After(new Row { ["accepted"] = !Find.WorldTargeter.IsTargeting });
        }
    }
}
