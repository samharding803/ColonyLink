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

    // Areas, policies, medicine, prisoners and slaves, research.
    public static partial class AssignCommands
    {
        internal static Row Row(Pawn p) => new Row
        {
            ["area"] = Kit.Try(() => p.playerSettings.SupportsAllowedAreas ? p.playerSettings.AreaRestrictionInPawnCurrentMap?.Label ?? "unrestricted" : null),
            ["clothes"] = Kit.Try(() => p.outfits?.CurrentApparelPolicy?.label),
            ["food"] = Kit.Try(() => p.foodRestriction?.CurrentFoodPolicy?.label),
            ["drugs"] = Kit.Try(() => p.drugs?.CurrentPolicy?.label),
            ["reading"] = Kit.Try(() => p.reading?.CurrentPolicy?.label),
            ["medicine"] = p.playerSettings?.medCare.ToString(),
            ["threat"] = p.playerSettings?.hostilityResponse.ToString(),
            ["bed"] = p.ownership?.OwnedBed?.ThingID
        };
        [Command("assign", "areas, clothes, food, drug and reading policies, medicine and beds of everyone, plus the choices", "Read")]
        public static object Assign(Args a)
        {
            Map m = CurrentMap();
            Game g = Current.Game;
            return new Row
            {
                ["people"] = m.mapPawns.FreeColonistsSpawned.Concat(m.mapPawns.PrisonersOfColonySpawned).Concat(m.mapPawns.SlavesOfColonySpawned).Distinct().ToDictionary(p => p.ThingID + " " + p.LabelShort, p => (object)Row(p)),
                ["areas"] = m.areaManager.AllAreas.Where(x => x.AssignableAsAllowed()).Select(x => (object)x.Label).ToList(),
                ["clothes"] = g.outfitDatabase.AllOutfits.Select(x => (object)x.label).ToList(),
                ["food"] = g.foodRestrictionDatabase.AllFoodRestrictions.Select(x => (object)x.label).ToList(),
                ["drugs"] = g.drugPolicyDatabase.AllPolicies.Select(x => (object)x.label).ToList(),
                ["reading"] = g.readingPolicyDatabase.AllReadingPolicies.Select(x => (object)x.label).ToList(),
                ["medicine"] = Enum.GetNames(typeof(MedicalCareCategory))
            };
        }

        static T Pick<T>(IEnumerable<T> all, string label, string what)
            where T : Policy => all.FirstOrDefault(x => string.Equals(x.label, label, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException("no " + what + " policy " + label + "; there are: " + string.Join(", ", all.Select(x => x.label)));
        [Command("assign-set", "give people or animals an area, policies or medicine {id or ids, area?: name or 'unrestricted', clothes?, food?, drugs?, reading?: policy names, medicine?: NoCare|NoMeds|HerbalOrWorse|NormalOrWorse|Best}", "Act")]
        public static object AssignSet(Args a)
        {
            Map m = CurrentMap();
            Game g = Current.Game;
            var who = Kit.People(a);
            foreach (Pawn p in who)
                if (!Kit.Mine(p))
                    throw new ArgumentException(p.LabelShort + " is not yours");
            string s = Text(a, "area");
            Area area = Kit.AllowedArea(m, s);
            var outfit = Has(a, "clothes") ? Pick(g.outfitDatabase.AllOutfits, Text(a, "clothes"), "clothes") : null;
            var food = Has(a, "food") ? Pick(g.foodRestrictionDatabase.AllFoodRestrictions, Text(a, "food"), "food") : null;
            var drug = Has(a, "drugs") ? Pick(g.drugPolicyDatabase.AllPolicies, Text(a, "drugs"), "drug") : null;
            var read = Has(a, "reading") ? Pick(g.readingPolicyDatabase.AllReadingPolicies, Text(a, "reading"), "reading") : null;
            MedicalCareCategory? med = Has(a, "medicine") ? Kit.Enumerated<MedicalCareCategory>(Text(a, "medicine")) : (MedicalCareCategory? )null;
            var skipped = new List<object>();
            foreach (Pawn p in who)
            {
                if (s != null)
                {
                    if (p.playerSettings?.SupportsAllowedAreas == true)
                        p.playerSettings.AreaRestrictionInPawnCurrentMap = area;
                    else
                        skipped.Add(p.LabelShort + " takes no area");
                }

                if (outfit != null)
                {
                    if (p.outfits != null)
                        p.outfits.CurrentApparelPolicy = outfit;
                    else
                        skipped.Add(p.LabelShort + " takes no clothes policy");
                }

                if (food != null)
                {
                    if (p.foodRestriction?.Configurable == true)
                        p.foodRestriction.CurrentFoodPolicy = food;
                    else
                        skipped.Add(p.LabelShort + " takes no food policy");
                }

                if (drug != null)
                {
                    if (p.drugs != null)
                        p.drugs.CurrentPolicy = drug;
                    else
                        skipped.Add(p.LabelShort + " takes no drug policy");
                }

                if (read != null)
                {
                    if (p.reading != null)
                        p.reading.CurrentPolicy = read;
                    else
                        skipped.Add(p.LabelShort + " takes no reading policy");
                }

                if (med != null && p.playerSettings != null)
                    p.playerSettings.medCare = med.Value;
            }

            return new Row
            {
                ["now"] = who.Take(20).ToDictionary(p => p.ThingID + " " + p.LabelShort, p => (object)Row(p)),
                ["skipped"] = skipped.Count > 0 ? skipped : null
            };
        }
    }
}
