using System;
using System.Collections.Generic;
using System.Linq;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // What the chat uses of the player's plan. The chat helper counts it and keeps it in its own file; here it is only shown.
    public static class Usage
    {
        static object details;
        /// <summary>The lines of the Usage part of the chat window.</summary>
        public static List<string> Lines { get; private set; } = new List<string> { "Nothing counted yet. It fills in after the next answer." };

        [Command("usage", "what the in-game chat used of the player's plan: tokens, model calls and answer times of today, the last 7 days and the last answers", "Read", Menu = true)]
        public static object Show(Args a) => new Row { ["summary"] = Lines.Cast<object>().ToList(), ["lastAnswers"] = details };

        [Command("usage-report", "only for the chat helper: what the last answers used {lines, answers}", "Act", Menu = true, Always = true)]
        public static object Report(Args a)
        {
            var lines = Items(a.TryGetValue("lines", out object l) && l != null ? l : throw new ArgumentException("missing lines")).Select(x => x?.ToString() ?? "").Take(8).ToList();
            if (lines.Count > 0)
                Lines = lines;
            details = a.TryGetValue("answers", out object d) ? d : null;
            return null;
        }
    }
}
