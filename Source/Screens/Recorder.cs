using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using UnityEngine;
using Verse;

namespace ColonyLink
{
    using Row = Dictionary<string, object>;

    // Reads any game window as text and presses its buttons, the way a player would. While nobody asks, the hooks do nothing.
    public static partial class Screens
    {
        sealed class Part
        {
            public Window Win;
            public string Kind, Label;
            public object Value;
            public bool Off;
            public Rect At;
        }

        sealed class Press
        {
            public Window Win;
            public string Kind, Label;
            public int Nth, Seen;
            public object Value;
            public bool Did;
            public Rect At;
        }

        static readonly List<Part> parts = new List<Part>();
        static readonly BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        static bool live, hooked;
        static Press press;
        static int startFrame, painted;
        // The game draws hundreds of labels a second, so its drawing code is left alone until a window is read for the first time.
        static bool tried;
        static void NeedHooks()
        {
            if (hooked)
                return;
            if (!tried)
            {
                tried = true;
                try
                {
                    Hook();
                }
                catch (Exception e)
                {
                    Note.Warn("[Colony Link] Reading game windows is off: " + e);
                }
            }

            if (!hooked)
                throw new InvalidOperationException("reading game windows does not work with this game version; see errors");
        }

        public static void Hook()
        {
            Type w = typeof(Widgets), r = typeof(Rect);
            MethodInfo M(string name, params Type[] t) => w.GetMethod(name, Any, null, t, null) ?? throw new MissingMethodException("Widgets." + name);
            MethodInfo Own(string name) => typeof(Screens).GetMethod(name, Any);
            Hooks.After(w.GetMethods(Any).Single(m => m.Name == "ButtonTextWorker"), Own(nameof(OnButton)));
            Hooks.After(M("Label", r, typeof(string)), Own(nameof(OnLabel)));
            Hooks.After(M("Label", r, typeof(TaggedString)), Own(nameof(OnTagged)));
            foreach (MethodInfo m in w.GetMethods(Any).Where(m => m.Name == "CheckboxLabeled"))
                Hooks.After(m, Own(nameof(OnCheck)));
            foreach (MethodInfo m in w.GetMethods(Any).Where(m => m.Name == "RadioButtonLabeled"))
                Hooks.After(m, Own(nameof(OnRadio)));
            Hooks.After(M("TextField", r, typeof(string)), Own(nameof(OnText)));
            foreach (MethodInfo m in w.GetMethods(Any).Where(m => m.Name == "ButtonImage" && m.GetParameters().Any(p => p.Name == "tooltip") && m.GetParameters().Any(p => p.Name == "mouseoverColor")))
                Hooks.After(m, Own(nameof(OnImage)));
            Hooks.After(M("ButtonInvisible", r, typeof(bool)), Own(nameof(OnSpot)));
            Hooks.Before(w.GetMethods(Any).Single(m => m.Name == "BeginScrollView"), Own(nameof(OnScroll)));
            Hooks.After(w.GetMethods(Any).Single(m => m.Name == "HorizontalSlider" && m.ReturnType == typeof(float)), Own(nameof(OnSlider)));
            Hooks.After(typeof(KeyBindingDef).GetProperty("IsDownEvent").GetMethod, Own(nameof(OnKey)));
            MethodInfo landing = typeof(Page_SelectStartingSite).GetMethod("ExtraOnGUI", Any);
            Hooks.Before(landing, Own(nameof(OnOutside)));
            Hooks.After(landing, Own(nameof(OnOutsideDone)));
            Hooks.After(typeof(WindowStack).GetMethod("WindowStackOnGUI"), Own(nameof(OnPainted)));
            Hooks.Before(typeof(Targeter).GetMethod("CurrentTargetUnderMouse", Any), Own(nameof(OnTarget)));
            Hooks.Before(typeof(WorldTargeter).GetMethod("CurrentTargetUnderMouse", Any), Own(nameof(OnWorldTarget)));
            hooked = true;
        }

        static bool Painting => live && Event.current != null && Event.current.type == EventType.Repaint;
        // The landing page draws its buttons outside of any window.
        static Window outside;
        static Window Now => Find.WindowStack?.currentlyDrawnWindow ?? outside;
        static void OnOutside(Window __instance) => outside = __instance;
        static void OnOutsideDone() => outside = null;

