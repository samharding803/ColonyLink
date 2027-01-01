using System;

namespace ColonyLink
{
    // Keep forecasts distinct from observations. Null means the present data cannot give a time.
    public static class ReportMath
    {
        public static double? DaysUntil(long ageTicks, double targetYears, double rate, int ticksPerYear, int ticksPerDay)
        {
            if (rate <= 0 || !double.IsFinite(rate) || !double.IsFinite(targetYears) || ticksPerDay <= 0 || ticksPerYear <= 0)
                return null;
            double left = targetYears * ticksPerYear - ageTicks;
            return left <= 0 ? null : Math.Round(left / rate / ticksPerDay, 3);
        }

        public static double? BatteryHours(double storedWd, double spareW)
        {
            if (spareW >= 0 || !double.IsFinite(spareW) || storedWd < 0 || !double.IsFinite(storedWd))
                return null;
            return Math.Round(24 * storedWd / -spareW, 2);
        }
    }
}
