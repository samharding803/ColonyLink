using System.Collections.Generic;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // Says why an answer is empty, so nobody has to guess whether something went wrong.
    public static class Empty
    {
        static readonly Dictionary<string, string> Reasons = new Dictionary<string, string>
        {
            ["alert-info"] = "no alerts are showing",
            ["animals"] = "the colony has no animals on this map",
            ["bills"] = "no workbench that takes bills has been built",
            ["caravans"] = "no caravan is on the world map",
            ["changes"] = "nothing changed since you last asked",
            ["chat"] = "nothing was said since the game was loaded",
            ["deaths"] = "nobody died that the player knows of",
            ["events"] = "nothing was logged yet",
            ["letters"] = "no letters are open",
            ["mood"] = "nobody here has a mood",
            ["orders"] = "no such orders are open",
            ["quests"] = "no open quests; old:true also shows ended ones",
            ["rooms"] = "no enclosed rooms yet",
            ["saves"] = "no saved games",
            ["social"] = "no relationships to show",
            ["trade"] = "nothing is on the table",
            ["traders"] = "nobody to trade with now",
            ["zones"] = "no zones on this map"
        };

        static bool Nothing(object o) => o is Row r ? r.TryGetValue("rows", out object rows) ? Nothing(rows) : r.Count == 0 : o is System.Collections.ICollection c && c.Count == 0;
        public static string Why(string cmd, Args a, object result)
        {
            if (!Nothing(result))
                return null;
            string find = Text(a, "find");
            if (find != null)
                return "nothing fits find \"" + find + "\"; try a shorter word or leave find out";
            if (cmd == "pawns")
                return "no " + (Text(a, "who") ?? "people of yours") + " that the player can see on this map";
            if (cmd == "things")
                return "none" + (Text(a, "group") is string g ? " in group " + g : "") + " that the player can see" + (Kit.HasCells(a) ? " in that area" : " on this map");
            return Reasons.TryGetValue(cmd, out string why) ? why : "it worked, but there is nothing to show";
        }
    }
}