        // These windows are the player's own: game options, mod lists, saves and developer tools.
        static bool Private(Window w)
        {
            if (w == null)
                return true;
            string ns = w.GetType().Namespace ?? "", n = w.GetType().Name;
            return ns.StartsWith("LudeonTK") || ns == "ColonyLink" || w.ID == -ChatWindow.ButtonId || w is Dialog_ModSettings || w is Dialog_Options || w is Dialog_FileList || w is Page_ModsConfig || n.Contains("Debug") || n.Contains("DevPalette");
        }

        static void Add(string kind, string label, object value, bool off, Rect at = default)
        {
            Window w = Now;
            if (Private(w) || parts.Count > 3000)
                return;
            label = Kit.Clean(label);
            if (kind == "text")
            {
                if (label == null)
                    return;
                Part l = parts.Count > 0 ? parts[parts.Count - 1] : null;
                if (l != null && l.Win == w && l.Label == label)
                    return;
            }

            if (label != null && label.StartsWith("DEV"))
                return;
            parts.Add(new Part { Win = w, Kind = kind, Label = label, Value = value, Off = off, At = at });
        }

        static bool Hit(string kind, string label)
        {
            Press p = press;
            if (p == null || p.Did || p.Kind != kind || Now != p.Win)
                return false;
            label = Kit.Clean(label);
            if (label != null && label.StartsWith("DEV") || !(kind == "field" || kind == "scroll" || kind == "slider" || string.Equals(label, p.Label, StringComparison.OrdinalIgnoreCase)) || p.Seen++ != p.Nth)
                return false;
            p.Did = true;
            return true;
        }

        static void OnButton(string label, bool active, ref Widgets.DraggableResult __result)
        {
            if (!Painting)
                return;
            Add("button", label, null, !active);
            if (active && Hit("button", label))
                __result = Widgets.DraggableResult.Pressed;
        }

        // A picture button without a tip is known by the name of its picture.
        static void OnImage(string tooltip, Texture2D tex, ref bool __result)
        {
            if (!Painting)
                return;
            if (string.IsNullOrEmpty(tooltip))
            {
                if (tex == null || string.IsNullOrEmpty(tex.name))
                    return;
                tooltip = "[" + tex.name + "]";
            }

            Add("button", tooltip, null, false);
            if (Hit("button", tooltip))
                __result = true;
        }

        static void OnLabel(Rect rect, string label)
        {
            if (Painting)
                Add("text", label, null, false, rect);
        }

        static void OnTagged(Rect rect, TaggedString label)
        {
            if (Painting)
                Add("text", label.Resolve(), null, false, rect);
        }

        // Cards, list rows and tabs are bare clickable places. They are named after the text drawn inside them.
        static readonly Dictionary<Window, int> spots = new Dictionary<Window, int>();
        static void OnSpot(Rect butRect, ref bool __result)
        {
            Window w = Now;
            if (!Painting || Private(w))
                return;
            spots.TryGetValue(w, out int n);
            spots[w] = n + 1;
            Add("spot", null, n, false, butRect);
            Press p = press;
            if (p != null && !p.Did && p.Kind == "spot" && p.Win == w && p.Nth == n && p.At == butRect)
            {
                p.Did = true;
                __result = true;
            }
        }

        static void OnScroll(Rect outRect, ref Vector2 scrollPosition, Rect viewRect)
        {
            if (!Painting)
                return;
            if (viewRect.height > outRect.height + 1f)
                Add("scroll", null, Mathf.RoundToInt(scrollPosition.y) + " of " + Mathf.RoundToInt(viewRect.height - outRect.height), false);
            else
                return;
            if (Hit("scroll", null))
                scrollPosition.y = Mathf.Clamp(Convert.ToSingle(press.Value), 0f, viewRect.height - outRect.height);
        }

        static void OnSlider(float value, float min, float max, string label, ref float __result)
        {
            if (!Painting)
                return;
            Add("slider", label, value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " (" + min + " to " + max + ")", false);
            if (Hit("slider", null))
                __result = Mathf.Clamp(Convert.ToSingle(press.Value), min, max);
        }

