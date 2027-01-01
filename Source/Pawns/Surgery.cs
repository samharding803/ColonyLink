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

    public static partial class AssignCommands
    {
        [Command("surgeries", "operations the game offers for someone {id, find?}", "Read")]
        public static object Surgeries(Args a)
        {
            Pawn p = Kit.Pawn(a);
            string f = Text(a, "find");
            return new Row
            {
                ["planned"] = p.health.surgeryBills?.Bills.Select((b, i) => (object)(i + " " + b.LabelCap)).ToList(),
                ["possible"] = Offers(p).Where(x => Kit.Match(f, x.label, x.r.defName)).Select(x => (object)new Row { ["def"] = x.r.defName, ["does"] = x.label, ["part"] = x.part?.Label, ["missing"] = x.missing }).ToList()
            };
        }

        static IEnumerable<(RecipeDef r, BodyPartRecord part, string label, string missing)> Offers(Pawn p)
        {
            foreach (RecipeDef r in p.def.AllRecipes)
            {
                if (!r.AvailableNow || !r.AvailableOnNow(p))
                    continue;
                var miss = r.PotentiallyMissingIngredients(null, p.MapHeld).ToList();
                if (miss.Any(d => d.isTechHediff || d.IsDrug || !Kit.Known(d)))
                    if (miss.Any(d => d.isTechHediff || !Kit.Known(d)))
                        continue;
                string m = miss.Count == 0 ? null : string.Join(", ", miss.Select(d => d.label));
                if (!r.targetsBodyPart)
                {
                    yield return (r, null, Kit.Clean(r.Worker.GetLabelWhenUsedOn(p, null)), m);
                    continue;
                }

                foreach (BodyPartRecord part in r.Worker.GetPartsToApplyOn(p, r))
                    if (r.AvailableOnNow(p, part))
                        yield return (r, part, Kit.Clean(r.Worker.GetLabelWhenUsedOn(p, part)), m);
            }
        }

        [Command("surgery-set", "plan or cancel an operation {id, def: from surgeries, part?, remove?: number of a planned one, move?: number of a planned one with to: its new place, 0 is first, sure?: true when it harms, angers a faction or breaks a rule}", "Act")]
        public static object SurgerySet(Args a)
        {
            Pawn p = Kit.Pawn(a);
            Coop.Check(p);
            if (Has(a, "remove"))
            {
                int i = Int(a, "remove");
                var l = p.health.surgeryBills.Bills;
                if (i < 0 || i >= l.Count)
                    throw new ArgumentException("no planned operation " + i);
                p.health.surgeryBills.Delete(l[i]);
                return Surgeries(new Row { ["id"] = p.ThingID, ["find"] = "~" });
            }

            if (Has(a, "move"))
            {
                BillStack s = p.health.surgeryBills;
                int i = Int(a, "move"), to = Int(a, "to");
                if (i < 0 || i >= s.Count || to < 0 || to >= s.Count)
                    throw new ArgumentException("move and to are 0 to " + (s.Count - 1) + "; see planned in surgeries");
                if (to != i)
                    s.Reorder(s[i], to - i);
                return Surgeries(new Row { ["id"] = p.ThingID, ["find"] = "~" });
            }

            string def = Text(a, "def") ?? throw new ArgumentException("missing def"), part = Text(a, "part");
            var hits = Offers(p).Where(x => x.r.defName == def && (part == null || string.Equals(x.part?.Label, part, StringComparison.OrdinalIgnoreCase))).ToList();
            if (hits.Count == 0)
                throw new ArgumentException("the game does not offer that now; see surgeries");
            if (hits.Count > 1)
                throw new ArgumentException("give part: " + string.Join(", ", hits.Select(x => x.part?.Label).Distinct()));
            var h = hits[0];
            string warn = Kit.Clean(h.r.Worker.GetConfirmation(p));
            if (h.r.Worker.IsViolationOnPawn(p, h.part, Faction.OfPlayer))
                warn = (warn == null ? "" : warn + " ") + "This is a harmful operation and can anger their faction.";
            if (warn != null && Bool(a, "sure") != true)
                return new Row
                {
                    ["planned"] = false,
                    ["warning"] = warn,
                    ["next"] = "repeat with sure:true if the player agrees"
                };
            HealthCardUtility.CreateSurgeryBill(p, h.r, h.part);
            return Screens.After(new Row { ["planned"] = h.label, ["missing"] = h.missing });
        }
    }
}
