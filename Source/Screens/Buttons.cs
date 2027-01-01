using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    public static partial class Screens
    {
        // ---- the buttons at the bottom of the screen for a selected thing ----
        static object Selected(string id)
        {
            if (id.StartsWith("zone@"))
            {
                var p = id.Substring(5).Split(',');
                return CurrentMap().zoneManager.ZoneAt(new IntVec3(int.Parse(p[0]), 0, int.Parse(p[1]))) ?? throw new ArgumentException("no zone there");
            }

            if (id.StartsWith("world:"))
            {
                int n = int.Parse(id.Substring(6));
                return Find.WorldObjects.AllWorldObjects.FirstOrDefault(o => o.ID == n) ?? throw new ArgumentException("no world object " + n);
            }

            return Kit.Get(id);
        }

        static List<Gizmo> Gizmos(object o)
        {
            // Selecting first matters: some buttons only show for the selected thing.
            if (o is WorldObject w)
            {
                Find.WorldSelector.ClearSelection();
                Find.WorldSelector.Select(w, false);
                return w.GetGizmos().Where(Fine).ToList();
            }

            Find.Selector.ClearSelection();
            Find.Selector.Select(o, false);
            var all = o is Thing t ? t.GetGizmos() : ((ISelectable)o).GetGizmos();
            return all.Where(Fine).ToList();
        }

        static List<Gizmo> GizmosOf(List<object> l)
        {
            Find.Selector.ClearSelection();
            foreach (object o in l)
                Find.Selector.Select(o, false);
            return (l[0] is Thing t ? t.GetGizmos() : ((ISelectable)l[0]).GetGizmos()).Where(Fine).ToList();
        }

        static bool Fine(Gizmo g) => g.Visible && !Label(g).StartsWith("DEV") && !Label(g).StartsWith("Dev:");
        static string Label(Gizmo g) => g is Command c ? Kit.Clean(c.LabelCap) ?? c.GetType().Name.Replace("Command_", "") : g.GetType().Name;
        [Command("gizmos", "the command buttons of a thing, zone or world object {id: thing id, zone#number or world:<id>, full?: with descriptions}", "Read")]
        public static object GizmoList(Args a)
        {
            bool full = Bool(a, "full") ?? false;
            return Gizmos(Selected(Text(a, "id") ?? throw new ArgumentException("missing id"))).Select(g =>
            {
                var r = new Row
                {
                    ["label"] = Label(g)
                };
                if (g is Command_Toggle t)
                    r["on"] = t.isActive();
                if (g.Disabled)
                    r["off"] = Kit.Clean(g.disabledReason) ?? "not now";
                if (full && g is Command c)
                    r["about"] = Kit.Clean(c.Desc);
                return (object)r;
            }).ToList();
        }

        [Command("gizmo", "press a command button {id or ids, button: its label, nth?, together?: true selects all ids and presses once, for buttons that need several things selected, right?: true for the right-click menu, choose?: pick from the menu it opens, target?: {id} or {x,z}}; psycasts, shuttles, pods, graves, turrets, rituals, mechs and more", "Act")]
        public static object GizmoPress(Args a)
        {
            string want = Text(a, "button") ?? throw new ArgumentException("missing button");
            var ids = Kit.Names(a);
            int did = 0;
            Row last = null;
            // Some buttons work on everything that is selected, such as linking shelves. They need all of it selected and one press.
            bool together = Bool(a, "together") ?? (ids.Count > 1 && string.Equals(want, Kit.Clean("LinkStorageSettings".Translate()), StringComparison.OrdinalIgnoreCase));
            List<object> whole = together ? ids.Select(Selected).ToList() : null;
            if (whole != null && whole.Any(o => o is WorldObject))
                throw new ArgumentException("together works on things and zones of one map");
            if (Coop.On)
                foreach (string id in ids)
                    if (Selected(id) is Thing t)
                        Coop.Check(t.MapHeld, t);
                    else if (Selected(id) is WorldObject)
                        throw new InvalidOperationException("in multiplayer the buttons of world objects are left to the player");
            foreach (string id in together ? ids.Take(1) : ids)
            {
                var all = together ? GizmosOf(whole) : Gizmos(Selected(id));
                var hits = all.Where(g => string.Equals(Label(g), want, StringComparison.OrdinalIgnoreCase)).ToList();
                if (hits.Count == 0)
                    hits = all.Where(g => Kit.Match(want, Label(g))).ToList();
                int nth = Int(a, "nth", 0);
                if (hits.Count == 0 || nth >= hits.Count || hits.Count > 1 && !Has(a, "nth") && hits.Select(Label).Distinct().Count() > 1)
                    throw new ArgumentException(id + " has these buttons: " + string.Join(" | ", all.Select(Label)) + (did > 0 ? "; done for " + did + " before this one" : ""));
                Gizmo g2 = hits[nth];
                if (g2.Disabled)
                    throw new ArgumentException("the game does not allow it: " + (Kit.Clean(g2.disabledReason) ?? "not now"));
                if (Bool(a, "right") == true)
                {
                    var o = g2.RightClickFloatMenuOptions.ToList();
                    if (o.Count == 0)
                        throw new ArgumentException("no right-click menu");
                    Find.WindowStack.Add(new FloatMenu(o));
                }
                else
                {
                    Event was = Event.current;
                    try
                    {
                        Event.current = new Event
                        {
                            type = EventType.MouseUp,
                            button = 0
                        };
                        g2.ProcessInput(Event.current);
                    }
                    finally
                    {
                        Event.current = was;
                    }
                }

                did++;
                if (Has(a, "choose"))
                    MenuChoose(new Row { ["choose"] = a["choose"] });
                if (Has(a, "target"))
                {
                    var ta = (Args)a["target"];
                    last = (Row)(Find.WorldTargeter.IsTargeting || Find.TilePicker.Active ? WorldTarget(ta) : Target(ta));
                }
            }

            return After(last ?? new Row { ["pressed"] = did });
        }
    }
}
