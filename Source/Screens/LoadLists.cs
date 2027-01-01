using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    public static partial class Screens
    {
        // ---- windows with a list of things to send: caravans, pods, shuttles, portals ----
        static Window Loading(out List<TransferableOneWay> list)
        {
            foreach (Window w in Find.WindowStack.Windows.Reverse())
            {
                FieldInfo f = w.GetType().GetField("transferables", Any);
                if (f != null && f.GetValue(w)is List<TransferableOneWay> l)
                {
                    list = l;
                    return w;
                }
            }

            throw new InvalidOperationException("no window for choosing people and items is open; use caravan-form, or gizmo on pods or a shuttle");
        }

        [Command("load-list", "people and items in the open caravan, pod, shuttle or portal window {find?, chosen?: true only what is chosen}", "Read")]
        public static object LoadList(Args a)
        {
            Window w = Loading(out var l);
            string find = Text(a, "find");
            bool chosen = Bool(a, "chosen") ?? false;
            var r = Kit.Table(new[] { "n", "name", "have", "going", "kg" }, l.Select((t, i) => (t, i)).Where(x => x.t.HasAnyThing && Kit.Match(find, x.t.Label, x.t.AnyThing.def.defName, x.t.AnyThing.ThingID) && (!chosen || x.t.CountToTransfer > 0)).Select(x => new object[] { x.i, Kit.Clean(x.t.LabelCap), x.t.MaxCount, x.t.CountToTransfer, x.t.AnyThing.GetStatValue(StatDefOf.Mass) }), 300);
            r["window"] = w.GetType().Name;
            foreach (string p in new[]
            {
                "MassUsage",
                "MassCapacity",
                "TilesPerDay",
                "DaysWorthOfFood"
            }

            )
                r[p] = Kit.Try(() =>
                {
                    object v = w.GetType().GetProperty(p, Any)?.GetValue(w);
                    return v is ValueTuple<float, float> d ? d.Item1 : v;
                });
            return r;
        }

        [Command("load-set", "choose who and what goes {items:[{name or n, count}]}: count 0 removes, -1 means all; then press Accept or Send", "Act")]
        public static object LoadSet(Args a)
        {
            Window w = Loading(out var l);
            var todo = new List<(TransferableOneWay, int)>();
            foreach (object o in Items(a.TryGetValue("items", out object raw) ? raw : throw new ArgumentException("missing items")))
            {
                var it = o as Args ?? throw new ArgumentException("items are objects");
                TransferableOneWay t;
                if (Has(it, "n"))
                {
                    int n = Int(it, "n");
                    t = n >= 0 && n < l.Count ? l[n] : throw new ArgumentException("no item " + n);
                }
                else
                {
                    string name = Text(it, "name") ?? throw new ArgumentException("missing name");
                    var hits = l.Where(x => x.HasAnyThing && (string.Equals(Kit.Clean(x.Label), name, StringComparison.OrdinalIgnoreCase) || x.AnyThing.ThingID == name || x.AnyThing is Pawn p && string.Equals(p.LabelShort, name, StringComparison.OrdinalIgnoreCase))).ToList();
                    if (hits.Count == 0)
                        hits = l.Where(x => x.HasAnyThing && (x.AnyThing.def.defName == name || Kit.Match(name, x.Label))).ToList();
                    t = hits.Count == 1 ? hits[0] : throw new ArgumentException(hits.Count == 0 ? "no item " + name : "several items fit " + name + "; use n from load-list");
                }

                int c = Int(it, "count", -1);
                if (c < 0)
                    c = t.GetMaximumToTransfer();
                var ok = t.CanAdjustTo(c);
                if (!ok.Accepted)
                    throw new ArgumentException(Kit.Clean(t.Label) + ": cannot send " + c + " of " + t.MaxCount);
                todo.Add((t, c));
            }

            // Otherwise the game picks the food and medicine again and overwrites the amounts asked for.
            FieldInfo auto = w.GetType().GetField("autoSelectTravelSupplies", Any);
            if (auto != null && todo.Any(x => !(x.Item1.AnyThing is Pawn)))
                auto.SetValue(w, false);
            foreach (var(t, c)in todo)
                t.AdjustTo(c);
            MethodInfo changed = w.GetType().GetMethod("Notify_TransferablesChanged", Any) ?? w.GetType().GetMethod("CountToTransferChanged", Any);
            if (changed != null && changed.GetParameters().Length == 0)
                changed.Invoke(w, null);
            return LoadList(new Row { ["chosen"] = true });
        }
    }
}
