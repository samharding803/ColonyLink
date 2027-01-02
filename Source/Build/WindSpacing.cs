using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace ColonyLink
{
    // Wind paths may overlap each other, but neither may contain the other machine.
    internal static class WindSpacing
    {
        internal readonly record struct Site(IntVec3 At, Rot4 Rot, IntVec2 Size);

        static bool Blocks(Site source, Site other)
        {
            var footprint = GenAdj.OccupiedRect(other.At, other.Rot, other.Size);
            return WindTurbineUtility.CalculateWindCells(source.At, source.Rot, source.Size)
                .Any(c => footprint.Contains(c));
        }

        internal static void CheckPair(Site a, Site b)
        {
            if (Blocks(a,b) || Blocks(b,a))
                throw new ArgumentException($"Wind turbines at {a.At.x},{a.At.z} and {b.At.x},{b.At.z} obstruct one another. " +
                    "Only wind paths may overlap. For facing vanilla turbines use 13 cells or more between placement coordinates along the wind axis.");
        }

        internal static void Check(Map map, IEnumerable<(BuildableDef def, IntVec3 at, Rot4 rot)> parts)
        {
            List<Site> sites = null;
            foreach (var (def, at, rot) in parts)
            {
                if (def.defName != "WindTurbine") continue;
                if (sites == null)
                {
                    sites = new List<Site>();
                    foreach (var type in new[] { (ThingDef)def, def.blueprintDef, def.frameDef })
                    {
                        if (type == null) continue;
                        foreach (var t in map.listerThings.ThingsOfDef(type))
                            if (t.Spawned && Kit.Seen(t)) sites.Add(new Site(t.Position,t.Rotation,def.Size));
                    }
                }
                var next = new Site(at,rot,def.Size);
                foreach (var prior in sites) CheckPair(prior,next);
                sites.Add(next);
            }
        }
    }
}
