using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace ColonyLink
{
    using Row = Dictionary<string, object>;

    // Takes the drawing along with the mouse until the player clicks.
    public sealed class DesignMove : Designator
    {
        readonly Draft d;
        IntVec3 To => UI.MouseCell() - new IntVec3(d.W / 2, 0, d.H / 2);
        public DesignMove(Draft d)
        {
            this.d = d;
            useMouseIcon = false;
            defaultLabel = "Move the design";
            soundSucceeded = SoundDefOf.Click;
        }

        public override AcceptanceReport CanDesignateCell(IntVec3 c) => c.InBounds(Map);
        public override void DesignateSingleCell(IntVec3 c)
        {
            d.Origin = c - new IntVec3(d.W / 2, 0, d.H / 2);
            Find.DesignatorManager.Deselect();
        }

        public override void SelectedUpdate()
        {
            if (Designs.Now != d)
                Find.DesignatorManager.Deselect();
            else
                Designs.Ghost(d, To);
        }
    }

    // The player's own buttons for the drawing. The assistant uses its commands instead.
    public sealed class DesignPanel : Window
    {
        DesignPanel()
        {
            layer = WindowLayer.GameUI;
            draggable = true;
            absorbInputAroundWindow = false;
            preventCameraMotion = false;
            closeOnAccept = closeOnCancel = closeOnClickedOutside = false;
            forcePause = false;
            onlyOneOfTypeAllowed = true;
            soundAppear = soundClose = null;
        }

        public static void Open()
        {
            if (Designs.Now != null && Find.WindowStack.WindowOfType<DesignPanel>() == null)
                Find.WindowStack.Add(new DesignPanel());
        }

        public override Vector2 InitialSize => new Vector2(430f, 210f);
        protected override void SetInitialSizeAndPosition()
        {
            base.SetInitialSizeAndPosition();
            windowRect = new Rect((UI.screenWidth - InitialSize.x) / 2f, 40f, InitialSize.x, InitialSize.y);
        }

        public override void DoWindowContents(Rect r)
        {
            Draft d = Designs.Now;
            if (d == null)
            {
                Close(false);
                return;
            }

            Verse.Text.Font = GameFont.Small;
            Widgets.Label(new Rect(r.x, r.y, r.width, 24f), (d.Name + " (" + d.W + " x " + d.H + ")").Truncate(r.width));
            Verse.Text.Font = GameFont.Tiny;
            Widgets.Label(new Rect(r.x, r.y + 26f, r.width, r.height - 60f), Designs.Summary());
            Verse.Text.Font = GameFont.Small;
            float w = (r.width - 16f) / 5f;
            bool Button(int i, string label) => Widgets.ButtonText(new Rect(r.x + i * (w + 4f), r.yMax - 30f, w, 30f), label);
            try
            {
                if (Button(0, "Build"))
                {
                    var no = new Row();
                    Undo.Watch("design-build", no, Designs.Build);
                }

                if (Button(1, "Move"))
                    Find.DesignatorManager.Select(new DesignMove(d));
                if (Button(2, "Turn"))
                    d.Turn();
                if (Button(3, "Save"))
                    Save(d);
                if (Button(4, "Remove"))
                    Designs.Drop(new Row());
            }
            catch (Exception e)
            {
                Messages.Message(e.Message.CapitalizeFirst(), MessageTypeDefOf.RejectInput, false);
            }
        }

        // The first free name, so a click never writes over an older design.
        static void Save(Draft d)
        {
            var taken = new HashSet<string>(((List<object>)((Row)Designs.List(new Row { ["open"] = false }))["saved"]).Cast<string>(), StringComparer.OrdinalIgnoreCase);
            string name = GenFile.SanitizedFileName(d.Name), n = name;
            for (int i = 2; taken.Contains(n); i++)
                n = name + " " + i;
            Designs.SaveNow(d, n);
            Messages.Message("Saved as \"" + n + "\". Ask for it by name in any colony.", MessageTypeDefOf.SilentInput, false);
        }
    }
}
