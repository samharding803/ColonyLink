using UnityEngine;
using Verse;

namespace ColonyLink
{
    public sealed class LinkMod : Mod
    {
        public const string Version = "1.10.5";
        public static LinkSettings Settings = new LinkSettings();
        public static string Folder;
        public LinkMod(ModContentPack content) : base(content)
        {
            Folder = content.RootDir;
            Settings = GetSettings<LinkSettings>();
            LongEventHandler.ExecuteWhenFinished(Link.Start);
        }

        public override string SettingsCategory() => "Colony Link";
        public override void DoSettingsWindowContents(Rect inRect)
        {
            var l = new Listing_Standard();
            l.Begin(inRect);
            l.Label("Lets an AI assistant on this computer see and help run your colony. Nothing outside this computer can connect.");
            bool was = Settings.enabled;
            l.CheckboxLabeled("Allow the assistant to connect", ref Settings.enabled);
            l.CheckboxLabeled("Look only: it can read the colony but not give orders", ref Settings.readOnly);
            l.CheckboxLabeled("Show the chat window button", ref Settings.chat);
            l.CheckboxLabeled("Start the chat helper by itself when you write in the chat", ref Settings.autoHelper);
            l.CheckboxLabeled("Speak up about trouble without being asked", ref Settings.speakUp, "The mod watches for trouble by itself. The Alerts button in the chat window has a switch for each kind.");
            l.CheckboxLabeled("Let the assistant add advice by itself (uses your Claude or ChatGPT plan)", ref Settings.advice, "Off: you get the mod's own short warnings, and a button in the chat to ask for advice when you want it.");
            l.CheckboxLabeled("Write the colony's story, a chapter each season (uses your Claude or ChatGPT plan)", ref Settings.story);
            l.CheckboxLabeled("Show the battle station buttons on the map", ref Settings.stationBar, "You can drag them anywhere. They are also under Colony in the chat window.");
            l.CheckboxLabeled("Show what the assistant is doing on the screen", ref Settings.showActivity);
            l.CheckboxLabeled("Testing tools: the assistant can cause raids and other events, and place or change things. Only for test colonies.", ref TestTools.On, "Off again each time RimWorld starts. Never works in commitment mode.");
            l.Label(Link.Status);
            l.Gap();
            l.Label("Last orders:");
            foreach (string line in Activity.Recent)
                l.Label("  " + line);
            l.End();
            if (was != Settings.enabled)
            {
                if (Settings.enabled)
                    Link.Start();
                else
                    Link.Stop();
            }
        }
    }
}
