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

    // An overview of all workbenches, and moving or removing bills. bill-set in BillsAndStorage.cs changes one.
    public static class BillCommands
    {
        [Command("bills", "all workbenches with their bills in short {find?: bench or recipe}; use settings for one in full", "Read")]
        public static object Bills(Args a)
        {
            string f = Text(a, "find");
            return CurrentMap().listerBuildings.allBuildingsColonist.Where(b => b is IBillGiver g && g.BillStack != null && (Kit.Match(f, b.LabelNoCount, b.def.defName) || g.BillStack.Bills.Any(x => Kit.Match(f, x.LabelCap)))).Select(b => (object)new Row { ["id"] = b.ThingID, ["bench"] = b.LabelNoCount, ["at"] = Kit.At(b), ["usable"] = ((IBillGiver)b).CurrentlyUsableForBills() ? null : (object)false, ["bills"] = ((IBillGiver)b).BillStack.Bills.Select((x, i) => (object)(i + " " + Kit.Clean(x.LabelCap) + Mode(x))).ToList() }).ToList();
        }

        static string Mode(Bill b)
        {
            string s = b.suspended ? " (suspended)" : "";
            if (!(b is Bill_Production p))
                return s;
            return ": " + (p.repeatMode == BillRepeatModeDefOf.TargetCount ? "until " + p.targetCount + ", have " + Kit.Try(() => p.recipe.WorkerCounter.CountProducts(p)) : p.repeatMode == BillRepeatModeDefOf.RepeatCount ? p.repeatCount + " more" : "forever") + (p.paused ? " (enough for now)" : "") + (p.PawnRestriction != null ? ", only " + p.PawnRestriction.LabelShort : "") + s;
        }

        static (BillStack stack, Bill bill) Get(Args a)
        {
            Thing t = Mine(CurrentMap(), Text(a, "id") ?? throw new ArgumentException("missing id"));
            BillStack s = (t as IBillGiver)?.BillStack ?? throw new ArgumentException("no workbench " + t.ThingID);
            int i = Int(a, "index");
            return i >= 0 && i < s.Count ? (s, s[i]) : throw new ArgumentException("no bill " + i);
        }

        [Command("bill-remove", "delete a bill {id: workbench, index, recipe: its name, so the right one goes}", "Act")]
        public static object Remove(Args a)
        {
            var(s, b) = Get(a);
            if (!Kit.Match(Text(a, "recipe") ?? throw new ArgumentException("missing recipe"), b.recipe.defName, b.LabelCap))
                throw new ArgumentException("bill " + Int(a, "index") + " is " + b.LabelCap);
            s.Delete(b);
            return new Row
            {
                ["left"] = s.Bills.Select((x, i) => (object)(i + " " + x.LabelCap)).ToList()
            };
        }

        [Command("bill-copy", "copy a bill with all its settings {id: workbench, index, to?: [other workbenches], default the same one}", "Act")]
        public static object Copy(Args a)
        {
            var(_, b) = Get(a);
            Map map = CurrentMap();
            var ids = Has(a, "to") ? Items(a["to"]).Select(o => o?.ToString()).ToList() : new List<string> { Text(a, "id") };
            var benches = new List<IBillGiver>();
            // Every workbench is checked first, so a mistake copies nothing.
            foreach (string id in ids.Distinct())
            {
                Thing t = Mine(map, id);
                if (t is Pawn || !(t is IBillGiver g) || g.BillStack == null)
                    throw new ArgumentException(id + " is not one of your workbenches");
                if (!t.def.AllRecipes.Contains(b.recipe))
                    throw new ArgumentException(t.LabelShort + " " + id + " cannot do " + b.recipe.defName);
                if (g.BillStack.Count >= BillStack.MaxCount)
                    throw new ArgumentException(id + " has no room for another bill");
                benches.Add(g);
            }

            foreach (IBillGiver g in benches)
            {
                Bill copy = b.Clone();
                copy.InitializeAfterClone();
                g.BillStack.AddBill(copy);
            }

            return new Row
            {
                ["bills"] = benches.ToDictionary(g => ((Thing)g).ThingID, g => (object)g.BillStack.Bills.Select((x, i) => (object)(i + " " + x.LabelCap)).ToList())
            };
        }

        [Command("bill-move", "change the order of bills {id: workbench, index, to: new place, 0 is first}", "Act")]
        public static object Move(Args a)
        {
            var(s, b) = Get(a);
            int to = Mathf.Clamp(Int(a, "to"), 0, s.Count - 1);
            if (to != s.IndexOf(b))
                s.Reorder(b, to - s.IndexOf(b));
            return new Row
            {
                ["bills"] = s.Bills.Select((x, i) => (object)(i + " " + x.LabelCap)).ToList()
            };
        }
    }
}
