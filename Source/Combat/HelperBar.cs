using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace ColonyLink
{
    using Row = Dictionary<string, object>;

    // Small buttons on the map that the player can drag anywhere: stations, as each is set to show, and the trade list while trading.
    public sealed class HelperBar : Window
    {
        HelperBar()
        {
            layer = WindowLayer.Super;
            absorbInputAroundWindow = false;
            preventCameraMotion = false;
            closeOnAccept = closeOnCancel = closeOnClickedOutside = false;
            forcePause = false;
            draggable = true;
            onlyOneOfTypeAllowed = true;
            soundAppear = soundClose = null;
        }

        protected override float Margin => 6f;
        static List<(string label, Action act)> now = new List<(string, Action)>();

        static List<(string, Action)> Wanted()
        {
            var l = new List<(string, Action)>();
            if (Current.ProgramState != ProgramState.Playing || Find.CurrentMap == null || !LinkMod.Settings.enabled || Coop.On || LongEventHandler.AnyEventNowOrWaiting)
                return l;
            if (Find.WindowStack.WindowOfType<Dialog_Trade>() != null)
            {
                if (TradeList.Any)
                    l.Add(("Fill in my trade list", () => TradeList.Fill(new Row())));
                return l;
            }

            if (Find.WindowStack.AnyWindowAbsorbingAllInput)
                return l;
            if (LinkMod.Settings.stationBar)
            {
                foreach (Stations.Plan p in Stations.Shown(Find.CurrentMap.dangerWatcher.DangerRating != StoryDanger.None).Take(5))
                    l.Add((p.Name, () => Stations.Go(new Row { ["name"] = p.Name })));
                if (Stations.Called)
                    l.Add((Stations.EndLabel, () => Stations.End(new Row())));
                if (Stations.Held)
                    l.Add(("Normal zones", () => Stations.Clear(new Row())));
            }

            return l;
        }

        public static void Check()
        {
            now = Wanted();
            Settle();
            var w = Find.WindowStack?.WindowOfType<HelperBar>();
            if (now.Count == 0)
                w?.Close(false);
            else if (w == null)
                Find.WindowStack.Add(new HelperBar());
            else if (!Input.GetMouseButton(0) && w.windowRect != Place())
                w.windowRect = Place();
        }

        public override Vector2 InitialSize => new Vector2(Width, 42f);
        protected override void SetInitialSizeAndPosition() => windowRect = placed = Place();

        /// <summary>The first free height under the colonists' portraits and their names.</summary>
        public static float UnderPortraits()
        {
            ColonistBar bar = Find.ColonistBar;
            return bar == null || bar.DrawLocs.Count == 0 || Find.PlaySettings?.showColonistBar == false ? 4f : bar.DrawLocs.Max(p => p.y) + bar.Size.y + 26f;
        }

        const float Grip = 16f;
        static float Width => 12f + Grip + Mathf.Max(1, now.Count) * 154f;
        static Rect placed;
        static Rect Place()
        {
            LinkSettings s = LinkMod.Settings;
            float w = Width, h = 42f;
            bool own = s.barX < 0f || s.barY < 0f;
            float x = own ? (UI.screenWidth - w) / 2f : s.barX, y = own ? UnderPortraits() + (Practice.On ? 30f : 0f) : s.barY;
            return new Rect(Mathf.Clamp(x, 0f, Mathf.Max(0f, UI.screenWidth - w)), Mathf.Clamp(y, 0f, UI.screenHeight - h), w, h);
        }

        // Where the player drags the bar, it stays.
        static void Settle()
        {
            if (Find.WindowStack?.WindowOfType<HelperBar>() is not HelperBar w)
                return;
            if (w.windowRect.position != placed.position)
            {
                if (Input.GetMouseButton(0))
                    return;
                LinkMod.Settings.barX = w.windowRect.x;
                LinkMod.Settings.barY = w.windowRect.y;
                LinkMod.Settings.Write();
            }

            placed = Place();
        }

        public static void Home()
        {
            LinkMod.Settings.barX = LinkMod.Settings.barY = -1f;
            if (Find.WindowStack?.WindowOfType<HelperBar>() is HelperBar w)
                w.windowRect = placed = Place();
        }

        public override void DoWindowContents(Rect r)
        {
            Verse.Text.Font = GameFont.Small;
            var grip = new Rect(r.x, r.y, Grip - 4f, r.height);
            TooltipHandler.TipRegion(grip, "Drag to move these buttons. They can be switched off in the mod settings.");
            Widgets.DrawHighlightIfMouseover(grip);
            for (float y = 8f; y < r.height - 6f; y += 5f)
                Widgets.DrawLineHorizontal(grip.x + 1f, r.y + y, grip.width - 2f);
            for (int i = 0; i < now.Count; i++)
                if (Widgets.ButtonText(new Rect(r.x + Grip + i * 154f, r.y, 150f, r.height), now[i].label.Truncate(140f)))
                    Press(now[i].act);
        }

        public static void Press(Action act)
        {
            try
            {
                act();
            }
            catch (Exception e)
            {
                Messages.Message(e.Message.CapitalizeFirst(), MessageTypeDefOf.RejectInput, false);
            }
        }
    }
}
