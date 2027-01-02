using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;

    public static partial class DesignateCommands
    {
        internal static Designator_Build Button(string name)
        {
            var all = DefDatabase<DesignationCategoryDef>.AllDefsListForReading.SelectMany(c => c.ResolvedAllowedDesignators.Concat(c.AllIdeoDesignators)).SelectMany(d => d is Designator_Dropdown x ? x.Elements : (IEnumerable<Designator>)new[] { d }).OfType<Designator_Build>();
            return all.FirstOrDefault(b => string.Equals(b.PlacingDef.defName, name, StringComparison.OrdinalIgnoreCase) || string.Equals(b.PlacingDef.label, name, StringComparison.OrdinalIgnoreCase));
        }

        // Crafting, sleeping and ritual spots take no work. The game puts them down at once; as a blueprint they can never be finished.
        internal static void Spot(BuildableDef d, ThingDef stuff, IntVec3 c, Rot4 rot, Precept_Building precept)
        {
            var tool = new Designator_Build(d) { sourcePrecept = precept };
            if (stuff != null)
                tool.SetStuffDef(stuff);
            typeof(Designator_Place).GetField("placingRot", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public).SetValue(tool, rot);
            tool.DesignateSingleCell(c);
        }

        [Command("build", "order one or more buildings {def, stuff?, x,z, rot?: 0 north 1 east 2 south 3 west} or {items:[{def,stuff?,x,z,rot?}], preview?: true only checks, and shows places, cost and what is missing}; for walls and rows build-area is shorter", "Act")]
        public static object Build(Args a)
        {
            if (Has(a, "layout")) return LayoutPlans.Place(a);
            Map m = CurrentMap();
            var items = Has(a, "items") ? Items(a["items"]).Select(o => o as Args ?? throw new ArgumentException("items are objects")).ToList() : new List<Args>
            {
                a
            };
            if (items.Count > 300)
                throw new ArgumentException("at most 300 items");
            bool preview = Bool(a, "preview") ?? false;
            var tools = new Dictionary<string, Designator_Build>(StringComparer.OrdinalIgnoreCase);
            var plan = new List<(Designator_Build b, ThingDef stuff, IntVec3 c, Rot4 rot)>();
            // Every item is read and checked first, so a mistake in one of them places nothing.
            foreach (Args it in items)
            {
                string name = Text(it, "def") ?? throw new ArgumentException("missing def");
                if (!tools.TryGetValue(name, out Designator_Build b))
                    tools[name] = b = Button(name);
                if (b == null || !b.Visible)
                {
                    var known = Kit.Def<ThingDef>(name, "building");
                    throw new ArgumentException("you cannot build " + known.defName + " yet" + (known.IsResearchFinished ? "" : "; it needs research"));
                }

                BuildableDef d = b.PlacingDef;
                ThingDef stuff = d.MadeFromStuff ? Has(it, "stuff") ? Kit.Def<ThingDef>(Text(it, "stuff"), "material") : throw new ArgumentException(d.defName + " needs stuff: " + string.Join(", ", GenStuff.AllowedStuffsFor(d).Where(s => m.resourceCounter.GetCount(s) > 0).Select(s => s.defName))) : null;
                if (stuff != null && !GenStuff.AllowedStuffsFor(d).Contains(stuff))
                    throw new ArgumentException(d.defName + " cannot be made of " + stuff.defName);
                IntVec3 c = Kit.Cell(it, m);
                int r = Int(it, "rot", 0);
                if (r < 0 || r > 3)
                    throw new ArgumentException("rot is 0-3");
                plan.Add((b, stuff, c, new Rot4(r)));
            }

            WindSpacing.Check(m, plan.Select(p => (p.b.PlacingDef,p.c,p.rot)));
            var done = new Placing(m, preview);
            foreach (var(b, stuff, c, rot)in plan)
            {
                BuildableDef d = b.PlacingDef;
                var can = c.Fogged(m) ? new AcceptanceReport("not explored") : GenConstruct.CanPlaceBlueprintAt(d, c, rot, m, false, null, null, stuff);
                if (!can.Accepted)
                {
                    Kit.Refuse(done.Refused, d.defName + ": " + (Kit.Report(can) ?? "not possible"), c);
                    continue;
                }

                if (!preview && d.GetStatValueAbstract(StatDefOf.WorkToBuild, stuff) == 0f)
                    Spot(d, stuff, c, rot, b.sourcePrecept);
                else if (!preview)
                    GenConstruct.PlaceBlueprintForBuild(d, c, m, rot, Faction.OfPlayer, stuff, b.sourcePrecept as Precept_ThingStyle);
                done.Add(d, stuff, c, rot);
            }

            if (done.Count == 0)
                throw new ArgumentException(string.Join("; ", done.Refused.Take(5).Select(p => p.Key + " (" + string.Join(" ", p.Value.Take(5)) + ")")));
            return done.Answer();
        }

        [Command("buildable", "what you can build now {find?}: name, size, cost", "Read")]
        public static object Buildable(Args a)
        {
            string f = Text(a, "find");
            return Kit.Table(new[] { "def", "name", "tab", "size", "cost" }, DefDatabase<DesignationCategoryDef>.AllDefsListForReading.Where(c => c.Visible).SelectMany(c => c.ResolvedAllowedDesignators.Concat(c.AllIdeoDesignators).SelectMany(d => d is Designator_Dropdown x ? x.Elements : (IEnumerable<Designator>)new[] { d }).OfType<Designator_Build>().Where(b => b.Visible).Select(b => (c, d: b.PlacingDef))).Where(x => Kit.Match(f, x.d.defName, x.d.label, x.c.label)).Select(x => new object[] { x.d.defName, x.d.label, x.c.label, x.d.Size.x + "x" + x.d.Size.z, string.Join(", ", (x.d.CostList ?? new List<ThingDefCountClass>()).Select(c => c.count + " " + c.thingDef.label).Concat(x.d.MadeFromStuff ? new[] { x.d.CostStuffCount + " material" } : new string[0])) }), f == null ? 400 : 120);
        }
    }
}
