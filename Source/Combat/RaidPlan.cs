using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // Who attacks and how, who can answer, and where each of them should stand.
    public static class RaidPlan
    {
        static string How(Lord l, Pawn p)
        {
            if (Fight.Leaving(p))
                return "leaving";
            if (p.InMentalState)
                return "manhunting: they go straight for people, not buildings; stay behind doors and shoot them in a doorway";
            LordToil t = l?.CurLordToil;
            if (t == null)
                return "no common plan";
            string name = t.GetType().Name;
            if (t is LordToil_Siege)
                return "siege: they set up mortars and shell you from afar until driven off; hurting them a little makes them attack at once, so a sniper or a mortar hit pulls them into your defense";
            if (t is LordToil_Stage)
                return "gathering first: they attack 2 to 6 hours after arriving, or at once when they lose 3 in 10";
            if (t is LordToil_AssaultColonySappers)
                return "sappers: they dig a straight way toward the beds and skip the kill box";
            if (t is LordToil_AssaultColonyBreaching)
                return "breachers: they blast through walls toward the beds and skip the kill box";
            if (t is LordToil_KidnapCover || l.LordJob is LordJob_Kidnap)
                return "carrying people off: shoot the carriers first";
            if (t is LordToil_StealCover || l.LordJob is LordJob_Steal)
                return "stealing and leaving";
            if (t is LordToil_AssaultColony)
                return "normal assault: they fight people within about 65 tiles, then walk to a random building of yours they can reach";
            return name.Replace("LordToil_", "");
        }

        static Verb Gun(Pawn p) => p.equipment?.PrimaryEq?.PrimaryVerb ?? p.CurrentEffectiveVerb;
        static float Range(Pawn p) => Gun(p) is Verb v && !v.IsMeleeAttack ? v.EffectiveRange : 0f;
        static bool Blast(Pawn p) => Gun(p) is Verb v && (v.verbProps.CausesExplosion || v.verbProps.ForcedMissRadius > 0.5f);

        [Command("raid-plan", "a fight in one answer {fight?: \"x,z\" where you want to meet them, such as the inside end of the kill box; with it everyone gets a spot to stand}: who attacks and how, their way in, what your fighters can do, spots, and warnings. Then check with the player before moving anyone", "Read")]
        public static object Plan(Args a)
        {
            Map m = CurrentMap();
            var foes = Fight.Foes(m);
            if (foes.Count == 0)
                throw new InvalidOperationException("no enemy in sight wants to fight; some may still be on the way. checkup shows how ready you are, raid-routes where attackers would come in");
            var warn = new List<object>();
            var groups = new List<object>();
            var beds = m.listerBuildings.AllBuildingsColonistOfClass<Building_Bed>().Where(b => b.def.building.bed_humanlike && b.OwnersForReading.Any()).Select(b => b.Position).ToList();
            IntVec3 home = beds.Count > 0 ? beds.OrderBy(b => beds.Sum(o => o.DistanceTo(b))).First() : m.mapPawns.FreeColonistsSpawned.First().Position;
            float longest = foes.Max(Range);
            foreach (var g in foes.GroupBy(p => (p.GetLord(), p.Faction)))
            {
                var l = g.ToList();
                IntVec3 mid = l.OrderBy(p => l.Sum(o => o.Position.DistanceTo(p.Position))).First().Position;
                string how = How(g.Key.Item1, l[0]);
                var r = new Row
                {
                    ["who"] = g.Key.Item2?.Name,
                    ["count"] = l.Count,
                    ["at"] = Kit.At(mid),
                    ["how"] = how,
                    ["kinds"] = l.GroupBy(p => p.kindDef.label + (p.equipment?.Primary == null ? "" : ", " + p.equipment.Primary.def.label)).OrderByDescending(x => x.Count()).Take(15).Select(x => (object)(x.Count() + " " + x.Key)).ToList(),
                    ["shooters"] = l.Count(p => Range(p) > 0f),
                    ["longestRange"] = Math.Round(l.Max(Range), 1),
                    ["explosives"] = l.Count(Blast),
                    ["armorSharp%"] = Kit.Pct(l.Average(p => PawnCommands.Armor(p, StatDefOf.ArmorRating_Sharp))),
                    ["strength"] = Mathf.RoundToInt(l.Sum(p => p.kindDef.combatPower)),
                    ["tilesFromBeds"] = Mathf.RoundToInt(mid.DistanceTo(home))
                };
                bool digs = how.StartsWith("sappers") || how.StartsWith("breachers");
                if (how != "leaving")
                {
                    object way = digs ? null : RaidRoutes.Way(m, mid, home, RaidRoutes.Walk, null);
                    r["walk"] = way ?? (digs ? null : "no open way to the beds from there: they smash what they reach outside, then break in");
                    if (way == null)
                        r["dig"] = RaidRoutes.Way(m, mid, home, RaidRoutes.Break, null);
                    if (way is Row w)
                        r["earliestArrival"] = Lookout.Hours((int)((int)w["tiles"] / Mathf.Max(0.5f, l.Max(p => p.GetStatValue(StatDefOf.MoveSpeed))) * 60f));
                }

                if (digs)
                    warn.Add("This group skips the kill box. Meet it where dig comes through your wall, from inside and behind cover.");
                if (l.Any(p => p.RaceProps.IsMechanoid))
                    warn.Add("Mechanoids do not burn, feel no heat or pain and never flee; EMP stuns them, and melee fighters in heavy armor tie up the shooters among them.");
                groups.Add(r);
            }

            if (foes.Any(Blast))
                warn.Add("They have explosive or area weapons: keep people at least 3 tiles apart and kill those carriers first.");
            var mine = m.mapPawns.FreeColonistsSpawned.Concat(m.mapPawns.SlavesOfColonySpawned).Concat(m.mapPawns.AllPawnsSpawned.Where(p => p.IsColonyMech)).Distinct().Where(p => !p.DevelopmentalStage.Baby()).ToList();
            var fighters = mine.Where(p => !p.Downed && !p.InMentalState && !p.WorkTagIsDisabled(WorkTags.Violent) && p.DevelopmentalStage != DevelopmentalStage.Child).ToList();
            foreach (Pawn p in mine)
            {
                Pawn near = foes.OrderBy(f => f.Position.DistanceToSquared(p.Position)).First();
                float d = near.Position.DistanceTo(p.Position);
                if (d < 50f && !p.Drafted && p.Position.UsesOutdoorTemperature(m))
                    warn.Add(p.LabelShort + " is outdoors at " + Kit.At(p) + ", " + Mathf.RoundToInt(d) + " tiles from the nearest enemy: call them in first.");
            }

            float ours = fighters.Select(Range).DefaultIfEmpty(0f).Max();
            if (longest > ours && ours > 0f)
                warn.Add("They shoot farther (" + Math.Round(longest) + ") than anyone of yours (" + Math.Round(ours) + "): do not trade shots in the open; make them come around a corner.");
            Dictionary<Pawn, string> spots = null;
            if (Has(a, "fight"))
                spots = Spots(m, RaidRoutes.Spot(Text(a, "fight"), m), fighters, foes, home, foes.Any(Blast), warn);
            object[] R(Pawn p)
            {
                string note = !fighters.Contains(p) ? p.Downed ? "down" : p.InMentalState ? p.MentalStateDef.label : p.DevelopmentalStage == DevelopmentalStage.Child ? "child, keep inside" : "will not fight" : p.health.summaryHealth.SummaryHealthPercent < 0.7f || p.health.hediffSet.BleedRateTotal > 0.1f ? "hurt, keep back" : null;
                return new object[] { p.ThingID, p.LabelShort, Kit.At(p), p.equipment?.Primary?.LabelNoCount ?? "nothing", Range(p) > 0f ? (object)Math.Round(Range(p), 1) : null, p.skills?.GetSkill(Range(p) > 0f ? SkillDefOf.Shooting : SkillDefOf.Melee).Level, Kit.Pct(PawnCommands.Armor(p, StatDefOf.ArmorRating_Sharp)), Kit.Pct(p.health.summaryHealth.SummaryHealthPercent), note, spots != null && spots.TryGetValue(p, out string s) ? s : null };
            }

            var turrets = m.listerBuildings.AllBuildingsColonistOfClass<Building_TurretGun>().ToList();
            int off = turrets.Count(t => !t.Active && !t.def.building.IsMortar);
            if (off > 0)
                warn.Add(off + " turrets are off or have no power.");
            return new Row
            {
                ["enemies"] = groups,
                ["yours"] = Kit.Table(new[] { "id", "name", "at", "weapon", "range", "skill", "armorSharp%", "hp%", "note", "stand" }, mine.OrderByDescending(fighters.Contains).ThenByDescending(Range).Select(R)),
                ["turrets"] = turrets.Count(t => !t.def.building.IsMortar),
                ["mortars"] = turrets.Count(t => t.def.building.IsMortar),
                ["medicine"] = Lookout.Medicine(m),
                ["warnings"] = warn.Distinct().ToList(),
                ["next"] = spots == null ? "Give fight to get a spot for everyone; raid-routes helps to choose it." : "Spots are a suggestion from range, cover and a clear shot to the fight cell. After a yes: draft, move, then tick in short steps with aim and combat between them. Afterwards: raid-review, care, doors shut."
            };
        }

        static Dictionary<Pawn, string> Spots(Map m, IntVec3 fight, List<Pawn> fighters, List<Pawn> foes, IntVec3 home, bool blasts, List<object> warn)
        {
            var spots = new Dictionary<Pawn, string>();
            var foe = foes.OrderBy(f => foes.Sum(o => o.Position.DistanceTo(f.Position))).First().Position;
            var taken = new List<IntVec3>();
            // Of two spots, the one on the home side of the fight is where the enemy is not.
            bool Behind(IntVec3 c) => c.DistanceTo(foe) >= fight.DistanceTo(foe) || c.DistanceTo(home) <= fight.DistanceTo(home);
            var shooters = fighters.Where(p => Range(p) > 0f).OrderBy(Range).ToList();
            if (shooters.Count > 0)
            {
                float reach = Mathf.Min(45f, shooters.Max(Range));
                var all = GenRadial.RadialCellsAround(fight, reach, false).Where(c => c.InBounds(m) && !c.Fogged(m) && c.Standable(m) && c.GetDoor(m) == null && Behind(c) && Cover.Clear(c, fight, m)).Select(c => (c, d: c.DistanceTo(fight), mine: CoverUtility.CalculateOverallBlockChance(c, fight, m), theirs: CoverUtility.CalculateOverallBlockChance(fight, c, m))).Where(x => x.d >= 4f).ToList();
                foreach (Pawn p in shooters)
                {
                    float r = Range(p), want = Mathf.Clamp(r * 0.75f, 6f, 26f), apart = blasts ? 3f : 1f;
                    float least = Gun(p).verbProps.EffectiveMinRange(true);
                    var best = all.Where(x => x.d <= r - 0.5f && x.d > least && !taken.Any(t => t.DistanceTo(x.c) < apart)).OrderByDescending(x => x.mine - x.theirs * 0.5f - Mathf.Abs(x.d - want) / 40f).Take(60).FirstOrDefault(x => p.CanReach(x.c, PathEndMode.OnCell, Danger.Deadly));
                    if (best.d < 1f)
                    {
                        spots[p] = "no spot in range with a clear shot";
                        continue;
                    }

                    taken.Add(best.c);
                    spots[p] = Kit.At(best.c) + ", " + Mathf.RoundToInt(best.d) + " tiles, cover " + Kit.Pct(best.mine) + "%";
                }

                if (spots.Values.All(s => s.StartsWith("no spot")))
                    warn.Add("Nobody has a clear shot at the fight cell from your side: choose another cell or open a line to it.");
                else if (spots.Values.Any(s => s.EndsWith("cover 0%")))
                    warn.Add("Some spots have no cover: sandbags or barricades there would stop about half the shots.");
            }

            foreach (Pawn p in fighters.Where(p => Range(p) <= 0f && p.equipment?.Primary != null).OrderByDescending(p => PawnCommands.Armor(p, StatDefOf.ArmorRating_Sharp)))
            {
                IntVec3 c = GenRadial.RadialCellsAround(fight, 8f, false).FirstOrDefault(q => q.InBounds(m) && !q.Fogged(m) && q.Standable(m) && Behind(q) && !taken.Contains(q) && p.CanReach(q, PathEndMode.OnCell, Danger.Deadly));
                if (!c.IsValid || c == default(IntVec3))
                    continue;
                taken.Add(c);
                bool weak = PawnCommands.Armor(p, StatDefOf.ArmorRating_Sharp) < 0.5f;
                spots[p] = Kit.At(c) + ", block with melee" + (weak ? "; thin armor, only as a reserve" : "");
            }

            return spots;
        }
    }
}
