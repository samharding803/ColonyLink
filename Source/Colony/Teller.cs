using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // The game offers this under Options, Gameplay, Modify storyteller, in commitment mode too.
    public static class Teller
    {
        static Storyteller Now => Current.Game?.storyteller ?? throw new InvalidOperationException("load a colony first");

        [Command("storyteller", "who tells the story of this colony, the difficulty, and what else could be chosen", "Read")]
        public static object Read(Args a) => new Row
        {
            ["storyteller"] = Now.def.label,
            ["difficulty"] = Now.difficultyDef.label,
            ["threats%"] = Kit.Pct(Now.difficulty.threatScale),
            ["storytellers"] = DefDatabase<StorytellerDef>.AllDefsListForReading.Where(d => d.listVisible).OrderBy(d => d.listOrder).Select(d => (object)d.label).ToList(),
            ["difficulties"] = DefDatabase<DifficultyDef>.AllDefsListForReading.Where(d => !d.isCustom).OrderBy(d => d.threatScale).Select(d => (object)(d.label + " (threats " + Kit.Pct(d.threatScale) + "%)")).ToList()
        };

        [Command("storyteller-set", "change the storyteller or difficulty of the colony being played, only when the player asks for it {storyteller?, difficulty?}; can be changed back at any time", "Act")]
        public static object Change(Args a)
        {
            Storyteller s = Now;
            StorytellerDef who = Has(a, "storyteller") ? Kit.Def<StorytellerDef>(Text(a, "storyteller"), "storyteller") : null;
            DifficultyDef hard = Has(a, "difficulty") ? Kit.Def<DifficultyDef>(Text(a, "difficulty"), "difficulty") : null;
            if (who == null && hard == null)
                throw new ArgumentException("give storyteller or difficulty; storyteller lists them");
            if (who != null && !who.listVisible)
                throw new ArgumentException("not offered");
            if (hard != null && hard.isCustom)
                throw new ArgumentException("custom difficulty has its own sliders, which the player sets under Options, Gameplay");
            var before = s.def.label + ", " + s.difficultyDef.label;
            if (who != null && who != s.def)
            {
                s.def = who;
                s.Notify_DefChanged();
            }

            if (hard != null)
            {
                s.difficulty.CopyFrom(hard);
                s.difficultyDef = hard;
                // As the game does when its own page closes, since some costs depend on the difficulty.
                foreach (ThingDef d in DefDatabase<ThingDef>.AllDefsListForReading.Where(x => x.costListForDifficulty != null))
                    d.costListForDifficulty.RecacheApplies();
                RecipeDefGenerator.ResetRecipeIngredientsForDifficulty();
            }

            return new Row { ["before"] = before, ["now"] = s.def.label + ", " + s.difficultyDef.label };
        }
    }
}
