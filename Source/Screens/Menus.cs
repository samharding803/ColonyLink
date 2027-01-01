using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using RimWorld.Planet;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    public static partial class Screens
    {
        static List<FloatMenuOption> Options(FloatMenu m) => (List<FloatMenuOption>)typeof(FloatMenu).GetField("options", Any).GetValue(m);
        public static List<object> MenuRows(IEnumerable<FloatMenuOption> o) => o.Where(x => !x.Label.StartsWith("DEV")).Select((x, i) => (object)((x.Disabled ? "(off) " : "") + Kit.Clean(x.Label))).ToList();
        public static FloatMenuOption PickOption(IEnumerable<FloatMenuOption> all, string choose)
        {
            var l = all.Where(x => !x.Label.StartsWith("DEV")).ToList();
            var hits = l.Where(x => string.Equals(Kit.Clean(x.Label), choose, StringComparison.OrdinalIgnoreCase)).ToList();
            if (hits.Count == 0)
                hits = l.Where(x => Kit.Match(choose, Kit.Clean(x.Label))).ToList();
            if (hits.Count > 1 && hits.Count(x => !x.Disabled) == 1)
                hits = hits.Where(x => !x.Disabled).ToList();
            if (l.Count == 0)
                throw new ArgumentException("the game offers nothing to do there");
            if (hits.Count != 1)
                throw new ArgumentException((hits.Count == 0 ? "no option " : "several options fit ") + choose + ": " + string.Join(" | ", MenuRows(hits.Count == 0 ? l : hits)));
            if (hits[0].Disabled)
                throw new ArgumentException("the game does not allow it: " + Kit.Clean(hits[0].Label));
            return hits[0];
        }

        [Command("menu-choose", "choose from the menu that is open now {choose: text or part of it}", "Act", Menu = true)]
        public static object MenuChoose(Args a)
        {
            FloatMenu m = Find.WindowStack.WindowOfType<FloatMenu>() ?? throw new InvalidOperationException("no menu is open");
            FloatMenuOption o = PickOption(Options(m), Text(a, "choose") ?? throw new ArgumentException("missing choose"));
            o.Chosen(m.givesColonistOrders, m);
            Find.WindowStack.TryRemove(m, false);
            return After(new Row { ["chose"] = Kit.Clean(o.Label) });
        }

        [Command("panel", "the tabs of a selected thing, such as Genes, Contents, Log or Storage {id: thing id or zone#number, tab?: name}: without tab it lists them, with tab it opens and reads it; press and window-set then take the window it names", "Read")]
        public static object Panel(Args a)
        {
            object o = Selected(Text(a, "id") ?? throw new ArgumentException("missing id"));
            if (o is WorldObject)
                throw new ArgumentException("this is for things on a map; see world-object");
            CameraJumper.TryHideWorld();
            Find.Selector.ClearSelection();
            Find.Selector.Select(o, false);
            var tabs = ((MainTabWindow_Inspect)MainButtonDefOf.Inspect.TabWindow).CurTabs?.Where(t => t.IsVisible && !t.Hidden).ToList() ?? new List<InspectTabBase>();
            string Name(InspectTabBase t) => Kit.Clean(t.labelKey.Translate());
            string want = Text(a, "tab");
            if (want == null)
                return new Row
                {
                    ["tabs"] = tabs.Select(t => (object)Name(t)).ToList()
                };
            var hit = tabs.FirstOrDefault(t => string.Equals(Name(t), want, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException("tabs: " + string.Join(", ", tabs.Select(Name)));
            InspectPaneUtility.OpenTab(hit.GetType());
            return Watch("panel:235086", null, true);
        }

        // Story and quest windows: the options are read from the window itself.
        [Command("dialog", "answer a story, quest or comms window {choose: option text or part of it}", "Act", Menu = true)]
        public static object Dialog(Args a)
        {
            var d = Find.WindowStack.Windows.OfType<Dialog_NodeTree>().LastOrDefault() ?? throw new InvalidOperationException("no such window is open; use press for others");
            Check(d);
            var node = (DiaNode)typeof(Dialog_NodeTree).GetField("curNode", Any).GetValue(d);
            FieldInfo tf = typeof(DiaOption).GetField("text", Any);
            string T(DiaOption o) => Kit.Clean((string)tf.GetValue(o));
            string want = Text(a, "choose") ?? throw new ArgumentException("missing choose; options: " + string.Join(" | ", node.options.Select(T)));
            var hits = node.options.Where(o => string.Equals(T(o), want, StringComparison.OrdinalIgnoreCase)).ToList();
            if (hits.Count == 0)
                hits = node.options.Where(o => Kit.Match(want, T(o))).ToList();
            if (hits.Count != 1)
                throw new ArgumentException("options: " + string.Join(" | ", node.options.Select(T)));
            if (hits[0].disabled)
                throw new ArgumentException("the game does not allow it: " + hits[0].disabledReason);
            string chose = T(hits[0]);
            hits[0].dialog = d;
            typeof(DiaOption).GetMethod("Activate", Any).Invoke(hits[0], null);
            var r = new Row
            {
                ["chose"] = chose
            };
            var next = Find.WindowStack.Windows.OfType<Dialog_NodeTree>().LastOrDefault();
            if (next != null)
            {
                node = (DiaNode)typeof(Dialog_NodeTree).GetField("curNode", Any).GetValue(next);
                r["text"] = Kit.Clean(node.text);
                r["options"] = node.options.Select(o => (object)((o.disabled ? "(off) " : "") + T(o))).ToList();
            }

            return After(r);
        }

        // ---- right-click menu of a pawn on the map ----
        static List<FloatMenuOption> RightClick(Args a, out List<Pawn> who)
        {
            who = Kit.People(a);
            Map map = who[0].MapHeld ?? throw new ArgumentException("not on a map");
            if (map != Find.CurrentMap)
                Current.Game.CurrentMap = map;
            Thing on = Has(a, "on") ? Kit.Get(Text(a, "on")) : null;
            IntVec3 c = on?.PositionHeld ?? Kit.Cell(a, map);
            Find.Selector.ClearSelection();
            foreach (Pawn p in who)
                Find.Selector.Select(p, false);
            return FloatMenuMakerMap.GetOptions(who, c.ToVector3Shifted(), out FloatMenuContext _);
        }

        [Command("menu", "the right-click menu of a pawn {id or ids, on?: thing id, or x,z}: everything that pawn can be told to do there", "Read")]
        public static object Menu(Args a) => MenuRows(RightClick(a, out _));
        [Command("order", "choose from a pawn's right-click menu {id or ids, on?: thing id, or x,z, choose: text or part of it}: rescue, capture, tend, prioritize work, use, pick up, trade, enter and so on; queue?: true adds it after what they do now", "Act")]
        public static object Order(Args a)
        {
            if (Coop.On)
            {
                foreach (Pawn p in Kit.People(a))
                    Coop.Check(Kit.Commanded(p).Map, p);
                if (Has(a, "on"))
                    Coop.Check(Kit.Get(Text(a, "on")));
            }

            var opts = RightClick(a, out var who);
            FloatMenuOption o = PickOption(opts, Text(a, "choose") ?? throw new ArgumentException("missing choose; options: " + string.Join(" | ", MenuRows(opts))));
            string label = Kit.Clean(o.Label);
            var before = who.ToDictionary(p => p, p => (p.CurJob, p.jobs?.jobQueue.Count));
            Queued(Bool(a, "queue") ?? false, () => o.Chosen(true, null));
            if (who.Count() == 1 && Said.Refusal() is string no)
                throw new InvalidOperationException("the game refused \"" + label + "\": " + no);
            // In multiplayer the order comes back from the host a moment later, so there is nothing to see yet.
            if (Coop.On)
                return After(new Row { ["chose"] = label, ["next"] = "sent to all players; look at the pawn to see what they do" });
            // Some choices open a window or a target instead; otherwise a person without a new job did not take the order.
            var idle = Find.Targeter.IsTargeting || Open().Any(w => !(w is MainTabWindow)) ? new List<object>() : who.Where(p => p.Spawned && p.CurJob == before[p].Item1 && p.jobs?.jobQueue.Count == before[p].Item2).Select(p => (object)p.LabelShort).ToList();
            return After(new Row { ["chose"] = label, ["noNewJob"] = idle.Count > 0 ? idle : null, ["now"] = who.Take(5).ToDictionary(p => p.LabelShort, p => Kit.Try(() => p.GetJobReport())) });
        }
    }
}
