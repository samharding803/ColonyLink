using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Verse;

namespace ColonyLink
{
    using Row = Dictionary<string, object>;

    // The parts of the chat window that fold out: what to be warned about, and what the mod does by itself.
    public static class ChatPanels
    {
        public enum Panel
        {
            None,
            Alerts,
            Colony,
            Usage
        }

        const float Line = 24f, Space = 4f;
        const int MostOrders = 6;
        static Vector2 scroll;
        static int KindRows => (Lookout.Kinds.Length + 1) / 2;
        static int OrderRows => Mathf.Clamp(Standing.All.Count, 1, MostOrders);

        public static float Height(Panel p)
        {
            switch (p)
            {
                case Panel.Alerts:
                    return 38f + Line * (3 + KindRows);
                case Panel.Colony:
                    return Coop.On ? 14f + Line * 4 : 34f + Line * (OrderRows + 4);
                case Panel.Usage:
                    return 14f + Line * Usage.Lines.Count;
                default:
                    return 0f;
            }
        }

        public static void Draw(Panel p, Rect r)
        {
            Widgets.DrawMenuSection(r);
            Verse.Text.Font = GameFont.Small;
            if (p == Panel.Alerts)
                Alerts(r.ContractedBy(6f, 4f));
            else if (p == Panel.Usage)
                UsageLines(r.ContractedBy(6f, 4f));
            else
                Colony(r.ContractedBy(6f, 4f));
        }

        static readonly Dictionary<(string, float, GameFont), string> shortened = new Dictionary<(string, float, GameFont), string>();

        // Measuring text is slow and a window is drawn many times a second, so each label is cut once per width.
        static string Short(string text, float width)
        {
            if (shortened.Count > 300)
                shortened.Clear();
            var key = (text, width, Verse.Text.Font);
            if (!shortened.TryGetValue(key, out string s))
                shortened[key] = s = text.Truncate(width);
            return s;
        }

        static void Check(Rect r, string label, ref bool on, string tip, bool idle = false)
        {
            TooltipHandler.TipRegion(r, tip);
            Widgets.CheckboxLabeled(r, Short(label, r.width - 28f), ref on, idle);
        }

        static void Alerts(Rect r)
        {
            LinkSettings s = LinkMod.Settings;
            var before = (s.speakUp, s.advice, s.story, s.alertsOff);
            Check(new Rect(r.x, r.y, r.width, Line), "Warn me about trouble", ref s.speakUp, "The mod watches for trouble by itself, which uses nothing of your plan.");
            Check(new Rect(r.x, r.y + Line, r.width, Line), "Advice without asking", ref s.advice, "The assistant looks at the trouble and says what it would do. This uses your Claude or ChatGPT plan. Off: the mod still warns you, and Ask advice in the chat asks when you want it.", !s.speakUp);
            float y = r.y + 2 * Line + Space;
            Widgets.DrawLineHorizontal(r.x, y, r.width);
            y += Space;
            float half = (r.width - 14f) / 2f;
            for (int k = 0; k < Lookout.Kinds.Length; k++)
            {
                var kind = Lookout.Kinds[k];
                bool on = (s.alertsOff & 1 << k) == 0;
                Check(new Rect(r.x + k % 2 * (half + 14f), y + k / 2 * Line, half, Line), kind.label, ref on, kind.tip, !s.speakUp);
                Lookout.Set(k, on);
            }

            y += KindRows * Line + Space;
            Widgets.DrawLineHorizontal(r.x, y, r.width);
            Check(new Rect(r.x, y + Space, r.width - (Story.HasBook ? 62f : 0f), Line), "Write the colony's story", ref s.story, "The assistant writes a chapter each season about what happened. This uses your Claude or ChatGPT plan, about one long answer a season. The mod notes what happens either way, so you can turn it on later.");
            if (Story.HasBook && Widgets.ButtonText(new Rect(r.xMax - 56f, y + Space + 1f, 56f, 22f), "Read"))
                HelperBar.Press(Story.OpenBook);
            if (before != (s.speakUp, s.advice, s.story, s.alertsOff))
                s.Write();
        }

        static void UsageLines(Rect r)
        {
            TooltipHandler.TipRegion(r, "What the chat uses of your Claude or ChatGPT plan. A model call is one step of an answer. Reread is text the assistant saw before, which counts for much less than new text.");
            Verse.Text.Font = GameFont.Tiny;
            for (int i = 0; i < Usage.Lines.Count; i++)
                Widgets.Label(new Rect(r.x, r.y + i * Line, r.width, Line), Short(Usage.Lines[i], r.width));
            Verse.Text.Font = GameFont.Small;
        }

