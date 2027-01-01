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

    public static partial class MapCommands
    {
        static bool InGroup(Thing t, string g)
        {
            switch (g)
            {
                case "items":
                    return t.def.category == ThingCategory.Item;
                case "buildings":
                    return t is Building && !(t.def.building.isNaturalRock);
                case "mine":
                    return t is Building && t.Faction == Faction.OfPlayer;
                case "plants":
                    return t is Plant;
                case "trees":
                    return t.def.plant?.IsTree == true;
                case "ore":
                    return t.def.building?.isResourceRock == true;
                case "weapons":
                    return t.def.IsWeapon;
                case "apparel":
                    return t is Apparel;
                case "food":
                    return t.def.IsNutritionGivingIngestible && t.def.category == ThingCategory.Item;
                case "medicine":
                    return t.def.IsMedicine;
                case "corpses":
                    return t is Corpse;
                case "chunks":
                    return t.def.thingCategories?.Contains(ThingCategoryDefOf.StoneChunks) == true || t.def.thingCategories?.Contains(ThingCategoryDefOf.Chunks) == true;
                case "planned":
                    return t is Blueprint || t is Frame;
                case "beds":
                    return t is Building_Bed;
                case "storage":
                    return t is Building_Storage;
                case "benches":
                    return t is Building && (t is IBillGiver || t is Building_ResearchBench);
                case "doors":
                    return t is Building_Door;
                case "filth":
                    return t is Filth;
                default:
                    throw new ArgumentException("group is one of: items buildings mine plants trees ore weapons apparel food medicine corpses chunks planned beds storage benches doors filth");
            }
        }

        [Command("things", "find things on the map {group?: items|buildings|mine|plants|trees|ore|weapons|apparel|food|medicine|corpses|chunks|planned|beds|storage|benches|doors|filth, find?: part of the name, x,z,x2,z2?: only there, forbidden?: true|false, count?: true only totals, near?: {x,z} nearest first, limit?: default 60}", "Read")]
        public static object Things(Args a)
        {
            Map m = CurrentMap();
            string find = Text(a, "find"), g = Text(a, "group");
            if (find == null && g == null && !Kit.HasCells(a))
                throw new ArgumentException("give group, find or an area");
            bool? forb = Bool(a, "forbidden");
            HashSet<IntVec3> area = Kit.HasCells(a) ? new HashSet<IntVec3>(Kit.Cells(a, m)) : null;
            IEnumerable<Thing> src = area != null && area.Count < 4000 ? area.SelectMany(c => c.GetThingList(m)).Distinct() : Source(m, g);
            var kinds = new Dictionary<ThingDef, bool>();
            var l = src.Where(t => !(t is Pawn) && t.def.category != ThingCategory.Mote && t.def.category != ThingCategory.Projectile && (area == null || area.Contains(t.Position)) && (g == null ? !(t is Filth) : InGroup(t, g)) && Kit.Seen(t) && Kit.Known(t.def) && Named(t, find, kinds) && (forb == null || t.IsForbidden(Faction.OfPlayer) == forb)).ToList();
            if (Bool(a, "count") == true || l.Count > 400 && !Has(a, "limit") && !Has(a, "near"))
                return new Row
                {
                    ["total"] = l.Count,
                    ["byKind"] = l.GroupBy(t => t.def.defName).OrderByDescending(x => x.Sum(t => t.stackCount)).Take(60).ToDictionary(x => x.Key, x => (object)x.Sum(t => t.stackCount))
                };
            IntVec3 from = Has(a, "near") ? Kit.Cell((Args)a["near"], m) : IntVec3.Invalid;
            if (from.IsValid)
                l = l.OrderBy(t => t.Position.DistanceToSquared(from)).ToList();
            return Kit.Table(new[] { "id", "name", "at", "hp%", "note" }, l.Select(t => new object[] { t.ThingID, t.LabelCap.StripTags(), Kit.At(t), t.def.useHitPoints && t.HitPoints < t.MaxHitPoints ? (object)Kit.Pct((float)t.HitPoints / t.MaxHitPoints) : null, Note(t) }), Mathf.Clamp(Int(a, "limit", 60), 1, 500));
        }

        static string Note(Thing t)
        {
            var s = new List<string>();
            if (t.def.EverHaulable && t.IsForbidden(Faction.OfPlayer))
                s.Add("forbidden");
            if (t is Plant p && t.def.plant.Harvestable)
                s.Add("grown " + Kit.Pct(p.Growth) + "%");
            if (t is Building b && b.Faction != Faction.OfPlayer && b.Faction != null)
                s.Add(b.Faction.Name);
            var pw = t.TryGetComp<CompPowerTrader>();
            if (pw != null && !pw.PowerOn)
                s.Add("no power");
            var br = t.TryGetComp<CompBreakdownable>();
            if (br?.BrokenDown == true)
                s.Add("broken down");
            if (t is Building_Bed bed)
            {
                if (bed.ForPrisoners)
                    s.Add("prison");
                if (bed.Medical)
                    s.Add("medical");
                s.Add(bed.OwnersForReading.Count == 0 ? "free" : string.Join(" ", bed.OwnersForReading.Select(o => o.LabelShort)));
            }

            if (t is Frame f)
                s.Add("done " + Kit.Pct(f.PercentComplete) + "%");
            return string.Join(", ", s);
        }

        [Command("thing", "things in full: what the panel says, stats that matter, contents {id or ids, stats?: true for the whole info card}", "Read")]
        public static object One(Args a) => Kit.GetMany(Kit.Names(a).Take(30).ToList()).Select(t =>
        {
            var r = new Row
            {
                ["id"] = t.ThingID,
                ["name"] = t.LabelCap.StripTags(),
                ["def"] = t.def.defName,
                ["at"] = Kit.At(t),
                ["size"] = t.def.size.x * t.def.size.z > 1 ? t.def.size.x + "x" + t.def.size.z + " rot " + t.Rotation.AsInt : null,
                ["hp"] = t.def.useHitPoints ? t.HitPoints + "/" + t.MaxHitPoints : null,
                ["owner"] = t.Faction?.Name,
                ["made of"] = t.Stuff?.label,
                ["value"] = t.MarketValue,
                ["note"] = Note(t)
            };
            if (Kit.Mine(t) || !(t is Pawn))
                r["panel"] = Kit.Try(() => Kit.Clean(t.GetInspectString()));
            if (t is IThingHolder h && (Kit.Mine(t) || t is Corpse))
                r["holds"] = Kit.Try(() => h.GetDirectlyHeldThings()?.Select(x => (object)(x.ThingID + " " + x.LabelCap.StripTags())).ToList());
            if (t is ISlotGroupParent sg)
                r["stored"] = Kit.Try(() => sg.GetSlotGroup().HeldThings.GroupBy(x => x.LabelCapNoCount.StripTags()).Select(x => (object)(x.Sum(y => y.stackCount) + " " + x.Key)).ToList());
            if (Bool(a, "stats") == true)
                r["stats"] = Kit.Try(() => t.def.SpecialDisplayStats(StatRequest.For(t)).Concat(DefDatabase<StatDef>.AllDefs.Where(s => s.Worker.ShouldShowFor(StatRequest.For(t)) && !s.alwaysHide).Select(s => new StatDrawEntry(s.category, s, t.GetStatValue(s), StatRequest.For(t)))).GroupBy(e => e.LabelCap).ToDictionary(e => e.Key, e => (object)Kit.Clean(e.First().ValueString)));
            return (object)r;
        }).ToList();
    }
}
