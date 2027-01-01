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

    // Orders on the map, through the game's own order buttons, so the same rules apply.
    public static partial class DesignateCommands
    {
        static readonly Dictionary<string, Func<Designator>> Tools = new Dictionary<string, Func<Designator>>
        {
            ["mine"] = () => new Designator_Mine(),
            ["mine-vein"] = () => new Designator_MineVein(),
            ["haul"] = () => new Designator_Haul(),
            ["cut"] = () => new Designator_PlantsCut(),
            ["harvest"] = () => new Designator_PlantsHarvest(),
            ["chop"] = () => new Designator_PlantsHarvestWood(),
            ["extract-tree"] = () => new Designator_ExtractTree(),
            ["hunt"] = () => new Designator_Hunt(),
            ["tame"] = () => new Designator_Tame(),
            ["slaughter"] = () => new Designator_Slaughter(),
            ["release"] = () => new Designator_ReleaseAnimalToWild(),
            ["deconstruct"] = () => new Designator_Deconstruct(),
            ["deconstruct-conduit"] = () => new Designator_DeconstructConduit(),
            ["uninstall"] = () => new Designator_Uninstall(),
            ["claim"] = () => new Designator_Claim(),
            ["strip"] = () => new Designator_Strip(),
            ["open"] = () => new Designator_Open(),
            ["forbid"] = () => new Designator_Forbid(),
            ["allow"] = () => new Designator_Unforbid(),
            ["smooth-floor"] = () => new Designator_SmoothFloors(),
            ["smooth-wall"] = () => new Designator_SmoothWalls(),
            ["remove-floor"] = () => new Designator_RemoveFloor(),
            ["remove-foundation"] = () => new Designator_RemoveFoundation(),
            ["fill-in"] = () => new Designator_FillIn(),
            ["extract-skull"] = () => new Designator_ExtractSkull(),
            ["adopt"] = () => new Designator_Adopt(),
            ["eject-fuel"] = () => new Designator_EjectFuel(),
            ["cancel"] = () => new Designator_Cancel(),
        };
        static readonly System.Reflection.PropertyInfo Mark = typeof(Designator).GetProperty("Designation", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        static bool Ordered(Designator d, Thing t) => t.MapHeld is Map m && Mark?.GetValue(d) is DesignationDef mark && (mark.targetType == TargetType.Thing ? m.designationManager.DesignationOn(t, mark) : m.designationManager.DesignationAt(t.PositionHeld, mark)) != null;

        [Command("designate", "give a map order {order: mine|mine-vein|haul|cut|harvest|chop|extract-tree|hunt|tame|slaughter|release|deconstruct|deconstruct-conduit|uninstall|claim|strip|open|forbid|allow|smooth-floor|smooth-wall|remove-floor|remove-foundation|fill-in|extract-skull|adopt|eject-fuel|cancel, or the name of any other order button in the build menu, such as one a DLC or mod adds, ids?:[things], or x,z,x2?,z2? or cells/rects, or map: true for the whole map, find?: only things with this in the name (blight finds blighted plants), grown%?: only plants grown at least this much, no stumps, preview?: true only counts}; one order can cover everything, so there is no need to split it", "Act")]
        public static object Designate(Args a)
        {
            Map m = CurrentMap();
            string o = Text(a, "order") ?? throw new ArgumentException("missing order");
            if (Coop.On && !Tools.ContainsKey(o))
                throw new ArgumentException("orders in multiplayer: " + string.Join(", ", Tools.Keys));
            Designator d = Tools.TryGetValue(o, out var make) ? make() : Extra().FirstOrDefault(x => string.Equals(x.Label, o, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException("orders: " + string.Join(", ", Tools.Keys) + "; from the build menu: " + string.Join(", ", Extra().Select(x => x.Label).Distinct()));
            bool preview = Bool(a, "preview") ?? false;
            string find = Text(a, "find"), why = null;
            int n = 0, already = 0;
            float grown = Has(a, "grown%") ? (float)(Kit.Num(a["grown%"]) / 100) : 0f;
            var refused = new Dictionary<string, List<string>>();
            void Refuse(Thing t, AcceptanceReport r)
            {
                if (Ordered(d, t))
                {
                    already++;
                    return;
                }

                why = Kit.Report(r) as string ?? "not possible";
                if (!refused.TryGetValue(why, out var l))
                    refused[why] = l = new List<string>();
                l.Add(t.ThingID);
            }

            // What belongs to another player is left alone, whatever the game would allow.
            AcceptanceReport Can(Thing t) => Coop.Foreign(t) ? "belongs to another player" : d.CanDesignateThing(t);
            bool Young(Thing t) => grown > 0f && (!(t is Plant p) || p.def.plant.isStump || p.Growth < grown - 0.0001f);
            var done = new HashSet<Thing>();
            var told = new HashSet<Thing>();
            if (Bool(a, "map") == true && find == null && !preview && new[] { "deconstruct", "deconstruct-conduit", "uninstall", "slaughter", "release", "strip", "hunt", "cancel", "remove-floor", "remove-foundation" }.Contains(o))
                throw new ArgumentException("with map: true, " + o + " needs find, so it does not hit everything on the map");
            var kinds = new Dictionary<string, object>();
            void Count(string k)
            {
                n++;
                kinds[k] = kinds.TryGetValue(k, out object v) ? (int)v + 1 : 1;
            }

            if (Has(a, "ids"))
                foreach (Thing it in Kit.GetMany(Kit.Names(a)))
                {
                    // Blight is a thing of its own; the order goes to the plant that has it.
                    Thing t = it is Blight sick && sick.Plant != null ? sick.Plant : it;
                    if (!done.Add(t))
                        continue;
                    if (t.MapHeld != m)
                    {
                        Refuse(t, "on another map; use map-switch");
                        continue;
                    }

                    if (Young(t))
                    {
                        Refuse(t, "not grown enough");
                        continue;
                    }

                    var ok = Can(t);
                    if (!ok.Accepted)
                    {
                        Refuse(t, ok);
                        continue;
                    }

                    if (!preview)
                        d.DesignateThing(t);
                    Count(t.def.defName);
                }
            else
                foreach (IntVec3 c in Bool(a, "map") == true ? m.AllCells.ToList() : Kit.Cells(a, m, m.cellIndices.NumGridCells))
                {
                    // Cancel works on the whole cell, so floors and mining are cancelled along with things.
                    bool any = false;
                    if (o != "cancel" || find != null)
                        foreach (Thing t in c.GetThingList(m).ToList())
                        {
                            if (t.Position != c && t.def.size != IntVec2.One && !c.Equals(t.Position))
                            {
                                if (!t.OccupiedRect().Contains(c))
                                    continue;
                            }

                            if (done.Contains(t))
                            {
                                any = true;
                                continue;
                            }

                            if (!Kit.Seen(t) || t is Blight || find != null && !Kit.Match(find, t.def.defName, t.LabelNoCount, t is Plant ill && ill.Blighted ? "blighted" : null) || Young(t))
                                continue;
                            var can = Can(t);
                            if (!can.Accepted)
                            {
                                // Without find most things in an area are not meant, so only those already ordered are worth telling.
                                if (told.Add(t) && (find != null || Ordered(d, t)))
                                    Refuse(t, can);
                                continue;
                            }

                            if (!preview)
                                d.DesignateThing(t);
                            done.Add(t);
                            Count(t.def.defName);
                            any = true;
                        }

                    if (any || find != null || grown > 0f)
                        continue;
                    var ok = d.CanDesignateCell(c);
                    if (!ok.Accepted)
                    {
                        why = Kit.Report(ok) as string ?? why;
                        continue;
                    }

                    // Named before the order, since cancelling takes the plan away.
                    string what = c.Fogged(m) ? "unseen" : c.GetEdifice(m)?.def.defName ?? c.GetTerrain(m).defName;
                    if (o == "cancel" && !c.Fogged(m))
                    {
                        Thing plan = c.GetThingList(m).FirstOrDefault(t => (t is Blueprint || t is Frame) && t.Faction == Faction.OfPlayer);
                        if (plan != null && !done.Add(plan))
                            continue;
                        what = plan != null ? plan.def.entityDefToBuild?.defName ?? plan.def.defName : m.designationManager.AllDesignationsAt(c).FirstOrDefault()?.def.defName ?? c.GetThingList(m).Select(t => m.designationManager.DesignationOn(t)).FirstOrDefault(x => x != null)?.def.defName ?? what;
                    }

                    if (!preview)
                        d.DesignateSingleCell(c);
                    Count(what);
                }

            if (n == 0)
                throw new ArgumentException((already > 0 ? already + " there have that order already; nothing else" : "nothing") + " there can get that order" + (why == null || why == "not allowed" ? "" : ": " + why));
            return Screens.After(new Row { ["preview"] = preview ? true : (object)null, [preview ? "would" : "ordered"] = n, ["kinds"] = kinds, ["alreadyOrdered"] = already > 0 ? already : (object)null, ["refused"] = refused.Count == 0 ? null : refused.OrderByDescending(p => p.Value.Count).Take(8).ToDictionary(p => p.Key, p => (object)(p.Value.Count + ": " + string.Join(" ", p.Value.Take(20)) + (p.Value.Count > 20 ? " and more" : ""))), ["lastRefusal"] = refused.Count > 0 ? null : why == "not allowed" ? null : why });
        }

        [Command("orders", "how many map orders are open, by kind {order?: a kind such as Mine, to list where, x,z,radius? or x,z,x2,z2 or cells/rects: only there, otherwise the whole map}", "Read")]
        public static object Orders(Args a)
        {
            Map m = CurrentMap();
            string o = Text(a, "order");
            var spots = !Has(a, "x") && !Has(a, "cells") && !Has(a, "rects") ? null : Has(a, "radius") ? new HashSet<IntVec3>(CellRect.CenteredOn(Kit.Cell(a, m), Mathf.Clamp(Int(a, "radius"), 0, 250)).ClipInsideMap(m)) : new HashSet<IntVec3>(Kit.Cells(a, m, m.cellIndices.NumGridCells));
            var l = m.designationManager.AllDesignations.Where(d => spots == null || spots.Contains(d.target.Cell)).ToList();
            if (o != null)
                return l.Where(d => Kit.Match(o, d.def.defName)).Take(200).Select(d => (object)((d.target.HasThing ? d.target.Thing.ThingID + " " : "") + Kit.At(d.target.Cell))).ToList();
            var b = m.listerThings.ThingsInGroup(ThingRequestGroup.Blueprint).Concat(m.listerThings.ThingsInGroup(ThingRequestGroup.BuildingFrame)).Where(t => t.Faction == Faction.OfPlayer && (spots == null || t.OccupiedRect().Any(spots.Contains))).ToList();
            var need = new Dictionary<string, int>();
            foreach (Thing t in b)
                if (t is IConstructible c && !(t is Blueprint_Install))
                    foreach (var x in c.TotalMaterialCost())
                        need[x.thingDef.defName] = (need.TryGetValue(x.thingDef.defName, out int v) ? v : 0) + c.ThingCountNeeded(x.thingDef);
            return new Row
            {
                ["orders"] = l.GroupBy(d => d.def.defName).ToDictionary(g => g.Key, g => (object)g.Count()),
                ["toBuild"] = b.GroupBy(t => GenConstruct.BuiltDefOf(t.def)?.defName ?? t.def.defName).ToDictionary(g => g.Key, g => (object)g.Count()),
                ["stillNeeds"] = need.Where(p => p.Value > 0).ToDictionary(p => p.Key, p => (object)(p.Value + " (have " + m.resourceCounter.GetCount(DefDatabase<ThingDef>.GetNamed(p.Key)) + ")"))
            };
        }

        // Order buttons of the build menu that have no short name above.
        static IEnumerable<Designator> Extra() => DefDatabase<DesignationCategoryDef>.AllDefsListForReading.Where(c => c.Visible).SelectMany(c => c.ResolvedAllowedDesignators).Where(x => x.Visible && !(x is Designator_Build || x is Designator_Dropdown || x is Designator_AreaAllowed || x is Designator_Zone || x is Designator_Plan) && !string.IsNullOrEmpty(x.Label) && !x.Label.StartsWith("DEV") && !(x.GetType().Namespace ?? "").StartsWith("LudeonTK"));
    }
}
