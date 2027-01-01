using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    public static class StockCommands
    {
        [Command("stock", "short list of what you own on this map {worn?: list clothes and weapons at or under this percent, default 55, category?: e.g. Apparel}: totals by kind, clothes and weapons, worn-out ones, food about to spoil", "Read")]
        public static object Stock(IDictionary<string, object> args)
        {
            Map map = CurrentMap();
            int worn = Int(args, "worn", 55);
            string category = Text(args, "category");
            ThingCategoryDef cat = category == null ? null : DefDatabase<ThingCategoryDef>.GetNamedSilentFail(category) ?? throw new ArgumentException("no category " + category);
            List<Thing> items = map.listerThings.ThingsInGroup(ThingRequestGroup.HaulableEver).Where(t => t.def.category == ThingCategory.Item && !(t is Corpse) && !(t is MinifiedThing) && !t.Position.Fogged(map) && (t.Faction == null || t.Faction == Faction.OfPlayer) && t.IsInAnyStorage()).Where(t => cat == null || t.def.IsWithinCategory(cat)).ToList();
            bool Gear(Thing t) => t.def.IsApparel || t.def.IsWeapon && !t.def.IsStuff && t.def.stackLimit == 1;
            int Percent(Thing t) => t.def.useHitPoints ? (int)Math.Round(100f * t.HitPoints / t.MaxHitPoints) : 100;
            return new Dictionary<string, object>
            {
                ["totals"] = items.Where(t => !Gear(t)).GroupBy(t => t.def.defName).OrderByDescending(g => g.Sum(t => t.stackCount)).ToDictionary(g => g.Key, g => (object)g.Sum(t => t.stackCount)),
                ["gear"] = items.Where(t => Gear(t) && Percent(t) > worn).GroupBy(t => t.LabelCapNoCount).OrderBy(g => g.Key).ToDictionary(g => g.Key, g => (object)g.Count()),
                ["wornOut"] = items.Where(t => Gear(t) && Percent(t) <= worn).Select(t => (object)(t.LabelCapNoCount + " (" + t.ThingID + ")")).ToList(),
                ["spoilsWithin2Days"] = items.Select(t => new { t, rot = t.TryGetComp<CompRottable>() }).Where(r => r.rot != null && r.rot.Stage == RotStage.Fresh && r.rot.TicksUntilRotAtCurrentTemp < 120000).GroupBy(r => r.t.def.defName).ToDictionary(g => g.Key, g => (object)g.Sum(r => r.t.stackCount))
            };
        }
    }
}
