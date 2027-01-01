using UnityEngine;
using Verse;

namespace ColonyLink
{
    public sealed class ReplayWindow : Window
    {
        public static Tape Show;
        static float at;
        static bool playing;
        static float speed = 4f;
        static readonly Color mine = new Color(0.4f, 0.75f, 1f), foe = new Color(1f, 0.35f, 0.3f);
        ReplayWindow()
        {
            layer = WindowLayer.GameUI;
            draggable = true;
            doCloseX = true;
            absorbInputAroundWindow = false;
            preventCameraMotion = false;
            closeOnAccept = closeOnCancel = closeOnClickedOutside = false;
            forcePause = false;
            onlyOneOfTypeAllowed = true;
            soundAppear = soundClose = null;
        }

        public static void Open(Tape t, int second)
        {
            Show = t;
            playing = true;
            at = Mathf.Clamp(second * 60 / Tape.Every, 0, Mathf.Max(0, t.Frames.Count - 1));
            if (Find.WindowStack.WindowOfType<ReplayWindow>() == null)
                Find.WindowStack.Add(new ReplayWindow());
        }

        public override Vector2 InitialSize => new Vector2(460f, 130f);
        protected override void SetInitialSizeAndPosition() => windowRect = new Rect((UI.screenWidth - InitialSize.x) / 2f, UI.screenHeight - 260f, InitialSize.x, InitialSize.y);
        public override void PreClose()
        {
            base.PreClose();
            Show = null;
        }

        public override void DoWindowContents(Rect r)
        {
            Tape t = Show;
            if (t == null || t.Frames.Count == 0 || t.Map != Find.CurrentMap)
            {
                Close(false);
                return;
            }

            if (playing && Event.current.type == EventType.Repaint)
            {
                at += Time.unscaledDeltaTime * speed * 60f / Tape.Every;
                if (at >= t.Frames.Count - 1)
                {
                    at = t.Frames.Count - 1;
                    playing = false;
                }
            }

            Verse.Text.Font = GameFont.Small;
            Widgets.Label(new Rect(r.x, r.y, r.width - 30f, 24f), ("Replay: " + t.Label + "  " + Tape.Clock(t.Frames[(int)at].Tick - t.Start)).Truncate(r.width - 30f));
            if (Widgets.ButtonText(new Rect(r.x, r.y + 30f, 70f, 28f), playing ? "Pause" : "Play"))
            {
                playing = !playing;
                if (playing && at >= t.Frames.Count - 1)
                    at = 0f;
            }

            if (Widgets.ButtonText(new Rect(r.x + 76f, r.y + 30f, 60f, 28f), speed + "x"))
                speed = speed >= 16f ? 1f : speed * 2f;
            at = Widgets.HorizontalSlider(new Rect(r.x + 146f, r.y + 36f, r.width - 146f, 22f), at, 0f, Mathf.Max(1, t.Frames.Count - 1));
            at = Mathf.Min(at, t.Frames.Count - 1);
            GUI.color = Color.gray;
            Verse.Text.Font = GameFont.Tiny;
            Widgets.Label(new Rect(r.x, r.y + 64f, r.width, 22f), "Blue is yours, red the enemy. Dark means down or dead.");
            GUI.color = Color.white;
            Verse.Text.Font = GameFont.Small;
        }

        /// <summary>The dots, drawn over the map.</summary>
        public static void Draw()
        {
            Tape t = Show;
            if (t == null || t.Frames.Count == 0 || t.Map != Find.CurrentMap || Event.current.type != EventType.Repaint)
                return;
            float size = Mathf.Clamp(UI.CurUICellSize() * 0.8f, 6f, 26f);
            foreach (Tape.Mark m in t.Frames[Mathf.Clamp((int)at, 0, t.Frames.Count - 1)].Marks)
            {
                Tape.Actor a = t.Actors[m.Who];
                Vector2 c = m.At.ToVector3Shifted().MapToUIPosition();
                var r = new Rect(c.x - size / 2f, c.y - size / 2f, size, size);
                Color k = a.Mine ? mine : foe;
                Widgets.DrawBoxSolid(r.ExpandedBy(1f), Color.black);
                Widgets.DrawBoxSolid(r, m.Is >= Tape.State.Down ? k * new Color(0.35f, 0.35f, 0.35f, 1f) : m.Is == Tape.State.Hurt ? Color.Lerp(k, Color.yellow, 0.35f) : k);
            }
        }
    }
}
