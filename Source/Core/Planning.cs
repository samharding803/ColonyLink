using System;

namespace ColonyLink
{
    // Pure calculations shared with the offline regression tests.
    public static class Planning
    {
        public static float Score(string by, float xp, float hours, float lost, int units, float need)
        {
            switch (by)
            {
                case "silver": return xp / lost;
                case "material": return xp / units;
                case "hour": return xp / hours;
                // Minimize total whole cycles' material cost or time to finish the final build.
                case "least": return -Cycles(need, xp) * (units > 0 ? units : lost);
                case "fastest": return -Cycles(need, xp) * hours;
                default: throw new ArgumentException("by must be silver, material, hour, least or fastest");
            }
        }

        public static int Cycles(float need, float xp) => need <= 0 ? 0 : (int)Math.Ceiling(need / xp);

        public static float Shortfall(float load, float generation, float use) =>
            Math.Max(0f, load + use - generation);
    }
}