        // Holds the game's own "add to the queue" key for the length of one order.
        static bool queueing;
        static void OnKey(KeyBindingDef __instance, ref bool __result)
        {
            if (queueing && __instance == KeyBindingDefOf.QueueOrder)
                __result = true;
        }

        public static void Queued(bool queue, Action run)
        {
            if (!queue)
            {
                run();
                return;
            }

            NeedHooks();
            Event was = Event.current;
            try
            {
                queueing = true;
                run();
            }
            finally
            {
                queueing = false;
                Event.current = was;
            }
        }

        static void OnCheck(string label, ref bool checkOn, bool disabled)
        {
            if (!Painting)
                return;
            Add("check", label, checkOn, disabled);
            if (!disabled && Hit("check", label))
                checkOn = Convert.ToBoolean(press.Value);
        }

        static void OnRadio(string labelText, bool chosen, bool disabled, ref bool __result)
        {
            if (!Painting)
                return;
            Add("check", labelText, chosen, disabled);
            if (!disabled && Hit("check", labelText))
                __result = true;
        }

        static void OnText(ref string __result)
        {
            if (!Painting)
                return;
            Add("field", null, __result, false);
            if (Hit("field", null))
                __result = press.Value.ToString();
        }

        // The game lists its windows here and draws them a moment later in the same frame, so recording goes on until the next frame starts.
        static void OnPainted()
        {
            if (Painting)
                painted++;
        }

        static IEnumerable<Window> Open() => Find.WindowStack.Windows.Where(w => !Private(w) && !(w is ImmediateWindow) && !(w is MainTabWindow_Inspect && Current.ProgramState == ProgramState.Playing && Find.Selector.SelectedObjects.Count == 0));
        public static void Leave()
        {
            lastSpots.Clear();
            if (!live)
            {
                parts.Clear();
                spots.Clear();
            }
        }

        static string NameOf(Window w) => w is ImmediateWindow ? "panel:" + Math.Abs(w.ID) : w.GetType().Name;
        // The clickable places of the last look, so a click by name finds the same place again.
        static List<(Window win, int n, Rect at, string label)> lastSpots = new List<(Window, int, Rect, string)>();
        static List<(Window, int, Rect, string)> Spots()
        {
            var l = new List<(Window, int, Rect, string)>();
            foreach (var g in parts.GroupBy(p => p.Win))
            {
                var words = g.Where(p => p.Kind == "text").ToList();
                var other = new HashSet<string>(g.Where(p => p.Kind == "button" || p.Kind == "check").Select(p => p.Label));
                foreach (Part s in g.Where(p => p.Kind == "spot"))
                {
                    if (s.At.width < 4f || s.At.height < 4f)
                        continue;
                    string label = string.Join(" / ", words.Where(t => s.At.Contains(t.At.center) && t.At.height <= s.At.height + 8f).Select(t => t.Label).Distinct().Take(4)).Replace("\n", " ");
                    if (label.Length > 90)
                        label = label.Substring(0, 90) + "…";
                    if (label.StartsWith("DEV") || other.Contains(label))
                        continue;
                    l.Add((g.Key, (int)s.Value, s.At, label));
                }
            }

            return l;
        }

        // Repaints once while recording, then describes what is on screen.
        static Later Watch(string only, Press p = null, bool panels = false)
        {
            NeedHooks();
            panels |= p != null && p.Win is ImmediateWindow;
            parts.Clear();
            spots.Clear();
            press = p;
            live = true;
            painted = 0;
            startFrame = Time.frameCount;
            int phase = p == null ? 1 : 0;
            return new Later(() =>
            {
                if (live && painted == 0)
                    return null; // recording, but nothing is drawn yet
                live = false;
                if (phase == 0)
                {
                    if (!p.Did)
                    {
                        press = null;
                        throw new ArgumentException("that " + p.Kind + " is not on the window now: " + (p.Label ?? "field"));
                    }

                    phase = 1;
                    press = null;
                    painted = 0;
                    startFrame = Time.frameCount;
                    return null;
                }

                if (phase == 1)
                {
                    if (Time.frameCount < startFrame + 2)
                        return null;
                    parts.Clear();
                    spots.Clear();
                    painted = 0;
                    live = true;
                    phase = 2;
                    return null;
                }

                lastSpots = Spots();
                Row shown = Describe(only, panels);
                parts.Clear();
                spots.Clear();
                return shown; // do not hold on to closed windows
            }, 60, () =>
            {
                live = false;
                press = null;
            });
        }

