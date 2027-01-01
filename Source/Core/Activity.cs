using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace ColonyLink
{
    // Shows the player what the assistant is doing, and remembers the last orders for the settings page.
    public static class Activity
    {
        static readonly LinkedList<string> recent = new LinkedList<string>();
        static readonly System.Diagnostics.Stopwatch since = new System.Diagnostics.Stopwatch();
        static string now;
        public static IEnumerable<string> Recent => recent;

        public static void Did(string cmd, bool act, bool ok)
        {
            if (cmd == "listen" || cmd == "wait" || cmd == "chat" || cmd == "help" || cmd == "usage-report")
                return;
            now = (act ? "Assistant: " : "Assistant is looking: ") + cmd;
            since.Restart();
            if (!act)
                return;
            recent.AddFirst(DateTime.Now.ToString("HH:mm:ss") + "  " + cmd + (ok ? "" : "  (refused)"));
            if (recent.Count > 12)
                recent.RemoveLast();
        }

        public static void Draw()
        {
            Practice.Sign();
            ReplayWindow.Draw();
            if (!LinkMod.Settings.showActivity || !since.IsRunning || since.Elapsed.TotalSeconds > 2.5 || Event.current.type != EventType.Repaint)
                return;
            try
            {
                Verse.Text.Font = GameFont.Tiny;
                Vector2 size = Verse.Text.CalcSize(now);
                var r = new Rect(8f, UI.screenHeight - 35f - size.y - 230f, size.x + 12f, size.y + 4f);
                Widgets.DrawBoxSolid(r, new Color(0f, 0f, 0f, 0.55f));
                GUI.color = new Color(0.65f, 0.85f, 1f);
                Widgets.Label(new Rect(r.x + 6f, r.y + 2f, size.x + 4f, size.y), now);
            }
            finally
            {
                GUI.color = Color.white;
                Verse.Text.Font = GameFont.Small;
            }
        }
    }
}
