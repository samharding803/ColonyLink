using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    public static partial class CombatCommands
    {
        [Command("combat", "fight overview: your drafted people and the enemies in sight, weapons, range, distance, cover, turrets, fires", "Read")]
        public static object Overview(Args a)
        {
            Map m = CurrentMap();
            var mine = m.mapPawns.FreeColonistsSpawned.Concat(m.mapPawns.AllPawnsSpawned.Where(p => p.IsColonyMech)).ToList();
            var foes = m.mapPawns.AllPawnsSpawned.Where(p => !Kit.Mine(p) && p.HostileTo(Faction.OfPlayer) && Kit.Seen(p) && !p.Dead).ToList();
            object[] R(Pawn p, List<Pawn> others)
            {
                Verb v = p.equipment?.PrimaryEq?.PrimaryVerb ?? p.CurrentEffectiveVerb;
                Pawn near = others.Where(o => !o.Downed).OrderBy(o => o.Position.DistanceToSquared(p.Position)).FirstOrDefault();
                return new object[]
                {
                    p.ThingID,
                    p.LabelShort,
                    p.kindDef.label,
                    Kit.At(p),
                    Kit.Pct(p.health.summaryHealth.SummaryHealthPercent),
                    p.Downed ? "down" : p.InMentalState && Kit.Mine(p) ? p.MentalStateDef.label : p.Drafted ? "drafted" : Kit.Clean(p.GetJobReport()),
                    p.equipment?.Primary?.LabelNoCount ?? "melee",
                    v == null || v.IsMeleeAttack ? null : (object)v.verbProps.range,
                    near == null ? null : (object)Mathf.RoundToInt(near.Position.DistanceTo(p.Position))
                };
            }

            string[] cols =
            {
                "id",
                "name",
                "kind",
                "at",
                "hp%",
                "doing",
                "weapon",
                "range",
                "nearest"
            };
            return new Row
            {
                ["yours"] = Kit.Table(cols, mine.Select(p => R(p, foes))),
                ["enemies"] = Kit.Table(cols, foes.Select(p => R(p, mine)), 80),
                ["danger"] = m.dangerWatcher.DangerRating.ToString(),
                ["turrets"] = m.listerBuildings.AllBuildingsColonistOfClass<Building_TurretGun>().Select(t => (object)(t.ThingID + " " + t.LabelShort + " " + Kit.At(t) + (t.Active ? "" : " off"))).ToList(),
                ["fires"] = m.listerThings.ThingsOfDef(ThingDefOf.Fire).Count(Kit.Seen)
            };
        }

        [Command("aim", "hit chance of your shooters on a target, as the game shows it {ids, target: thing id}", "Read")]
        public static object Aim(Args a)
        {
            Thing t = Kit.Get(Text(a, "target"));
            return Kit.People(a).ToDictionary(p => p.LabelShort, p =>
            {
                if (!Kit.Mine(p))
                    throw new ArgumentException(p.LabelShort + " is not yours");
                Verb v = p.CurrentEffectiveVerb;
                if (v == null || v.IsMeleeAttack)
                    return "melee";
                if (p.Map != t.Map)
                    return "other map";
                float d = p.Position.DistanceTo(t.Position);
                if (!v.CanHitTargetFrom(p.Position, t))
                    return (object)(d > v.verbProps.range ? "out of range: " + Mathf.RoundToInt(d) + " of " + v.verbProps.range : "no clear line");
                var s = ShotReport.HitReportFor(p, v, t);
                return new Row
                {
                    ["hit%"] = Kit.Pct(s.TotalEstimatedHitChance),
                    ["cover%"] = Kit.Pct(1f - s.PassCoverChance),
                    ["dist"] = Mathf.RoundToInt(d)
                };
            });
        }

        [Command("sight", "can someone see or shoot between two cells {x,z, x2,z2} or, from one cell, over an area {x,z, cells/rects.. as to:{x,z,x2,z2}, range?}: a text map where # sees and . does not", "Read")]
        public static object Sight(Args a)
        {
            Map m = CurrentMap();
            IntVec3 c = Kit.Cell(a, m);
            if (!Has(a, "to"))
            {
                IntVec3 e = Kit.Cell(a, m, "x2", "z2");
                return new Row
                {
                    ["clear"] = GenSight.LineOfSight(c, e, m, true),
                    ["dist"] = c.DistanceTo(e)
                };
            }

            var cells = new HashSet<IntVec3>(Kit.Cells((Args)a["to"], m, 4000));
            float range = Has(a, "range") ? (float)Kit.Num(a["range"]) : 999f;
            int x1 = cells.Min(q => q.x), x2 = cells.Max(q => q.x), z1 = cells.Min(q => q.z), z2 = cells.Max(q => q.z);
            var rows = new List<object>();
            for (int z = z2; z >= z1; z--)
            {
                var s = new System.Text.StringBuilder();
                for (int x = x1; x <= x2; x++)
                {
                    var q = new IntVec3(x, 0, z);
                    s.Append(!cells.Contains(q) ? ' ' : q == c ? '@' : q.Fogged(m) ? '?' : c.DistanceTo(q) <= range && GenSight.LineOfSight(c, q, m, true) ? '#' : '.');
                }

                rows.Add(s.ToString());
            }

            return new Row
            {
                ["topLeft"] = x1 + "," + z2,
                ["rows"] = rows
            };
        }
    }
}
