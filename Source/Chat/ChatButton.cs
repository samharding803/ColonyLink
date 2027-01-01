using RimWorld;

namespace ColonyLink
{
    // The Chat button in the bottom bar.
    public sealed class ChatButton : MainButtonWorker
    {
        public override void Activate() => ChatWindow.Toggle();
        public override bool Visible => LinkMod.Settings.enabled && LinkMod.Settings.chat;
    }
}
