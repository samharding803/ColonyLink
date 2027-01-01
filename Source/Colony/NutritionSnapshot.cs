using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using RimWorld;
using UnityEngine;
using Verse;

namespace ColonyLink
{
    // The map, current frame and simulation tick must all match. In particular a
    // paused game can still change policies, forbidden stacks and allowed areas.
    internal sealed class NutritionSnapshot
    {
        static readonly ConditionalWeakTable<Map, NutritionSnapshot> cache = new();
        readonly int frame, tick;
        public readonly NutritionBudget Budget;
        public readonly Dictionary<string, float> Stock = new Dictionary<string, float>();
        public readonly int SpoilingStacks, UnreachableStacks, DietExcludedStacks;
        public readonly List<string> NoMatch = new List<string>();

        public static NutritionSnapshot Read(Map m)
        {
            int frame = Time.frameCount, tick = Find.TickManager.TicksGame;
            if (cache.TryGetValue(m, out var prior) && prior.frame == frame && prior.tick == tick)
                return prior;
            var result = new NutritionSnapshot(m, frame, tick);
            cache.Remove(m);
            cache.Add(m, result);
            return result;
        }

        static float Eats(Pawn p) => p.needs?.food == null ? 0f :
            p.needs.food.FoodFallPerTickAssumingCategory(HungerCategory.Fed, true) * GenDate.TicksPerDay;

        static bool EdibleBy(Pawn p, Thing food) =>
            (!p.DevelopmentalStage.Baby() || food.def.IsNutritionGivingIngestibleForHumanlikeBabies)
            && (p.foodRestriction?.CurrentFoodPolicy?.Allows(food) ?? true)
            && FoodUtility.WillEat(p, food);

        NutritionSnapshot(Map m, int frame, int tick)
        {
            this.frame = frame;
            this.tick = tick;
            var residents = m.mapPawns.FreeColonistsAndPrisonersSpawned.Concat(m.mapPawns.SlavesOfColonySpawned)
                .Where(Kit.Mine).Distinct().ToList();
            var mobile = residents.Where(p => !p.Downed && !p.DevelopmentalStage.Baby() && !p.IsPrisoner).ToList();
            var demand = residents.Select(p => (pawn: p, daily: Eats(p))).Where(x => x.daily > 0f).ToList();
            var eaters = demand.Select(x => x.pawn).ToList();
            var unmatched = new List<Pawn>(eaters);
            float edible = 0f, stored = 0f, spoils = 0f;
            foreach (Thing t in m.listerThings.ThingsInGroup(ThingRequestGroup.FoodSourceNotPlantOrTree))
            {
                if (t.def.category != ThingCategory.Item || t is Corpse || !t.def.IsNutritionGivingIngestible
                    || !t.IngestibleNow || t.IsForbidden(Faction.OfPlayer) || t.Position.Fogged(m)
                    || t.Faction != null && t.Faction != Faction.OfPlayer
                    || t.TryGetComp<CompRottable>() is CompRottable rot && rot.Stage != RotStage.Fresh)
                    continue;
                float n = t.GetStatValue(StatDefOf.Nutrition) * t.stackCount;
                if (n <= 0f) continue;
                bool human = t.def.ingestible.HumanEdible;
                bool taboo = FoodUtility.IsHumanlikeCorpseOrHumanlikeMeat(t, t.def);
                string kind = !human ? "animal feed" : taboo ? "human meat" : t.def.ingestible.IsMeal ? "meals"
                    : t.def.ingestible.preferability == FoodPreferability.RawBad ? "raw, to be cooked" : "ready to eat";
                Stock[kind] = Stock.GetValueOrDefault(kind) + n;
                if (!human || taboo) continue;

                // Once all diets have at least one candidate, stop at the first
                // matching eater. Do not count a shared stack once per person.
                if (!eaters.Any(p => EdibleBy(p, t)))
                {
                    DietExcludedStacks++;
                    continue;
                }
                if (!mobile.Any(p => t.Position.InAllowedArea(p) && p.CanReach(t, Verse.AI.PathEndMode.Touch, Danger.Some)))
                {
                    UnreachableStacks++;
                    continue;
                }
                unmatched.RemoveAll(p => EdibleBy(p, t));
                edible += n;
                if (t.IsInAnyStorage()) stored += n;
                if (t.TryGetComp<CompRottable>() is CompRottable c && c.Active && c.TicksUntilRotAtCurrentTemp < 2 * GenDate.TicksPerDay)
                {
                    spoils += n;
                    SpoilingStacks++;
                }
            }
            NoMatch.AddRange(unmatched.Select(p => p.LabelShort));
            float animals = m.mapPawns.ColonyAnimals.Where(p => p.Spawned && Kit.Mine(p)).Sum(Eats);
            Budget = new NutritionBudget(demand.Sum(x => x.daily), animals, edible, stored, spoils);
        }
    }
}
