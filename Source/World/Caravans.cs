using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    public static partial class WorldCommands
    {
        // ---- caravans ----
        [Command("caravans", "your caravans on the world: people, load, food, speed, where they go", "Read")]
        public static object Caravans(Args a) => Find.WorldObjects.Caravans.Where(c => c.IsPlayerControlled).Select(c => (object)new Row { ["id"] = c.ID, ["name"] = c.Label, ["tile"] = Kit.At(c.Tile), ["people"] = c.PawnsListForReading.Select(p => (object)(p.ThingID + " " + p.LabelShort + (p.Downed ? " (down)" : ""))).ToList(), ["kg"] = c.MassUsage, ["canCarry"] = c.MassCapacity, ["foodDays"] = c.DaysWorthOfFood.Item1, ["moving"] = c.pather.Moving, ["paused"] = c.pather.Paused ? (object)true : null, ["to"] = c.pather.Moving ? Kit.At(c.pather.Destination) : null, ["arrives"] = c.pather.Moving ? Kit.Try(() => Kit.Clock(CaravanArrivalTimeEstimator.EstimatedTicksToArrive(c, true))) : null, ["about"] = Kit.Clean(c.GetInspectString()), ["items"] = CaravanInventoryUtility.AllInventoryItems(c).GroupBy(t => t.LabelCapNoCount.StripTags()).Select(g => (object)(g.Sum(t => t.stackCount) + " " + g.Key)).ToList() }).ToList();
        [Command("caravan-form", "open the Form Caravan window for this map {to: tile to travel to first, reform?: true on a map that is not your home}; then load-list, load-set and press Send", "Act")]
        public static object Form(Args a)
        {
            Map m = CurrentMap();
            bool reform = Bool(a, "reform") ?? !m.IsPlayerHome;
            if (reform)
            {
                var c = m.Parent.GetComponent<FormCaravanComp>();
                if (c == null || !c.CanFormOrReformCaravanNow)
                    throw new InvalidOperationException("the game does not allow leaving this map now; enemies may be near");
            }

            PlanetTile to = Has(a, "to") ? Tile(a, "to") : PlanetTile.Invalid;
            if (to.Valid && !Find.WorldReachability.CanReach(m.Tile, to))
                throw new ArgumentException("no way there by land");
            if (to.Valid && to == m.Tile)
                throw new ArgumentException("the caravan is there already");
            if (!to.Valid && !reform && m.Parent is Settlement)
                throw new ArgumentException("give to: the tile where the caravan goes first");
            var d = new Dialog_FormCaravan(m, reform);
            Find.WindowStack.Add(d);
            WorldRoutePlanner route = Find.WorldRoutePlanner;
            // From a settlement the game first asks for the route and hides its window meanwhile. This is what its Accept button does then.
            if (route.Active && d.choosingRoute)
            {
                Find.WindowStack.Add(d);
                d.Notify_ChoseRoute(to);
                route.Stop();
                CameraJumper.TryHideWorld();
            }
            else if (to.Valid)
                d.Notify_ChoseRoute(to);
            return Screens.LoadList(new Row());
        }

        [Command("caravan-menu", "what a caravan can do at a tile {caravan?, tile, choose?: pick one, such as Trade with, Visit, Attack, Travel here}", "Act")]
        public static object CaravanMenu(Args a)
        {
            Caravan c = Kit.Caravan(a);
            PlanetTile t = Tile(a);
            var o = FloatMenuMakerWorld.ChoicesAtFor(t, c);
            if (!Has(a, "choose"))
                return new Row
                {
                    ["menu"] = Screens.MenuRows(o)
                };
            FloatMenuOption p = Screens.PickOption(o, Text(a, "choose"));
            p.Chosen(true, null);
            return Screens.After(new Row { ["chose"] = Kit.Clean(p.Label) });
        }

        [Command("caravan-go", "send a caravan to a tile, stop it, or let it rest {caravan?, tile?, stop?: true, pause?: true|false}", "Act")]
        public static object Go(Args a)
        {
            Caravan c = Kit.Caravan(a);
            if (Bool(a, "stop") == true)
                c.pather.StopDead();
            else if (Has(a, "pause"))
                c.pather.Paused = Bool(a, "pause").Value;
            else
            {
                PlanetTile t = Tile(a);
                if (!Find.WorldReachability.CanReach(c, t))
                    throw new ArgumentException("no way there by land");
                if (!c.pather.StartPath(t, null, true))
                    throw new InvalidOperationException("the caravan cannot start; it may be too heavy or everyone may be down");
            }

            return new Row
            {
                ["moving"] = c.pather.Moving,
                ["arrives"] = c.pather.Moving ? Kit.Try(() => Kit.Clock(CaravanArrivalTimeEstimator.EstimatedTicksToArrive(c, false))) : null
            };
        }
    }
}
