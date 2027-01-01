using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    public static partial class ColonyCommands
    {
        [Command("research", "research you can start now, with cost and progress {find?, all?: true also locked and finished ones}", "Read")]
        public static object Research(Args a)
        {
            string find = Text(a, "find");
            bool all = Bool(a, "all") ?? find != null;
            ResearchProjectDef cur = Find.ResearchManager.GetProject();
            var r = Kit.Table(new[] { "def", "name", "cost", "done%", "level", "state" }, DefDatabase<ResearchProjectDef>.AllDefsListForReading.Where(p => !p.IsHidden && (all || p.CanStartNow) && Kit.Match(find, p.defName, p.label)).OrderBy(p => p.CostApparent).Select(p => new object[] { p.defName, p.label, p.CostApparent, Kit.Pct(p.ProgressPercent), p.techLevel.ToString(), p.IsFinished ? "finished" : p.CanStartNow ? null : Missing(p) }), 120);
            r["now"] = cur?.defName;
            if (find != null)
                r["unlocks"] = DefDatabase<ResearchProjectDef>.AllDefsListForReading.Where(p => !p.IsHidden && Kit.Match(find, p.defName, p.label)).Take(3).ToDictionary(p => p.defName, p => (object)p.UnlockedDefs.Select(d => d.label).ToList());
            return r;
        }

        static string Missing(ResearchProjectDef p)
        {
            var s = (p.prerequisites ?? new List<ResearchProjectDef>()).Concat(p.hiddenPrerequisites ?? new List<ResearchProjectDef>()).Where(x => !x.IsFinished).Select(x => x.label).ToList();
            if (!p.TechprintRequirementMet)
                s.Add("techprints " + p.TechprintsApplied + "/" + p.TechprintCount);
            if (!p.PlayerHasAnyAppropriateResearchBench)
                s.Add("a better bench: " + p.requiredResearchBuilding?.label);
            if (!p.AnalyzedThingsRequirementsMet)
                s.Add("things to study");
            return s.Count == 0 ? "locked" : "needs " + string.Join(", ", s);
        }

        [Command("research-set", "choose the research project {def, or 'none'}", "Act")]
        public static object ResearchSet(Args a)
        {
            string s = Text(a, "def") ?? Text(a, "research") ?? Text(a, "project");
            ResearchManager r = Find.ResearchManager;
            if (s == "none")
            {
                ResearchProjectDef c = r.GetProject();
                if (c != null)
                    r.StopProject(c);
                return new Row
                {
                    ["now"] = "none"
                };
            }

            var p = Kit.Def<ResearchProjectDef>(s, "research");
            if (p.IsHidden)
                throw new ArgumentException("no research " + s);
            if (!p.CanStartNow)
                throw new ArgumentException(p.IsFinished ? p.label + " is finished" : p.label + " " + Missing(p));
            r.SetCurrentProject(p);
            return new Row
            {
                ["now"] = p.defName
            };
        }
    }
}
