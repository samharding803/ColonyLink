using System;

namespace ColonyLink
{
    // All values are nutrition, except consumption (nutrition per day). Fodder is
    // excluded from the human food pool. Sharing is a stress case, not a forecast.
    public readonly struct NutritionBudget
    {
        public readonly float People, Animals, Edible, Stored, Spoiling;

        public NutritionBudget(float people, float animals, float edible, float stored, float spoiling)
        {
            People = Math.Max(0f, people);
            Animals = Math.Max(0f, animals);
            Edible = Math.Max(0f, edible);
            Stored = Math.Clamp(stored, 0f, Edible);
            Spoiling = Math.Clamp(spoiling, 0f, Edible);
        }

        public float? Days => People > 0f ? Edible / People : null;
        public float? StoredDays => People > 0f ? Stored / People : null;
        public float? SharedDays => People > 0f ? Edible / (People + Animals) : null;
        public float? AfterSpoilageDays => People > 0f ? (Edible - Spoiling) / People : null;
        public float Gap(int days) => Math.Max(0f, People * Math.Max(0, days) - Edible);
        public float GapAfterSpoilage(int days) => Math.Max(0f, People * Math.Max(0, days) - Edible + Spoiling);
    }
}
