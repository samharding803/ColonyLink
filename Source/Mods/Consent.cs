using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace ColonyLink
{
    using Row = Dictionary<string, object>;

    // For big steps, such as mods, which run code on this computer, the player clicks yes themselves. The assistant can neither see nor press this window.
    public sealed class Consent : Window
    {
        /// <summary>One line the player can leave out.</summary>
        public sealed class Pick
        {
            public string Label;
            public bool On = true;
        }

        const float Line = 26f;
        readonly List<Pick> picks;
        readonly string title, text;
        readonly Action yes;
        readonly float born = Time.realtimeSinceStartup;
        Vector2 scroll;
        public bool? Answer;
        public string Problem;
        Consent(string title, string text, Action yes, List<Pick> picks)
        {
            this.title = title;
            this.text = text;
            this.yes = yes;
            this.picks = picks ?? new List<Pick>();
            layer = WindowLayer.Super;
            forcePause = true;
            absorbInputAroundWindow = true;
            closeOnAccept = false;
            closeOnCancel = false;
            closeOnClickedOutside = false;
        }

        public override Vector2 InitialSize => new Vector2(620f, 520f);
        public override void DoWindowContents(Rect r)
        {
            Verse.Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(r.x, r.y, r.width, 34f), title);
            Verse.Text.Font = GameFont.Small;
            var box = new Rect(r.x, r.y + 40f, r.width, r.height - 90f);
            float h = Verse.Text.CalcHeight(text, box.width - 20f);
            Widgets.BeginScrollView(box, ref scroll, new Rect(0f, 0f, box.width - 20f, h + 8f + picks.Count * Line));
            Widgets.Label(new Rect(0f, 0f, box.width - 20f, h), text);
            for (int i = 0; i < picks.Count; i++)
                Widgets.CheckboxLabeled(new Rect(0f, h + 8f + i * Line, box.width - 20f, Line), picks[i].Label, ref picks[i].On);
            Widgets.EndScrollView();
            if (Widgets.ButtonText(new Rect(r.x, r.yMax - 38f, 160f, 38f), "No"))
                Done(false);
            // A moment's wait, so a click meant for the game behind does not land here.
            bool ready = Time.realtimeSinceStartup - born > 1.2f && (picks.Count == 0 || picks.Exists(p => p.On));
            if (Widgets.ButtonText(new Rect(r.xMax - 160f, r.yMax - 38f, 160f, 38f), "Yes", active: ready) && ready)
                Done(true);
        }

        void Done(bool ok)
        {
            Close();
            if (ok)
                try
                {
                    yes();
                }
                catch (Exception e)
                {
                    Problem = e.Message;
                    Note.Warn("[Colony Link] " + e);
                    Chat.Tell("That did not work: " + e.Message);
                }

            Answer = ok;
        }

        // Waits a while for the answer. A later click still counts, and the chat then says so.
        public static Later Ask(string title, string text, Action yes, Func<Row> after, List<Pick> picks = null)
        {
            if (Find.WindowStack.WindowOfType<Consent>() != null)
                throw new InvalidOperationException("the player still has a question on the screen");
            var w = new Consent(title, text, yes, picks);
            Find.WindowStack.Add(w);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            return new Later(() =>
            {
                if (w.Problem != null)
                    throw new InvalidOperationException(w.Problem);
                if (w.Answer == true)
                    return after();
                if (w.Answer == false)
                    return new Row { ["done"] = false, ["why"] = "the player said no" };
                return clock.Elapsed.TotalSeconds > 85 ? new Row { ["done"] = false, ["why"] = "the question is still on the player's screen; it happens when they click yes" } : null;
            }, 95) { Park = true };
        }
    }
}
