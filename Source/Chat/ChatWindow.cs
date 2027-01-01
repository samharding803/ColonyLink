using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace ColonyLink
{
    public sealed class ChatWindow : Window
    {
        public static bool Bottom;
        static string draft = "";
        static Vector2 scroll;
        bool focus = true;
        // The game ignores its hotkeys while a search box has the focus. The text field borrows the name of one,
        // so writing does not move the map or press buttons, and the mouse stays free to look around.
        static readonly QuickSearchWidget keys = new QuickSearchWidget();
        static readonly string Field = (string)typeof(QuickSearchWidget).GetField("controlName", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(keys) ?? "ColonyLinkChat";
        // Only named, never drawn: the window would otherwise show it as a second box.
        public override QuickSearchWidget CommonSearchWidget => Find.WindowStack.currentlyDrawnWindow == this ? null : keys;
        public ChatWindow()
        {
            layer = Find.WindowStack.AnyWindowAbsorbingAllInput ? WindowLayer.Super : WindowLayer.GameUI;
            draggable = true;
            resizeable = true;
            doCloseX = true;
            closeOnAccept = false;
            closeOnCancel = false;
            closeOnClickedOutside = false;
            absorbInputAroundWindow = false;
            preventCameraMotion = false;
            forcePause = false;
            onlyOneOfTypeAllowed = true;
            soundAppear = null;
            soundClose = null;
        }

        public override Vector2 InitialSize => new Vector2(380f, 420f);

        // Minimized, the window is a small bar that shows what the assistant is doing.
        static bool Small { get => LinkMod.Settings.chatSmall; set => LinkMod.Settings.chatSmall = value; }
        static readonly Vector2 BarSize = new Vector2(250f, 40f), Least = new Vector2(300f, 220f);
        static ChatPanels.Panel open; // the part with switches that is folded out
        static float PanelHeight => ChatPanels.Height(open);
        static float LeastHeight => Least.y + PanelHeight;
        Rect? next; // a new size waits for the next draw, because the game sets the size again after drawing
        public static bool Reading => !Small && Find.WindowStack.WindowOfType<ChatWindow>() != null;
        protected override float Margin => Small ? 8f : 18f;

        // The right top corner stays where it is, so the button stays under the mouse.
        static Rect From(Rect full) => OnScreen(Small ? new Rect(full.xMax - BarSize.x, full.y, BarSize.x, BarSize.y) : full);

        static Rect OnScreen(Rect r)
        {
            r.width = Mathf.Min(r.width, UI.screenWidth);
            r.height = Mathf.Min(r.height, UI.screenHeight);
            r.x = Mathf.Clamp(r.x, 0f, UI.screenWidth - r.width);
            r.y = Mathf.Clamp(r.y, 0f, UI.screenHeight - r.height);
            return r;
        }

        // The full-size window, also while it is minimized.
        Rect Full()
        {
            LinkSettings s = LinkMod.Settings;
            return Small ? new Rect(windowRect.xMax - s.chatW, windowRect.y, s.chatW, s.chatH) : windowRect;
        }

        void Keep()
        {
            LinkSettings s = LinkMod.Settings;
            Rect f = Full();
            if (f == new Rect(s.chatX, s.chatY, s.chatW, s.chatH))
                return;
            s.chatX = f.x;
            s.chatY = f.y;
            s.chatW = f.width;
            s.chatH = f.height;
            s.Write();
        }

        protected override void SetInitialSizeAndPosition()
        {
            base.SetInitialSizeAndPosition();
            LinkSettings s = LinkMod.Settings;
            if (s.chatW < Least.x || s.chatH < Least.y)
            {
                s.chatW = InitialSize.x;
                s.chatH = InitialSize.y;
                s.chatX = UI.screenWidth - InitialSize.x - 180f;
                s.chatY = UI.screenHeight - InitialSize.y - 60f;
            }

            resizeable = !Small;
            windowRect = From(new Rect(s.chatX, s.chatY, s.chatW, s.chatH));
        }

        /// <summary>Puts the open window where the settings say, after they were changed from outside.</summary>
        public static void Place()
        {
            if (Find.WindowStack.WindowOfType<ChatWindow>() is not ChatWindow w)
                return;
            w.SetInitialSizeAndPosition();
            w.next = w.windowRect;
        }

        void Resize(bool small)
        {
            Rect full = Full();
            Keep();
            Small = small;
            resizeable = !small;
            next = From(full);
            LinkMod.Settings.Write();
            UI.UnfocusCurrentControl();
            if (small)
                return;
            Chat.Unread = 0;
            Bottom = true;
            focus = true;
        }

        public override void WindowOnGUI()
        {
            if (next != null)
            {
                windowRect = next.Value;
                next = null;
            }
            else if (!Small && (windowRect.width < Least.x || windowRect.height < LeastHeight))
                windowRect = OnScreen(new Rect(windowRect.x, windowRect.y, Mathf.Max(windowRect.width, Least.x), Mathf.Max(windowRect.height, LeastHeight)));
            base.WindowOnGUI();
            if (next == null && Event.current.type == EventType.Repaint && !Input.GetMouseButton(0))
                Keep(); // moved or resized, and the mouse let go
        }

        public override void PostOpen()
        {
            base.PostOpen();
            if (!Small)
                Chat.Unread = 0;
            Bottom = true;
        }

        public override void PreClose()
        {
            base.PreClose();
            Keep();
        }

        // Next to the X in the corner.
        protected override void LateWindowOnGUI(Rect inRect)
        {
            var at = new Rect(windowRect.width - 46f, 4f, 18f, 18f);
            TooltipHandler.TipRegion(at, Small ? "Expand the chat" : "Minimize the chat");
            if (Widgets.ButtonImage(at, Small ? TexButton.Plus : TexButton.Minus))
                Resize(!Small);
        }

        void Bar(Rect r)
        {
            string state = Chat.State;
            Verse.Text.Font = GameFont.Small;
            Verse.Text.Anchor = TextAnchor.MiddleLeft;
            GUI.color = Chat.Unread > 0 ? new Color(0.65f, 0.85f, 1f) : state == "Thinking" ? Color.yellow : state == "Listening" ? Color.green : Color.gray;
            Widgets.Label(new Rect(r.x + 2f, r.y, r.width - 46f, r.height), Chat.With + ": " + (Chat.Unread > 0 ? Chat.Unread + " new" : state == "Thinking" ? "working on it..." : state == "Listening" ? "listening" : state == "Starting" ? "starting..." : "chat"));
            GUI.color = Color.white;
            Verse.Text.Anchor = TextAnchor.UpperLeft;
        }

        public override void DoWindowContents(Rect r)
        {
            if (Small)
            {
                preventCameraMotion = forceCatchAcceptAndCancelEventEvenIfUnfocused = false;
                Chat.Tell(ChatHelper.Problem());
                Bar(r);
                return;
            }

            bool typing = GUI.GetNameOfFocusedControl() == Field;
            // Otherwise Enter and Escape would go to the window behind, and close a trade.
            forceCatchAcceptAndCancelEventEvenIfUnfocused = typing;
            // The wheel scrolls the chat only while the mouse is over it; anywhere else it moves the map.
            preventCameraMotion = windowRect.Contains(UI.MousePositionOnUIInverted);
            if (typing && OriginalEventUtility.EventType == EventType.MouseDown && !preventCameraMotion)
            {
                UI.UnfocusCurrentControl();
                typing = forceCatchAcceptAndCancelEventEvenIfUnfocused = false;
            }

            if (typing && Event.current.type == EventType.KeyDown && (Event.current.keyCode == KeyCode.Return || Event.current.keyCode == KeyCode.KeypadEnter))
            {
                Send();
                Event.current.Use();
            }

            Verse.Text.Font = GameFont.Small;
            Switch(new Rect(r.x, r.y, 190f, 24f));
            if (Current.ProgramState != ProgramState.Playing && open == ChatPanels.Panel.Colony)
                open = ChatPanels.Panel.None;
            if (Current.ProgramState == ProgramState.Playing)
                Fold(new Rect(r.xMax - 70f, r.y + 4f, 70f, 21f), "Colony", ChatPanels.Panel.Colony);
            Fold(new Rect(r.xMax - 70f, r.y + 25f, 70f, 21f), "Alerts", ChatPanels.Panel.Alerts);
            Fold(new Rect(r.xMax - 144f, r.y + 25f, 70f, 21f), "Usage", ChatPanels.Panel.Usage);
            Chat.Tell(ChatHelper.Problem());
            string state = Chat.State;
            Verse.Text.Font = GameFont.Tiny;
            bool trouble = state != "Thinking" && Lookout.Open;
            if (trouble)
            {
                var ask = new Rect(r.x, r.y + 26f, 80f, 20f);
                TooltipHandler.TipRegion(ask, "Ask " + Chat.With + " what to do about the last warnings. This uses your plan; the warnings themselves do not.");
                if (Widgets.ButtonText(ask, "Ask advice"))
                    Chat.FromPlayer("What should I do about this trouble?");
            }

            float from = trouble ? 86f : 0f;
            GUI.color = state == "Listening" ? Color.green : state == "Thinking" ? Color.yellow : Color.gray;
            Widgets.Label(new Rect(r.x + from, r.y + 26f, r.width - 148f - from, 20f), trouble && state == "Not connected" ? "" : state == "Listening" ? "Listening" : state == "Thinking" ? "Working on it..." : state == "Starting" ? "Starting..." : LinkMod.Settings.autoHelper ? "Write something to start the chat." : "Not connected. Start the chat helper on this computer.");
            GUI.color = Color.white;
            Verse.Text.Font = GameFont.Small;
            float top = 48f + PanelHeight;
            if (open != ChatPanels.Panel.None)
                ChatPanels.Draw(open, new Rect(r.x, r.y + 48f, r.width, PanelHeight - 4f));
            var box = new Rect(r.x, r.y + top, r.width, r.height - top - 36f);
            Widgets.DrawMenuSection(box);
            float w = box.width - 28f, h = 0f;
            foreach (Chat.Line l in Chat.Lines)
                h += Measure(l, w) + 6f;
            var view = new Rect(0f, 0f, w, Mathf.Max(h, box.height - 8f));
            if (Bottom && Event.current.type == EventType.Repaint)
            {
                scroll.y = Mathf.Max(0f, h - box.height + 12f);
                Bottom = false;
            }

            Rect inner = box.ContractedBy(4f);
            Widgets.BeginScrollView(inner, ref scroll, view);
            float y = 0f;
            foreach (Chat.Line l in Chat.Lines)
            {
                float lh = Measure(l, w);
                if (y + lh < scroll.y || y > scroll.y + inner.height)
                {
                    y += lh + 6f;
                    continue;
                }

                GUI.color = l.Mine ? Color.white : new Color(0.65f, 0.85f, 1f);
                Widgets.Label(new Rect(2f, y, w, lh), l.Shown);
                y += lh + 6f;
            }

            GUI.color = Color.white;
            Widgets.EndScrollView();
            var line = new Rect(r.x, r.yMax - 30f, r.width - 76f, 30f);
            const int Longest = 6000;
            GUI.SetNextControlName(Field);
            // The box is one line and drops line breaks, which glues pasted lines together, so they become spaces for the paste only.
            string clip = Event.current.type == EventType.KeyDown && (Event.current.control || Event.current.command) || Event.current.type == EventType.ExecuteCommand ? GUIUtility.systemCopyBuffer : null;
            bool lines = clip != null && clip.IndexOf('\n') >= 0;
            if (lines)
                GUIUtility.systemCopyBuffer = clip.Replace("\r", "").Replace("\n", " ");
            string typed = draft;
            draft = Widgets.TextField(line, draft);
            if (lines && GUIUtility.systemCopyBuffer == clip.Replace("\r", "").Replace("\n", " "))
                GUIUtility.systemCopyBuffer = clip;
            if (draft.Length > Longest)
            {
                draft = draft.Substring(0, Longest);
                if (typed.Length < Longest)
                    Chat.Tell("That message was longer than " + Longest + " letters, so the end was cut off.");
            }
            if (focus)
            {
                GUI.FocusControl(Field);
                focus = false;
            }

            if (Widgets.ButtonText(new Rect(r.xMax - 70f, line.y, 70f, 30f), "Send"))
                Send();
        }

        static void Fold(Rect r, string label, ChatPanels.Panel panel)
        {
            if (Widgets.ButtonText(r, label + (open == panel ? " -" : " +")))
                open = open == panel ? ChatPanels.Panel.None : panel;
        }

        // A slider with the two names; click either side or anywhere on it.
        static void Switch(Rect r)
        {
            int on = LinkMod.Settings.chatWith == 1 ? 1 : 0;
            float half = r.width / 2f;
            Widgets.DrawBoxSolid(r, new Color(0.12f, 0.13f, 0.15f));
            Widgets.DrawBoxSolid(new Rect(r.x + on * half + 2f, r.y + 2f, half - 4f, r.height - 4f), on == 0 ? new Color(0.72f, 0.4f, 0.26f) : new Color(0.1f, 0.5f, 0.4f));
            Verse.Text.Anchor = TextAnchor.MiddleCenter;
            for (int i = 0; i < 2; i++)
            {
                GUI.color = i == on ? Color.white : Color.gray;
                Widgets.Label(new Rect(r.x + i * half, r.y, half, r.height), Chat.Assistants[i]);
            }

            Verse.Text.Anchor = TextAnchor.UpperLeft;
            GUI.color = Color.white;
            if (Widgets.ButtonInvisible(r))
            {
                LinkMod.Settings.chatWith = 1 - on;
                LinkMod.Settings.Write();
            }
        }

        static string Shown(Chat.Line l) => (l.Mine ? "You: " : l.With + ": ") + l.Text;
        // Measuring text is slow, so it is done once per line and again only when the window changes width.
        static float Measure(Chat.Line l, float w)
        {
            if (l.Shown == null)
                l.Shown = Shown(l);
            if (l.Width != w)
            {
                l.Width = w;
                l.Height = Verse.Text.CalcHeight(l.Shown, w);
            }

            return l.Height;
        }

        // Any other key set for these is a letter to write, so it is left alone.
        public override void OnAcceptKeyPressed()
        {
            if (Event.current.keyCode != KeyCode.Return && Event.current.keyCode != KeyCode.KeypadEnter)
                return;
            Send();
            Event.current.Use();
        }

        public override void OnCancelKeyPressed()
        {
            if (!forceCatchAcceptAndCancelEventEvenIfUnfocused || Event.current.keyCode != KeyCode.Escape)
                return;
            UI.UnfocusCurrentControl();
            forceCatchAcceptAndCancelEventEvenIfUnfocused = false;
            Event.current.Use();
        }

        static void Send()
        {
            Chat.FromPlayer(draft);
            draft = "";
        }

        public static void Toggle()
        {
            var w = Find.WindowStack.WindowOfType<ChatWindow>();
            if (w != null && Small)
                w.Resize(false);
            else if (w != null)
                w.Close(false);
            else
                Find.WindowStack.Add(new ChatWindow());
        }

        static readonly System.Reflection.FieldInfo stack = typeof(WindowStack).GetField("windows", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        static readonly System.Reflection.MethodInfo insert = typeof(WindowStack).GetMethod("InsertAtCorrectPositionInList", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        // Windows such as the trade screen take every click and key from what lies below them, so the chat goes above them while one is open.
        static void Lift(ChatWindow w, bool blocked)
        {
            WindowLayer to = blocked ? WindowLayer.Super : WindowLayer.GameUI;
            if (w.layer == to || stack == null || insert == null)
                return;
            w.layer = to;
            ((List<Window>)stack.GetValue(Find.WindowStack)).Remove(w);
            insert.Invoke(Find.WindowStack, new object[] { w });
        }

        // The main menu has no bottom bar, and windows such as the trade screen block it, so a small button is drawn there.
        public const int ButtonId = 9911823;
        static readonly Action press = () =>
        {
            if (Widgets.ButtonText(new Rect(0f, 0f, 120f, 28f), Chat.Unread > 0 ? "Chat (" + Chat.Unread + ")" : "Chat"))
                Toggle();
        };

        // The game's learning helper takes the top right corner whenever it is shown, so the button goes to the left of it.
        static bool LearningHelper => Current.Game != null && !TutorSystem.TutorialMode && TutorSystem.AdaptiveTrainingEnabled && (Find.PlaySettings?.showLearningHelper == true || Find.Tutor?.learningReadout?.ActiveConceptsCount > 0);

        public static void MenuButton()
        {
            try
            {
                if (!LinkMod.Settings.enabled || !LinkMod.Settings.chat || LongEventHandler.AnyEventNowOrWaiting || Event.current.type != EventType.Repaint)
                    return;
                bool blocked = Find.WindowStack.AnyWindowAbsorbingAllInput;
                var open = Find.WindowStack.WindowOfType<ChatWindow>();
                if (open != null)
                    Lift(open, blocked);
                else if (blocked || Current.ProgramState == ProgramState.Entry)
                    Find.WindowStack.ImmediateWindow(ButtonId, new Rect(UI.screenWidth - (LearningHelper ? 336f : 130f), 8f, 120f, 28f), WindowLayer.Super, press, false, false, 0f);
            }
            catch (Exception e)
            {
                Note.Once("[Colony Link] chat button: " + e, 9911822);
            }
        }
    }
}
