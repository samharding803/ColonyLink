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

    // Compares what lies in stock with what people carry and wear. It only looks; weapons-best, equip and wear change it.
    public static class BestGear
    {
        const float LeastGain = 0.05f;

        static float Armor(Thing t) => t.GetStatValue(StatDefOf.ArmorRating_Sharp) + 0.5f * t.GetStatValue(StatDefOf.ArmorRating_Blunt);

        /// <summary>The gain in armor after taking off what does not fit together with it; null when the person cannot put it on.</summary>
        static float? Gain(Pawn p, Apparel x)
        {
            if (!x.PawnCanWear(p) || !ApparelUtility.HasPartsToWear(p, x.def) || CompBiocodable.IsBiocoded(x) && !CompBiocodable.IsBiocodedFor(x, p) || p.equipment?.Primary?.def.IsWeaponUsingProjectiles == true && x.def == ThingDefOf.Apparel_ShieldBelt)
                return null;
            var off = p.apparel.WornApparel.Where(w => !ApparelUtility.CanWearTogether(w.def, x.def, p.RaceProps.body)).ToList();
            return off.Any(p.apparel.IsLocked) ? (float?)null : Armor(x) - off.Sum(Armor);
        }

        [Command("gear-best", "compare all weapons and armor in stock with what people have: who should get which weapon, who which armor and why they do not put it on by themselves {ids?: only these people}; changes nothing", "Read")]
        public static object Compare(Args a)
        {
            Map m = CurrentMap();
            var only = Has(a, "ids") ? new HashSet<Pawn>(Items(a["ids"]).Select(x => Kit.FindPawn(x.ToString()))) : null;
            var people = m.mapPawns.FreeColonistsSpawned.Where(p => Weapons.Fights(p) && p.apparel != null && (only == null || only.Contains(p))).OrderByDescending(p => p.skills.GetSkill(SkillDefOf.Melee).Level + p.skills.GetSkill(SkillDefOf.Shooting).Level).ToList();
            var stock = m.listerThings.ThingsInGroup(ThingRequestGroup.Apparel).OfType<Apparel>().Where(x => !x.IsForbidden(Faction.OfPlayer) && !x.Position.Fogged(m) && !x.WornByCorpse && Armor(x) > LeastGain).ToList();
            var armor = new List<object[]>();
            foreach (Pawn p in people)
            {
                // The best piece first; what it replaces is then worn no longer, so one piece for each person keeps the answer true.
                var best = stock.Select(x => (x, gain: Gain(p, x))).Where(x => x.gain > LeastGain).OrderByDescending(x => x.gain).FirstOrDefault();
                if (best.x == null)
                    continue;
                stock.Remove(best.x);
                bool allowed = p.outfits?.CurrentApparelPolicy?.filter.Allows(best.x) != false;
                armor.Add(new object[] { p.LabelShort, best.x.ThingID, Kit.Clean(best.x.LabelCap), Kit.Pct(best.gain.Value), string.Join(", ", p.apparel.WornApparel.Where(w => !ApparelUtility.CanWearTogether(w.def, best.x.def, p.RaceProps.body)).Select(w => w.def.label)), !allowed ? "the clothing policy " + p.outfits.CurrentApparelPolicy.label + " forbids it" : !best.x.IsInAnyStorage() ? "it is not in storage" : "they may put it on by themselves" });
            }

            return new Row
            {
                ["weapons"] = Weapons.Best(m).Where(x => only == null || only.Contains(x.p)).Select(x => (object)(x.p.LabelShort + " (" + x.p.ThingID + "): " + Kit.Clean(x.t.LabelCap) + " " + x.t.ThingID + (x.now == null ? "" : " instead of " + Kit.Clean(x.now.LabelCap)))).ToList(),
                ["armor"] = Kit.Table(new[] { "who", "id", "piece", "moreArmor%", "takesOff", "status" }, armor),
                ["note"] = "one piece of armor for each person, the biggest gain; ask again after they wear it. " + (Coop.On ? "Use equip and wear." : "weapons-best apply:true does all weapon swaps, wear puts on armor.")
            };
        }
    }
}
