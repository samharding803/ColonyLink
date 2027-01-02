using System;
using System.Collections.Generic;
using System.Linq;

namespace ColonyLink
{
    // Keep advice conservative when a build order or a projected yield is all we have.
    public static class PlannerMath
    {
        public static bool Enclosed(bool outdoors, int gaps) => !outdoors && gaps == 0;

        public static int Unordered(int total, int complete, int queued) =>
            Math.Max(0, total - complete - queued);

        public static string[] Gather(IDictionary<string, int> gaps) =>
            gaps.Where(x => x.Value > 0).OrderBy(x => x.Key, StringComparer.Ordinal)
                .Select(x => "source about " + x.Value + " " + x.Key).ToArray();

        public static double? WorkHours(double xpNeeded, double xpPerHour) =>
            xpNeeded <= 0 ? 0 : xpPerHour > 0 ? Math.Round(xpNeeded / xpPerHour, 1) : null;

        public static bool RequiresGenerator(int grids, double? margin, double watts) =>
            watts > 0 && (grids == 0 || margin.HasValue && margin.Value < watts);
    }
}
