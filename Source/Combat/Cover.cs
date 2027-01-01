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

    // Range and cover between places, also when no enemy is there yet.
    public static class Cover
    {
        [Command("cover", "compare shooting spots before a fight {x,z or x,z,x2,z2 or cells/rects: where your people would stand, against: \"x,z\" where the enemy would be, ids?: your shooters or turrets, default everyone armed}: distance, clear shot, how much cover each side has there, and who is in range with what chance", "Read")]
        public static object Spots(Args a)
        {
            Map m = CurrentMap();
            string[] p = (Text(a, "against") ?? throw new ArgumentException("missing against: \"x,z\"")).Split(',');
            if (p.Length != 2 || !int.TryParse(p[0].Trim(), out int ex) || !int.TryParse(p[1].Trim(), out int ez))
                throw new ArgumentException("against is a cell as \"x,z\"");
            var foe = new IntVec3(ex, 0, ez);
            if (!foe.InBounds(m) || foe.Fogged(m))
                throw new ArgumentException("against is not a cell you can see");
            var spots = Kit.Cells(a, m, 2500).Where(c => c.Standable(m) && !c.Fogged(m) && c != foe).ToList();
            if (spots.Count == 0)
                throw new ArgumentException("nobody can stand there");
            var rows = spots.Select(c => (c, clear: Clear(c, foe, m), mine: CoverUtility.CalculateOverallBlockChance(c, foe, m), theirs: CoverUtility.CalculateOverallBlockChance(foe, c, m), d: c.DistanceTo(foe))).OrderByDescending(x => x.clear).ThenByDescending(x => x.mine - x.theirs).ThenBy(x => x.d).ToList();
            var best = rows[0];
            var list = Has(a, "ids") || Has(a, "id") ? Kit.GetMany(Kit.Names(a)) : m.mapPawns.FreeColonistsSpawned.Where(x => !x.Downed && x.equipment?.Primary != null).Cast<Thing>().Concat(m.listerBuildings.AllBuildingsColonistOfClass<Building_TurretGun>()).ToList();
            var who = list.Select(t => Shooter(t, m, foe, best.c, best.theirs)).Where(r => r != null).ToList();
            return new Row
            {
                ["against"] = Kit.At(foe),
                ["spots"] = Kit.Table(new[] { "at", "dist", "clearShot", "yourCover%", "enemyCover%", "roof" }, rows.Take(40).Select(x => new object[] { Kit.At(x.c), Math.Round(x.d, 1), x.clear, Kit.Pct(x.mine), Kit.Pct(x.theirs), x.c.Roofed(m) }), 40),
                ["spotsInAll"] = rows.Count,
                ["best"] = Kit.At(best.c) + (best.clear ? "" : ", but no spot has a clear shot"),
                ["shooters"] = who,
                ["note"] = "Best spot first: a clear shot, then the most cover for you against the least for them. Cover % is the share of shots it stops. People are reckoned from the best spot, turrets from where they are. hit% leaves out weather, darkness, smoke and body size; aim gives the exact chance once an enemy is there. Cover works only from about the direction of the shooter, and less when they are within 3 tiles."
            };
        }

        static Row Shooter(Thing t, Map m, IntVec3 foe, IntVec3 spot, float theirs)
        {
            Verb v = t is Pawn p ? p.equipment?.PrimaryEq?.PrimaryVerb : (t as Building_TurretGun)?.GunCompEq?.PrimaryVerb;
            if (v == null || !Kit.Seen(t) || t.Faction != Faction.OfPlayer)
                return null;
            if (v.IsMeleeAttack)
                return new Row { ["name"] = t.LabelShort, ["weapon"] = v.EquipmentSource?.LabelNoCount, ["melee"] = true };
            IntVec3 from = t is Pawn ? spot : t.Position;
            float d = from.DistanceTo(foe);
            float least = v.verbProps.EffectiveMinRange(true);
            bool near = d <= v.EffectiveRange && d >= least;
            var r = new Row
            {
                ["name"] = t.LabelShort,
                ["from"] = Kit.At(from),
                ["weapon"] = v.EquipmentSource == null ? null : Kit.Clean(v.EquipmentSource.LabelNoCount),
                ["range"] = Math.Round(v.EffectiveRange, 1),
                ["minRange"] = least > 1.5f ? least : (object)null,
                ["dist"] = Math.Round(d, 1),
                ["inRange"] = near,
                ["clearShot"] = Clear(from, foe, m)
            };
            if (near)
            {
                float hit = v.verbProps.GetHitChanceFactor(v.EquipmentSource, d) * ShotReport.HitFactorFromShooter(t, d);
                float hide = from == spot ? theirs : CoverUtility.CalculateOverallBlockChance(foe, from, m);
                r["hit%"] = Kit.Pct(hit * (1f - hide));
                r["shotsSpreadOver"] = v.verbProps.ForcedMissRadius > 0.5f ? Math.Round(v.verbProps.ForcedMissRadius, 1) : (object)null;
            }

            return r;
        }

        // Shooters lean around corners, as in the game.
        internal static bool Clear(IntVec3 from, IntVec3 to, Map m)
        {
            if (GenSight.LineOfSight(from, to, m, true))
                return true;
            var lean = new List<IntVec3>();
            ShootLeanUtility.LeanShootingSourcesFromTo(from, to, m, lean);
            return lean.Any(c => GenSight.LineOfSight(c, to, m, true));
        }
    }
}
