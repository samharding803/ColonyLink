using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;

    public static partial class PawnCommands
    {
        [Command("animals", "your animals: training, master, area, young, products, and which are due for slaughter {find?}", "Read")]
        public static object Animals(Args a)
        {
            string find = Text(a, "find");
            return Kit.Table(new[] { "id", "name", "kind", "sex", "age", "hp%", "food%", "trained", "master", "area", "slaughter", "note" }, Group("animals", CurrentMap()).Where(p => Kit.Match(find, p.KindLabel, p.LabelShort)).OrderBy(p => p.kindDef.label).Select(p => new object[] { p.ThingID, p.LabelShort, p.kindDef.label, p.gender.ToString(), p.ageTracker.CurLifeStage.label ?? p.ageTracker.AgeBiologicalYears.ToString(), Kit.Pct(p.health.summaryHealth.SummaryHealthPercent), p.needs?.food == null ? null : (object)Kit.Pct(p.needs.food.CurLevelPercentage), p.training == null ? null : string.Join(" ", DefDatabase<TrainableDef>.AllDefsListForReading.Where(t => p.training.HasLearned(t)).Select(t => t.defName)), p.playerSettings?.Master?.LabelShort, Kit.Try(() => p.playerSettings.AreaRestrictionInPawnCurrentMap?.Label), p.Map?.designationManager.DesignationOn(p, DesignationDefOf.Slaughter) != null ? (object)true : null, p.health.hediffSet.HasHediff(HediffDefOf.Pregnant, true) ? "pregnant" : p.relations?.GetFirstDirectRelationPawn(PawnRelationDefOf.Bond)is Pawn b ? "bonded to " + b.LabelShort : null }), 150);
        }
    }
}
