using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RimWorld;
using Verse;

namespace ColonyLink
{
    // Reads what was given to a command, with one clear message when something is missing or wrong.
    internal static class Arguments
    {
        internal static Thing Mine(Map map, string id)
        {
            Thing t = ThingKey.In(map.listerThings.AllThings, id);
            if (t == null || t.Position.Fogged(map))
                throw new ArgumentException("no thing " + id);
            if (t.Faction != Faction.OfPlayer)
                throw new ArgumentException(id + " is not yours");
            return t;
        }

        internal static List<string> Ids(IDictionary<string, object> args)
        {
            List<string> ids = Has(args, "ids") ? Items(args["ids"]).Select(o => o?.ToString() ?? "").ToList() : new List<string>
            {
                Text(args, "id") ?? throw new ArgumentException("missing ids")
            };
            if (ids.Count == 0 || ids.Count > 100)
                throw new ArgumentException("give 1-100 ids");
            return ids;
        }

        internal static Map CurrentMap()
        {
            if (Current.ProgramState != ProgramState.Playing || Find.CurrentMap == null)
                throw new InvalidOperationException("no map is open");
            return Find.CurrentMap;
        }

        internal static bool Has(IDictionary<string, object> a, string k) => a.TryGetValue(k, out object v) && v != null;
        internal static List<object> Items(object o) => o is System.Collections.IEnumerable many && !(o is string) ? many.Cast<object>().ToList() : new List<object>
        {
            o
        };
        internal static int ToInt(object o) => Convert.ToInt32(o, CultureInfo.InvariantCulture);
        internal static int Int(IDictionary<string, object> a, string k, int? fallback = null) => Has(a, k) ? ToInt(a[k]) : fallback ?? throw new ArgumentException("missing " + k);
        internal static bool? Bool(IDictionary<string, object> a, string k) => Has(a, k) ? Convert.ToBoolean(a[k], CultureInfo.InvariantCulture) : (bool? )null;
        internal static string Text(IDictionary<string, object> a, string k)
        {
            string s = Has(a, k) ? Convert.ToString(a[k], CultureInfo.InvariantCulture).Trim() : "";
            return s.Length == 0 ? null : s;
        }
    }
}
