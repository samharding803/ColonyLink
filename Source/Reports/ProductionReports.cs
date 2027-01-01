using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    public static partial class LocalReports
    {
        // Read bill state directly. ShouldDoNow can change the pause state of a target bill.
        static Row InspectBill(Map m, Building bench, Bill bill, int index, List<Pawn> workers, Dictionary<ThingDef, int> stock)
        {
            var issues = new List<string>();
            var row = new Row { ["bench"] = bench.ThingID, ["at"] = Kit.At(bench), ["index"] = index,
                ["recipe"] = bill.recipe.defName, ["checks"] = issues };
            if (bill.suspended) issues.Add("suspended");
            if (bill is Bill_Production prod)
            {
                if (prod.repeatMode == BillRepeatModeDefOf.TargetCount)
                {
                    object have = Kit.Try(() => prod.recipe.WorkerCounter.CountProducts(prod));
                    row["target"] = prod.targetCount;
                    row["counted"] = have;
                    if (have is int n && n >= prod.targetCount) issues.Add("target met");
                    else if (prod.paused) issues.Add("paused at last check");
                }
                else if (prod.repeatMode == BillRepeatModeDefOf.RepeatCount && prod.repeatCount <= 0)
                    issues.Add("count fulfilled");
            }
            if (issues.Count > 0) return row;

            if (bench.IsForbidden(Faction.OfPlayer)) issues.Add("bench forbidden");
            if (bench.TryGetComp<CompBreakdownable>()?.BrokenDown == true) issues.Add("broken");
            if (!((IBillGiver)bench).CurrentlyUsableForBills())
            {
                issues.Add("bench unavailable");
                if (bench.TryGetComp<CompPowerTrader>()?.PowerOn == false) issues.Add("power off");
                if (bench.TryGetComp<CompRefuelable>()?.HasFuel == false) issues.Add("no fuel");
            }
            WorkTypeDef work = bill.recipe.requiredGiverWorkType;
            if (work == null)
            {
                var kinds = DefDatabase<WorkGiverDef>.AllDefsListForReading
                    .Where(g => g.fixedBillGiverDefs?.Contains(bench.def) == true)
                    .Select(g => g.workType).Distinct().Take(2).ToList();
                if (kinds.Count == 1) work = kinds[0];
            }
            row["work"] = work?.defName;
            row["workerOnly"] = bill.PawnRestriction?.ThingID;
            var active = workers.Where(p => p.CurJob?.bill == bill).Select(p => p.LabelShort).ToList();
            if (active.Count > 0)
            {
                row["inProgress"] = active;
                return row;
            }

            if (!bill.MechsOnly)
            {
                bool MatchesSkill(Pawn p)
                {
                    if (bill.recipe.workSkill == null) return true;
                    int level = p.skills.GetSkill(bill.recipe.workSkill).Level;
                    return level >= bill.allowedSkillRange.min && level <= bill.allowedSkillRange.max;
                }
                int candidates = workers.Count(p => p.RaceProps.Humanlike && p.skills != null && !p.Downed && !p.InMentalState &&
                    (bill.PawnRestriction == null || p == bill.PawnRestriction) && (!bill.SlavesOnly || Kit.Slave(p)) &&
                    (work == null || p.workSettings?.WorkIsActive(work) == true) && bill.recipe.PawnSatisfiesSkillRequirements(p) &&
                    MatchesSkill(p));
                row["humanCandidates"] = candidates;
                if (candidates == 0) issues.Add("no matching human worker assigned");
            }
            else issues.Add("mechs only");

            foreach (var ingredient in bill.recipe.ingredients.Where(i => i.IsFixedIngredient))
            {
                var d = ingredient.FixedIngredient;
                if (d == null || !Kit.Known(d)) continue;
                if (!stock.TryGetValue(d, out int n)) stock[d] = n = Kit.Stock(d, m);
                int need = ingredient.CountRequiredOfFor(d, bill.recipe, bill);
                if (n < need) issues.Add(d.label + " stock " + n + "/" + need);
            }
            return row;
        }

        [Command("diagnose-production", "inspect bills and likely reasons for stalls: bench, target, worker and fixed ingredient checks {find?: bench or recipe, limit?: default 8, max 32}", "Read")]
        public static object Production(Args a)
        {
            var m = CurrentMap();
            string find = Text(a, "find");
            int limit = Limit(a), total = 0;
            var workers = m.mapPawns.AllPawnsSpawned.Where(p => p.IsColonistPlayerControlled || p.IsColonyMechPlayerControlled || Kit.Slave(p)).ToList();
            var stock = new Dictionary<ThingDef, int>();
            var bills = new List<object>();
            foreach (Building bench in m.listerBuildings.allBuildingsColonist)
            {
                if (!(bench is IBillGiver giver) || giver.BillStack == null || !Kit.Seen(bench)) continue;
                var list = giver.BillStack.Bills;
                for (int i = 0; i < list.Count; i++)
                {
                    Bill bill = list[i];
                    if (!Kit.Match(find, bench.LabelNoCount, bench.ThingID, bench.def.defName, bill.recipe.defName, bill.LabelCap)) continue;
                    total++;
                    if (bills.Count < limit)
                        bills.Add(InspectBill(m, bench, bill, i, workers, stock));
                }
            }
            var r = Snapshot(m);
            r["bills"] = bills;
            r["total"] = total;
            r["note"] = "Read-only checks. Candidate counts exclude mechs. Fixed ingredient stock does not prove reachability. Variable inputs, reservations and unfinished products can change the result.";
            return r;
        }
    }
}
