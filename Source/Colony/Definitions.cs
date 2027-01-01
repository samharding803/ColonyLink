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

    public static partial class ColonyCommands
    {
        [Command("defs", "look up names used by commands {type: ThingDef|TerrainDef|RecipeDef|WorkTypeDef|PawnKindDef|HediffDef|TraitDef|..., find, limit?}", "Read", Menu = true)]
        public static object Defs(Args a)
        {
            string t = Text(a, "type") ?? "ThingDef", find = Text(a, "find") ?? throw new ArgumentException("missing find");
            Type type = GenTypes.AllTypes.FirstOrDefault(x => typeof(Def).IsAssignableFrom(x) && string.Equals(x.Name, t, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException("no type " + t);
            return Kit.Table(new[] { "def", "name" }, GenDefDatabase.GetAllDefsInDatabaseForDef(type).Where(d => Kit.Match(find, d.defName, d.label) && !(d is ThingDef x && Current.ProgramState == ProgramState.Playing && !Kit.Known(x))).Select(d => new object[] { d.defName, d.label }), Mathf.Clamp(Int(a, "limit", 40), 1, 200));
        }

        [Command("def", "what the info card says about a kind of thing {def, stuff?}: description, cost, work, needs, stats", "Read", Menu = true)]
        public static object OneDef(Args a)
        {
            string n = Text(a, "def");
            BuildableDef d = DefDatabase<TerrainDef>.GetNamedSilentFail(n ?? "") ?? (BuildableDef)Kit.Def<ThingDef>(n, "thing");
            var td = d as ThingDef;
            if (td != null && Current.ProgramState == ProgramState.Playing && !Kit.Known(td))
                throw new ArgumentException("not discovered yet");
            ThingDef stuff = Has(a, "stuff") ? Kit.Def<ThingDef>(Text(a, "stuff"), "material") : td != null && td.MadeFromStuff ? GenStuff.DefaultStuffFor(td) : null;
            StatRequest q = StatRequest.For(d, stuff);
            return new Row
            {
                ["def"] = d.defName,
                ["name"] = d.label,
                ["about"] = Kit.Clean(d.description),
                ["size"] = d.Size.x + "x" + d.Size.z,
                ["cost"] = d.CostList?.Select(c => (object)(c.count + " " + c.thingDef.defName)).ToList(),
                ["material"] = d.MadeFromStuff ? d.CostStuffCount + " of " + string.Join("/", d.stuffCategories.Select(s => s.label)) : null,
                ["skill"] = d.constructionSkillPrerequisite > 0 ? (object)d.constructionSkillPrerequisite : null,
                ["research"] = d.researchPrerequisites?.Where(r => !r.IsFinished).Select(r => (object)r.label).ToList(),
                ["madeAt"] = td?.recipeMaker?.recipeUsers?.Select(u => (object)u.label).ToList(),
                ["stats"] = Kit.Try(() => DefDatabase<StatDef>.AllDefs.Where(s => !s.alwaysHide && s.Worker.ShouldShowFor(q)).Select(s => (s, v: d.GetStatValueAbstract(s, stuff))).Where(x => x.v != 0 && x.v != x.s.defaultBaseValue).ToDictionary(x => x.s.label, x => (object)Kit.Clean(x.s.ValueToString(x.v)))),
                ["with"] = stuff?.label
            };
        }
    }
}
