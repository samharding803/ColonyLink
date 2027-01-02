using System;
using System.Collections.Generic;
using System.Linq;

namespace ColonyLink
{
    // Keep advice conservative when a build order or a projected yield is all we have.
    public static class PlannerMath
    {
        public static int CropCells(double demand, double days, double nutrition)
        {
            if (!(demand > 0 && days > 0 && nutrition > 0))
                throw new ArgumentException("positive demand, cycle and yield required");
            return checked((int)Math.Ceiling(demand * days / nutrition));
        }

        // Exact runs only. A bounding rectangle could include excluded terrain or a different zone.
        public static IEnumerable<int[]> Runs(IEnumerable<(int x, int z)> cells)
        {
            foreach (var row in cells.GroupBy(c => c.z).OrderBy(r => r.Key))
            {
                int start = row.Min(c => c.x), end = start;
                foreach (var x in row.Select(c => c.x).OrderBy(x => x))
                {
                    if (x > end + 1)
                    {
                        yield return new[] { start, row.Key, end, row.Key };
                        start = x;
                    }
                    end = x;
                }
                yield return new[] { start, row.Key, end, row.Key };
            }
        }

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