        static void Colony(Rect r)
        {
            Goal(new Rect(r.x, r.y, r.width, Line));
            if (Coop.On)
            {
                Verse.Text.Font = GameFont.Tiny;
                GUI.color = Color.gray;
                Widgets.Label(new Rect(r.x, r.y + Line, r.width, 3 * Line), "Standing orders, work spread, battle stations and Best weapons rest in multiplayer, because the other players' games would not follow. Ask in the chat instead: orders given there go to all players.");
                GUI.color = Color.white;
                Verse.Text.Font = GameFont.Small;
                return;
            }

            Orders(new Rect(r.x, r.y + Line, r.width, OrderRows * Line));
            float y = r.y + Line * (OrderRows + 1) + Space;
            Widgets.DrawLineHorizontal(r.x, y, r.width);
            y += Space;
            bool auto = Crew.Auto, was = auto;
            Check(new Rect(r.x, y, r.width, Line), "Keep the work well spread", ref auto, "The mod sets work priorities by itself: a main person and a backup for each job, nobody with too much, and more hands where they are needed. It changes everyone's priorities when you turn it on. Ask in the chat to see the changes first, or to lock a person or a job.");
            if (auto != was)
                Crew.SetAuto(auto);
            Buttons(new Rect(r.x, y + Line + Space, r.width, Line), Stations.Here.Take(4).Select(p => (p.Name, "Send everyone to these places now.", (Action)(() => Stations.Go(new Row { ["name"] = p.Name })))).Concat(Stations.Called ? new[] { (Stations.EndLabel, "Everyone back to work, and to the area set for it.", (Action)(() => Stations.End(new Row()))) } : new (string, string, Action)[0]).Concat(Stations.Held ? new[] { ("Normal zones", "Everyone gets back the area they had before.", (Action)(() => Stations.Clear(new Row()))) } : new (string, string, Action)[0]).ToList(), "No battle stations yet. Ask in the chat.");
            Buttons(new Rect(r.x, y + 2 * (Line + Space), r.width, Line), new List<(string, string, Action)>
            {
                ("Best weapons", "Gives the best weapons to those who use them best, from stock and from each other.", BestWeapons),
                ("Replay", "Watch the last fight again on the map.", () => Replays.Play(new Row()))
            }, null);
        }

        static void Goal(Rect r)
        {
            Verse.Text.Font = GameFont.Tiny;
            Goals.Step next = Goals.Next;
            string text = Goals.Goal == null ? "No goal yet. Ask in the chat for help to pick one." : Goals.Goal + " (" + Goals.Progress + ")" + (next == null ? ": done!" : ". Next: " + next.Text);
            TooltipHandler.TipRegion(r, text);
            Widgets.Label(r, Short(text, r.width));
            Verse.Text.Font = GameFont.Small;
        }

        // What the mod does by itself, each with its own switch. The numbers are changed by asking the assistant.
        static void Orders(Rect r)
        {
            var l = Standing.All;
            if (l.Count == 0)
            {
                Verse.Text.Font = GameFont.Tiny;
                GUI.color = Color.gray;
                Widgets.Label(r, "No standing orders. Try: keep 4 meals for each person.");
                GUI.color = Color.white;
                Verse.Text.Font = GameFont.Small;
                return;
            }

            var view = new Rect(0f, 0f, r.width - (l.Count > MostOrders ? 18f : 0f), l.Count * Line);
            Widgets.BeginScrollView(r, ref scroll, view);
            bool changed = false;
            for (int k = 0; k < l.Count; k++)
            {
                Standing.Entry e = l[k];
                string label = Standing.Label(e, Find.CurrentMap);
                bool on = e.On;
                GUI.color = e.Stuck ? new Color(1f, 0.75f, 0.4f) : Color.white;
                Check(new Rect(0f, k * Line, view.width, Line), label, ref on, label + "\nNow: " + (e.State ?? "not checked yet") + "\n\nOff: the mod stops looking after it. Bills and marks it made stay as they are.");
                GUI.color = Color.white;
                changed |= on != e.On;
                e.On = on;
            }

            Widgets.EndScrollView();
            if (changed)
                Standing.Save();
        }

        static void Buttons(Rect r, List<(string label, string tip, Action act)> l, string none)
        {
            if (l.Count == 0)
            {
                Verse.Text.Font = GameFont.Tiny;
                GUI.color = Color.gray;
                Widgets.Label(r, none);
                GUI.color = Color.white;
                Verse.Text.Font = GameFont.Small;
                return;
            }

            float w = (r.width - Space * (l.Count - 1)) / l.Count;
            for (int i = 0; i < l.Count; i++)
            {
                var at = new Rect(r.x + i * (w + Space), r.y, w, r.height);
                TooltipHandler.TipRegion(at, l[i].tip);
                if (Widgets.ButtonText(at, Short(l[i].label, w - 8f)))
                    HelperBar.Press(l[i].act);
            }
        }

        static void BestWeapons()
        {
            var r = (Row)Weapons.Show(new Row { ["apply"] = true });
            var l = ((List<object>)r["swapping"]).Cast<string>().ToList();
            Chat.Tell(l.Count == 0 ? "Everyone has the best weapon for them already." : "Changing weapons: " + string.Join("; ", l) + ".");
        }
    }
}
