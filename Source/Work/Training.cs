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

    // Which building teaches the most construction for the least material. The numbers follow the game's own work steps.
    public static class Training
    {
        const float XpPerTick = 0.25f, WorkPerTick = 1.7f, LeastTeardown = 20f, MostTeardown = 3000f;

        internal static float Needed(SkillRecord s, int goal)
        {
            if (s.Level >= goal) return 0f;
            int level = s.Level - s.Aptitude;
            float need = s.XpRequiredForLevelUp - s.xpSinceLastLevel;
            for (int next = level + 1; next < goal - s.Aptitude; next++)
                need += SkillRecord.XpRequiredToLevelUpFrom(next);
            return Mathf.Max(0, need);
        }

        sealed class Choice
        {
            public BuildableDef What;
            public ThingDef Stuff;
            public float Hours, Xp, Lost;
            public int Units;
            public int Stock; // how many can be built from what is in stock
            public string Cost;
        }

        static IEnumerable<BuildableDef> Unlocked() => DefDatabase<DesignationCategoryDef>.AllDefsListForReading.Where(c => c.Visible).SelectMany(c => c.ResolvedAllowedDesignators).SelectMany(d => d is Designator_Dropdown x ? x.Elements : (IEnumerable<Designator>)new[] { d }).OfType<Designator_Build>().Where(d => d.Visible).Select(d => d.PlacingDef).Distinct();

        static Choice Rate(Map m, Pawn p, BuildableDef d, ThingDef stuff, float xpPerTick, ThingDef material)
        {
            var cost = d.CostListAdjusted(stuff);
            int units = material == null ? 0 : cost.Where(c => c.thingDef == material).Sum(c => c.count);
            if (material != null && units == 0)
                return null;
            float speed = p.GetStatValue(StatDefOf.ConstructionSpeed) * WorkPerTick;
            if (cost.Count == 0 || speed <= 0f)
                return null;
            float work = d.GetStatValueAbstract(StatDefOf.WorkToBuild, stuff);
            float factor = stuff?.GetStatValueAbstract(StatDefOf.ConstructionSpeedFactor) ?? 1f;
            if (work <= 0 || factor <= 0)
                return null;
            float build = work / (speed * factor);
            var thing = d as ThingDef;
            float back = thing != null && thing.building?.IsDeconstructible == true ? d.resourcesFractionWhenDeconstructed : 0f;
            float teardown = thing != null && thing.building?.IsDeconstructible == true ? Mathf.Clamp(work, LeastTeardown, MostTeardown) / speed : 0f;
            return new Choice
            {
                What = d,
                Units = units,
                Stuff = stuff,
                Hours = (build + teardown) / GenDate.TicksPerHour,
                Xp = (build + teardown) * xpPerTick,
                Lost = Mathf.Max(0.01f, cost.Sum(c => c.count * c.thingDef.BaseMarketValue) * (1f - back)),
                Stock = cost.Min(c => Kit.Stock(c.thingDef, m) / Mathf.Max(1, c.count)),
                Cost = string.Join(", ", cost.Select(c => c.count + " " + c.thingDef.label))
            };
        }

        [Command("training", "how to train construction with the least material {id?: person, default the best builder, level?: goal, material?: input such as WoodLog, by?: silver (default), material (default with material), hour, least (goal cost), fastest (whole cycles), what?: one building or floor, otherwise everything you can build now from stock, limit?: default 8}: experience for each build and teardown, hours, material lost, and how many it takes", "Read")]
        public static object Construction(Args a)
        {
            Map m = CurrentMap();
            SkillDef skill = SkillDefOf.Construction;
            Pawn p = Has(a, "id") ? Kit.Pawn(a) : m.mapPawns.FreeColonistsSpawned.Where(x => Kit.Mine(x) && x.skills != null && !x.skills.GetSkill(skill).TotallyDisabled).OrderByDescending(x => x.skills.GetSkill(skill).Level).FirstOrDefault();
            if (p?.skills == null || p.skills.GetSkill(skill).TotallyDisabled)
                throw new ArgumentException((p == null ? "nobody here can" : p.LabelShort + " cannot") + " learn construction");
            SkillRecord s = p.skills.GetSkill(skill);
            if (!Kit.Mine(p) || !m.mapPawns.FreeColonistsSpawned.Contains(p))
                throw new ArgumentException("choose a colonist on this map");
            int goal = Int(a, "level", Math.Min(s.Level + 1, 20));
            if (goal < 0 || goal > 20) throw new ArgumentException("level must be 0 to 20");
            float need = Needed(s, goal);
            float perTick = XpPerTick * s.LearnRateFactor();
            if (perTick <= 0f)
                throw new ArgumentException("this person cannot gain construction XP right now");
            string what = Text(a, "what");
            ThingDef material = Has(a, "material") ? Kit.Def<ThingDef>(Text(a, "material"), "material") : null;
            string by = Text(a, "by") ?? (material == null ? "silver" : "material");
            if (by == "material" && material == null)
                throw new ArgumentException("specify material, for example WoodLog");
            var defs = Unlocked().Where(d => d.constructionSkillPrerequisite <= s.Level && (what == null || Kit.Match(what, d.defName, d.label))).ToList();
            if (defs.Count == 0)
                throw new ArgumentException("nothing " + p.LabelShort + " can build now is called " + what);
            var l = defs.SelectMany(d => d.MadeFromStuff ? GenStuff.AllowedStuffsFor(d).Select(x => Rate(m, p, d, x, perTick, material)) : new[] { Rate(m, p, d, null, perTick, material) })
                .Where(c => c != null && (what != null || c.Stock > 0))
                .OrderByDescending(c => Planning.Score(by, c.Xp, c.Hours, c.Lost, c.Units, need))
                .ThenBy(c => c.What.defName, StringComparer.Ordinal).Take(Mathf.Clamp(Int(a, "limit", 8), 1, 40)).ToList();
            return new Row
            {
                ["person"] = p.LabelShort,
                ["rankedBy"] = by,
                ["materialTarget"] = material?.defName,
                ["basis"] = "material counts gross units before refunds; silver estimates net value lost. Least and fastest count whole cycles to goal at current learning rate.",
                ["level"] = s.Level,
                ["passion"] = s.passion.ToString(),
                ["goal"] = goal,
                ["xpNeeded"] = Mathf.CeilToInt(need),
                ["xpAnHour"] = Mathf.RoundToInt(perTick * GenDate.TicksPerHour),
                ["workHours"] = Math.Round(need / (perTick * GenDate.TicksPerHour), 1),
                ["xpToday"] = Mathf.RoundToInt(s.xpSinceMidnight) + (s.LearningSaturatedToday ? " (over 4000: learns at a fifth until midnight)" : " of 4000 at full speed"),
                ["success%"] = Kit.Pct(p.GetStatValue(StatDefOf.ConstructSuccessChance)),
                ["bestFirst"] = Kit.Table(new[] { "what", "material", "cost", "xpEach", "hoursEach", "xpForEachSilverLost", "neededForGoal", "stockFor", "targetUnits", "xpPerTargetUnit" }, l.Select(c => new object[] { c.What.defName, c.Stuff?.defName, c.Cost, Mathf.RoundToInt(c.Xp), Math.Round(c.Hours, 1), Math.Round(c.Xp / c.Lost, 1), Planning.Cycles(need, c.Xp), c.Stock, c.Units, c.Units > 0 ? (object)Math.Round(c.Xp / c.Units, 2) : null })),
                ["note"] = "Estimates at current skill, speed and learning rate; actual XP can change with daily saturation. Each row is building it once and taking it down again, with the usual part of the material back (floors are only built). Walking and failed builds are not counted."
            };
        }
    }
}
