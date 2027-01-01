using Verse;

namespace ColonyLink
{
    public sealed class LinkSettings : ModSettings
    {
        public bool enabled = true, readOnly, chat = true, autoHelper = true, showActivity = true, speakUp = true, advice, chatUsed, story;
        public int alertsOff; // one bit for each of Lookout.Kinds that is off
        public int port = 27847, chatWith;
        // Where the chat window was left; width 0 means it was never moved.
        public float chatX, chatY, chatW, chatH;
        public bool chatSmall;
        // Where the player dragged the small button bar; below 0 means its own place under the portraits.
        public bool stationBar = true;
        public float barX = -1f, barY = -1f;
        public override void ExposeData()
        {
            Scribe_Values.Look(ref enabled, "enabled", true);
            Scribe_Values.Look(ref readOnly, "readOnly", false);
            Scribe_Values.Look(ref chat, "chat", true);
            Scribe_Values.Look(ref autoHelper, "autoHelper", true);
            Scribe_Values.Look(ref showActivity, "showActivity", true);
            Scribe_Values.Look(ref speakUp, "speakUp", true);
            Scribe_Values.Look(ref advice, "advice", false);
            Scribe_Values.Look(ref chatUsed, "chatUsed", false);
            Scribe_Values.Look(ref story, "story", false);
            Scribe_Values.Look(ref alertsOff, "alertsOff", 0);
            Scribe_Values.Look(ref chatWith, "chatWith", 0);
            Scribe_Values.Look(ref chatX, "chatX", 0f);
            Scribe_Values.Look(ref chatY, "chatY", 0f);
            Scribe_Values.Look(ref chatW, "chatW", 0f);
            Scribe_Values.Look(ref chatH, "chatH", 0f);
            Scribe_Values.Look(ref chatSmall, "chatSmall", false);
            Scribe_Values.Look(ref stationBar, "stationBar", true);
            Scribe_Values.Look(ref barX, "barX", -1f);
            Scribe_Values.Look(ref barY, "barY", -1f);
            Scribe_Values.Look(ref port, "port", 27847);
        }
    }
}
