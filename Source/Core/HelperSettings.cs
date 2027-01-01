using System;
using System.Collections.Generic;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // The mod's own settings, for the assistant. What keeps the assistant in check is shown but only the player can change it.
    public static class HelperSettings
    {
        [Command("link-settings", "Colony Link's own settings {helper?: Claude or ChatGPT, who answers in the game chat, startHelper?: bool, starts by itself, chatSmall?: bool, chatHome?: true puts the chat window back in its place, stationBar?: bool, the battle station buttons on the map, stationBarHome?: true puts them back under the portraits, spread?: bool, keeps work priorities spread by itself, story?: bool}; with nothing it shows them. Only when the player asks. playerOnly is changed by the player in Options > Mod settings", "Act", Menu = true, Always = true)]
        public static object Settings(Args a)
        {
            LinkSettings s = LinkMod.Settings;
            if (Text(a, "helper") is string who)
            {
                int n = Array.FindIndex(Chat.Assistants, x => x.Equals(who, StringComparison.OrdinalIgnoreCase));
                s.chatWith = n >= 0 ? n : throw new ArgumentException("helper is " + string.Join(" or ", Chat.Assistants));
            }

            s.autoHelper = Bool(a, "startHelper") ?? s.autoHelper;
            s.story = Bool(a, "story") ?? s.story;
            s.chatSmall = Bool(a, "chatSmall") ?? s.chatSmall;
            if (Bool(a, "chatHome") == true)
                s.chatX = s.chatY = s.chatW = s.chatH = 0f;
            s.stationBar = Bool(a, "stationBar") ?? s.stationBar;
            if (Bool(a, "stationBarHome") == true)
                HelperBar.Home();
            if (Bool(a, "spread") is bool spread)
                Crew.SetAuto(spread);
            if (a.Count > 0)
            {
                s.Write();
                ChatWindow.Place();
            }

            return new Row
            {
                ["helper"] = Chat.With,
                ["startHelper"] = s.autoHelper,
                ["chatSmall"] = s.chatSmall,
                ["stationBar"] = s.stationBar,
                ["spread"] = Crew.Auto,
                ["story"] = s.story,
                ["warnings"] = "see speak-up",
                ["playerOnly"] = new Row { ["connect"] = s.enabled, ["lookOnly"] = s.readOnly, ["chatButton"] = s.chat, ["showActivity"] = s.showActivity, ["testingTools"] = TestTools.On }
            };
        }
    }
}
