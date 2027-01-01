using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;

namespace ColonyLink
{
    // The game often refuses an order with only a line at the top of the screen. This passes that line on.
    public static class Said
    {
        static readonly FieldInfo Live = typeof(Messages).GetField("liveMessages", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        static List<Message> List => Live?.GetValue(null) as List<Message>;
        static bool Counts(Message m) => m.def == MessageTypeDefOf.RejectInput || m.def == MessageTypeDefOf.CautionInput;

        // The game does not repeat a line that is still on the screen, so older refusals are taken off first.
        public static void Clear() => List?.RemoveAll(Counts);
        public static List<object> Lines() => List?.Where(Counts).Select(m => (object)Kit.Clean(m.text)).ToList() ?? new List<object>();
        public static string Refusal() => Kit.Clean(List?.LastOrDefault(m => m.def == MessageTypeDefOf.RejectInput)?.text);
    }
}
