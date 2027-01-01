using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;

    public static partial class Screens
    {
        static Window Pick(Args a, bool must = true)
        {
            string name = Text(a, "window");
            Window w = name != null ? name.StartsWith("panel:") ? Find.WindowStack.Windows.FirstOrDefault(x => x is ImmediateWindow && NameOf(x) == name) : Open().LastOrDefault(x => x.GetType().Name == name) : Open().LastOrDefault(x => !(x is MainTabWindow_Inspect)) ?? Open().LastOrDefault();
            return w ?? (must ? throw new ArgumentException(name == null ? "no window is open" : "no window " + name + " is open") : (Window)null);
        }

        [Command("windows", "open windows as text: labels, buttons, clickable cards and rows, checkboxes, fields, sliders, menus {window?: only this type, panels?: true also side panels}; works at the main menu", "Read", Menu = true)]
        public static object Windows(Args a) => Watch(Text(a, "window"), null, Bool(a, "panels") ?? Text(a, "window")?.StartsWith("panel:") == true);
        [Command("press", "press a button in an open window {button: its text, or click: text of a clickable card or row, or \"#3\" for the 4th unnamed one; window?, nth?: 0 = first with that text}; answers with the window after it", "Act", Menu = true)]
        public static object PressButton(Args a)
        {
            Window w = Pick(a);
            if (Has(a, "click"))
            {
                string c = Text(a, "click");
                Check(w);
                var here = lastSpots.Where(x => x.win == w).ToList();
                if (here.Count == 0)
                    throw new ArgumentException("read the window with windows first");
                var hits = c.StartsWith("#") && int.TryParse(c.Substring(1), out int k) ? here.Where(x => x.label.Length == 0).Skip(k).Take(1).ToList() : here.Where(x => string.Equals(x.label, c, StringComparison.OrdinalIgnoreCase)).ToList();
                if (hits.Count == 0 && !c.StartsWith("#"))
                    hits = here.Where(x => x.label.Length > 0 && Kit.Match(c, x.label)).ToList();
                int nth = Int(a, "nth", 0);
                if (nth >= hits.Count || hits.Count > 1 && !Has(a, "nth") && hits.Select(x => x.label).Distinct().Count() > 1)
                    throw new ArgumentException(hits.Count == 0 ? "nothing clickable fits " + c : "several fit: " + string.Join(" | ", hits.Take(12).Select(x => x.label)));
                return Watch(null, new Press { Win = w, Kind = "spot", Label = hits[nth].label, Nth = hits[nth].n, At = hits[nth].at });
            }

            string b = Text(a, "button") ?? throw new ArgumentException("missing button or click");
            if (w is Page_SelectStartingSite && !Find.WorldInterface.SelectedTile.Valid && WorldCommands.Picked.Valid && Find.WorldGrid.InBounds(WorldCommands.Picked))
                Find.WorldInterface.SelectedTile = WorldCommands.Picked;
            Check(w);
            return Watch(null, new Press { Win = w, Kind = "button", Label = b, Nth = Int(a, "nth", 0) });
        }

        static void Check(Window w)
        {
            if (w is Dialog_NodeTree t && !(bool)typeof(Dialog_NodeTree).GetProperty("InteractiveNow", Any).GetValue(t))
                throw new InvalidOperationException("the window just opened; try again in a second");
            if (w is Dialog_MessageBox m && !(bool)typeof(Dialog_MessageBox).GetProperty("InteractionDelayExpired", Any).GetValue(m))
                throw new InvalidOperationException("the window just opened; try again in a second");
        }

        [Command("window-set", "tick a box, type in a field, move a slider or scroll in an open window {window?, check?: label, on?: true|false, field?: number from 0, text?, slider?: number from 0, value?, scroll?: number from 0, to?: position, nth?}", "Act", Menu = true)]
        public static object WindowSet(Args a)
        {
            Window w = Pick(a);
            if (Has(a, "check"))
                return Watch(null, new Press { Win = w, Kind = "check", Label = Text(a, "check"), Nth = Int(a, "nth", 0), Value = Bool(a, "on") ?? true });
            if (Has(a, "slider"))
                return Watch(null, new Press { Win = w, Kind = "slider", Label = "slider", Nth = Int(a, "slider"), Value = Kit.Num(a["value"]) });
            if (Has(a, "scroll"))
                return Watch(null, new Press { Win = w, Kind = "scroll", Label = "list", Nth = Int(a, "scroll"), Value = Kit.Num(a["to"]) });
            string text = Text(a, "text") ?? "";
            if (text.Length > 200)
                throw new ArgumentException("at most 200 letters");
            return Watch(null, new Press { Win = w, Kind = "field", Nth = Int(a, "field", 0), Value = text });
        }

        [Command("window-close", "close an open window without choosing {window?}; cancels a menu or a target choice too", "Act", Menu = true)]
        public static object CloseWindow(Args a)
        {
            if (!Has(a, "window") && Current.ProgramState == ProgramState.Playing && (Find.Targeter.IsTargeting || Find.WorldTargeter.IsTargeting))
            {
                Find.Targeter.StopTargeting();
                Find.WorldTargeter.StopTargeting();
                return After();
            }

            Window w = Pick(a);
            if (!w.closeOnCancel && !(w is FloatMenu) && !(w is MainTabWindow))
                throw new InvalidOperationException("this window needs a choice; use press");
            if (w is Dialog_Trade)
            {
                w.Close();
                return After();
            }

            w.Close();
            return After();
        }

        [Command("tab", "open or close a main tab {tab: e.g. Work, Quests, Research, Factions, Ideos, History, or 'none'}; then read it with windows", "Act", Always = true)]
        public static object Tab(Args a)
        {
            string n = Text(a, "tab") ?? throw new ArgumentException("missing tab");
            if (n == "none")
            {
                Find.MainTabsRoot.EscapeCurrentTab(false);
                return After();
            }

            MainButtonDef d = Kit.Def<MainButtonDef>(n, "tab");
            if (d.tabWindowClass == null || d.defName == "Menu")
                throw new ArgumentException(d.defName + " has no tab to open");
            Find.MainTabsRoot.SetCurrentTab(d, false);
            return Watch(null);
        }
    }
}
