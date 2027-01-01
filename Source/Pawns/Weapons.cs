using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // Gives the best weapons to the people who make the most of them, also when someone else holds them now.
    public static class Weapons
    {
        sealed class Swap
        {
            public Pawn Who;
            public Thing Weapon;
            public int Until;
        }

        static readonly List<Swap> running = new List<Swap>();
        const float Better = 1.15f, UsualRange = 20f;

        static Pawn Holder(Thing t) => (t.ParentHolder as Pawn_EquipmentTracker)?.pawn;
        internal static bool Fights(Pawn p) => !p.WorkTagIsDisabled(WorkTags.Violent) && !p.DevelopmentalStage.Juvenile() && p.equipment != null && p.skills != null && !p.IsQuestLodger();

        /// <summary>Damage each second at a usual distance, before the person's own skill.</summary>
        static float Power(Thing t)
        {
            if (!t.def.IsRangedWeapon)
                return t.GetStatValue(StatDefOf.MeleeWeapon_AverageDPS);
            VerbProperties v = t.def.Verbs.FirstOrDefault(x => x.isPrimary && x.defaultProjectile?.projectile != null);
            // One-use launchers and things that throw no bullets are not for every day.
            if (v == null || v.CausesExplosion || t.def.weaponTags != null && t.def.weaponTags.Contains("GunSingleUse"))
                return 0f;
            int burst = Mathf.Max(1, v.burstShotCount);
            float time = v.warmupTime + t.GetStatValue(StatDefOf.RangedWeapon_Cooldown) + ((burst - 1) * v.ticksBetweenBurstShots).TicksToSeconds();
            float near = Mathf.Min(UsualRange, v.range);
            return v.defaultProjectile.projectile.GetDamageAmount(t) * burst / Mathf.Max(0.1f, time) * v.GetHitChanceFactor(t, near) * Mathf.Lerp(0.6f, 1.1f, v.range / 40f);
        }

        // Skill counts more than the weapon's kind, and nobody is pushed from guns to blades or back without a clear gain.
        static float Value(Pawn p, Thing t)
        {
            bool gun = t.def.IsRangedWeapon;
            if (gun && p.WorkTagIsDisabled(WorkTags.Shooting))
                return 0f;
            float skill = p.skills.GetSkill(gun ? SkillDefOf.Shooting : SkillDefOf.Melee).Level;
            float other = p.skills.GetSkill(gun ? SkillDefOf.Melee : SkillDefOf.Shooting).Level;
            bool brawler = p.story?.traits?.HasTrait(TraitDefOf.Brawler) == true;
            float fit = brawler ? gun ? 0f : 1.5f : gun ? 1f : other >= skill ? 0.35f : 0.8f;
            return Power(t) * (0.4f + skill / 12f) * fit;
        }

        internal static List<(Pawn p, Thing t, Thing now)> Best(Map m)
        {
            var people = m.mapPawns.FreeColonistsSpawned.Where(p => Fights(p) && !p.Downed).ToList();
            var pool = m.listerThings.ThingsInGroup(ThingRequestGroup.Weapon).Where(t => t is ThingWithComps && !t.IsForbidden(Faction.OfPlayer) && !t.Position.Fogged(m) && !t.IsBurning()).Concat(people.Select(p => (Thing)p.equipment.Primary).Where(t => t != null)).ToList();
            var free = new HashSet<Thing>(pool);
            var r = new List<(Pawn, Thing, Thing)>();
            // The most skilled choose first.
            foreach (Pawn p in people.OrderByDescending(p => Mathf.Max(p.skills.GetSkill(SkillDefOf.Shooting).Level, p.skills.GetSkill(SkillDefOf.Melee).Level)))
            {
                Thing now = p.equipment.Primary;
                if (now != null && EquipmentUtility.IsBondedTo(now, p))
                {
                    free.Remove(now);
                    continue;
                }

                Thing best = free.Where(t => t != now && EquipmentUtility.CanEquip(t, p) && !EquipmentUtility.AlreadyBondedToWeapon(t, p) && t.TryGetComp<CompBladelinkWeapon>() == null).OrderByDescending(t => Value(p, t)).FirstOrDefault();
                float has = now == null || !free.Contains(now) ? 0f : Value(p, now);
                if (best != null && Value(p, best) > Mathf.Max(0.5f, has * Better))
                {
                    free.Remove(best);
                    r.Add((p, best, now));
                }
                else if (now != null)
                    free.Remove(now);
            }

            return r;
        }

        [Command("weapons-best", "who should have which weapon, from stock and from each other, by skill and by damage at 20 tiles {apply?: true orders the swaps, only?: [pawn ids]}; without apply it only shows them. People without armor are listed too", "Act")]
        public static object Show(Args a)
        {
            Map m = CurrentMap();
            var only = Has(a, "only") ? new HashSet<string>(Items(a["only"]).Select(x => Kit.FindPawn(x.ToString()).ThingID)) : null;
            var l = Best(m).Where(x => only == null || only.Contains(x.p.ThingID)).ToList();
            bool apply = Bool(a, "apply") == true;
            if (apply)
            {
                if (m.dangerWatcher.DangerRating == StoryDanger.High)
                    throw new InvalidOperationException("not in the middle of a fight");
                running.Clear();
                running.AddRange(l.Select(x => new Swap { Who = x.p, Weapon = x.t, Until = Find.TickManager.TicksGame + 30000 }));
                Step();
            }

            return new Row
            {
                [apply ? "swapping" : "better"] = l.Select(x => (object)(x.p.LabelShort + ": " + Kit.Clean(x.t.LabelCap) + (Holder(x.t) is Pawn h ? " from " + h.LabelShort : "") + (x.now == null ? "" : " instead of " + Kit.Clean(x.now.LabelCap)))).ToList(),
                ["withoutArmor"] = m.mapPawns.FreeColonistsSpawned.Where(p => Fights(p) && p.apparel != null && !p.apparel.WornApparel.Any(w => w.GetStatValue(StatDefOf.ArmorRating_Sharp) >= 0.4f)).Select(p => (object)p.LabelShort).ToList()
            };
        }

        public static void Check()
        {
            if (running.Count > 0)
                Step();
        }

        // A weapon in someone's hands is put down first, and then the new owner takes it up.
        static void Step()
        {
            int tick = Find.TickManager.TicksGame;
            running.RemoveAll(s => s.Weapon.Destroyed || s.Who.Dead || !s.Who.Spawned || s.Who.Downed || s.Who.equipment.Primary == s.Weapon || tick > s.Until || Current.Game == null || !Find.Maps.Contains(s.Who.Map));
            foreach (Swap s in running)
            {
                if (s.Weapon.Spawned)
                {
                    if (s.Who.CurJobDef == JobDefOf.Equip || s.Who.InMentalState || !s.Who.CanReach(s.Weapon, PathEndMode.ClosestTouch, Danger.Some))
                        continue;
                    s.Weapon.SetForbidden(false, false);
                    Job j = JobMaker.MakeJob(JobDefOf.Equip, s.Weapon);
                    j.count = 1;
                    s.Who.jobs.TryTakeOrderedJob(j, JobTag.Misc);
                }
                else if (Holder(s.Weapon) is Pawn h && h.CurJobDef != JobDefOf.DropEquipment && !h.InMentalState && !h.Downed)
                    h.jobs.TryTakeOrderedJob(JobMaker.MakeJob(JobDefOf.DropEquipment, s.Weapon), JobTag.Misc);
            }
        }
    }
}
