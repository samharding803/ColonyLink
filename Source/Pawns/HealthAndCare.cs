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

    public static partial class PawnCommands
    {
        static void Health(Pawn p, Row r)
        {
            r["hp%"] = Kit.Pct(p.health.summaryHealth.SummaryHealthPercent);
            r["wounds"] = p.health.hediffSet.hediffs.Where(h => h.Visible).GroupBy(h => (h.Part?.Label, h.LabelCap)).Select(g =>
            {
                Hediff h = g.First();
                string s = (g.Count() > 1 ? g.Count() + "x " : "") + h.LabelCap.StripTags() + (h.Part == null ? "" : " (" + h.Part.Label + ")");
                if (h.TendableNow())
                    s += " UNTENDED";
                var im = h.TryGetComp<HediffComp_Immunizable>();
                if (im != null && !im.FullyImmune)
                    s += " sick " + Kit.Pct(h.Severity) + "% immune " + Kit.Pct(im.Immunity) + "%";
                return (object)s;
            }).ToList();
            float pain = p.health.hediffSet.PainTotal;
            if (pain > 0.01f)
                r["pain%"] = Kit.Pct(pain);
            var low = DefDatabase<PawnCapacityDef>.AllDefsListForReading.Where(c => c.showOnHumanlikes && Math.Abs(p.health.capacities.GetLevel(c) - 1f) > 0.02f).ToDictionary(c => c.defName, c => (object)Kit.Pct(p.health.capacities.GetLevel(c)));
            if (low.Count > 0 && !p.Dead)
                r["capacity%"] = low;
            if (p.health.surgeryBills?.Count > 0)
                r["surgeries"] = p.health.surgeryBills.Bills.Select(b => (object)b.LabelCap).ToList();
        }

        [Command("care", "urgent or immunizable conditions, medicine and doctors. With {condition?: name or part}, also find treated patients and show visible tend progress for matching conditions", "Read")]
        public static object Care(Args a)
        {
            Map m = CurrentMap();
            string condition = Text(a, "condition");
            var list = Group("all", m).Where(p => Kit.Mine(p) && !p.Dead && p.health.hediffSet.hediffs.Any(h =>
                LocalReports.VisibleCondition(h, condition) && (condition != null || h.TendableNow() ||
                h.TryGetComp<HediffComp_Immunizable>() != null || p.Downed)));
            return new Row
            {
                ["condition"] = condition,
                ["patients"] = list.OrderBy(HealthUtility.TicksUntilDeathDueToBloodLoss).Select(p =>
                {
                    var r = new Row
                    {
                        ["id"] = p.ThingID,
                        ["name"] = p.LabelShort,
                        ["state"] = State(p)
                    };
                    Health(p, r);
                    if (condition != null) r["treatments"] = LocalReports.Treatments(p, condition);
                    r["medicine"] = p.playerSettings?.medCare.ToString();
                    r["bed"] = p.CurrentBed()?.ThingID;
                    return (object)r;
                }).ToList(),
                ["medicine"] = DefDatabase<ThingDef>.AllDefsListForReading.Where(d => d.IsMedicine && Kit.Known(d)).Select(d => (d, n: m.resourceCounter.GetCount(d))).Where(x => x.n > 0).ToDictionary(x => x.d.defName, x => (object)x.n),
                ["doctors"] = m.mapPawns.FreeColonistsSpawned.Where(p => Kit.Mine(p) && !p.Downed && p.workSettings?.WorkIsActive(WorkTypeDefOf.Doctor) == true).Select(p => (object)(p.LabelShort + " medical " + p.skills.GetSkill(SkillDefOf.Medicine).Level)).ToList()
            };
        }
    }
}