        static Row Describe(string only, bool panels)
        {
            var list = new List<object>();
            IEnumerable<Window> all = Open();
            if (panels)
                all = all.Concat(parts.Select(x => x.Win).Where(x => x is ImmediateWindow).Distinct());
            foreach (Window w in all.Reverse())
            {
                string name = NameOf(w);
                if (only != null && name != only)
                    continue;
                var row = new Row
                {
                    ["window"] = name
                };
                if (!string.IsNullOrEmpty(w.optionalTitle))
                    row["title"] = w.optionalTitle;
                if (w is FloatMenu fm)
                    row["menu"] = MenuRows(Options(fm));
                else
                {
                    var mine = parts.Where(x => x.Win == w).ToList();
                    var buttons = new HashSet<string>(mine.Where(x => x.Kind == "button" || x.Kind == "check").Select(x => x.Label));
                    List<object> Of(string kind, Func<Part, object> f)
                    {
                        var l = mine.Where(x => x.Kind == kind).Select(f).ToList();
                        return l.Count == 0 ? null : l;
                    }

                    // Text that is part of a clickable place is listed there already.
                    var named = lastSpots.Where(x => x.win == w && x.label.Length > 0).ToList();
                    row["text"] = Of("text", x => buttons.Contains(x.Label) || string.IsNullOrEmpty(x.Label) || named.Any(n => x.Label.Length < 60 && n.label.Contains(x.Label) && n.at.Contains(x.At.center)) ? null : x.Label)?.Where(x => x != null).Distinct().ToList();
                    row["checks"] = Of("check", x => new Row { ["label"] = x.Label, ["on"] = x.Value, ["off"] = x.Off ? (object)true : null });
                    row["fields"] = Of("field", x => x.Value);
                    row["sliders"] = Of("slider", x => (x.Label == null ? "" : x.Label + ": ") + x.Value);
                    row["scroll"] = Of("scroll", x => x.Value);
                    var here = lastSpots.Where(x => x.win == w).ToList();
                    var names = here.Where(x => x.label.Length > 0).Select(x => (object)x.label).Distinct().ToList();
                    if (names.Count > 0)
                        row["clickable"] = names.Count > 80 ? names.Take(80).Append("and " + (names.Count - 80) + " more") : names;
                    int bare = here.Count(x => x.label.Length == 0);
                    if (bare > 0)
                        row["unnamed"] = bare;
                    row["buttons"] = Of("button", x => x.Off ? x.Label + " (off)" : x.Label);
                }

                list.Add(row);
            }

            var r = new Row
            {
                ["windows"] = list
            };
            Pending(r);
            return r;
        }

        // What the game is waiting for after an order: a target, a menu or a window.
        public static void Pending(Row r)
        {
            if (Current.ProgramState != ProgramState.Playing)
                return;
            if (Find.Targeter.IsTargeting)
                r["waitingFor"] = "target";
            else if (Find.WorldTargeter.IsTargeting)
                r["waitingFor"] = "world-target";
            else if (Find.TilePicker.Active)
                r["waitingFor"] = "world-target (pick a tile)";
        }

        public static Row After(Row r = null)
        {
            r = r ?? new Row
            {
                ["done"] = true
            };
            Pending(r);
            FloatMenu m = Find.WindowStack.WindowOfType<FloatMenu>();
            if (m != null)
                r["menu"] = MenuRows(Options(m));
            var others = Open().Where(w => !(w is FloatMenu) && !(w is MainTabWindow)).Select(w => (object)w.GetType().Name).ToList();
            if (others.Count > 0)
                r["windowsOpen"] = others;
            return r;
        }

        static bool taken; // the game asked for the target, so the click went through
    }
}
