using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace ColonyLink
{
    using Row = Dictionary<string, object>;

    // The same answer for every building order and its preview: how many, where, what it costs and what is missing.
    public sealed class Placing
    {
        readonly Map map;
        readonly bool preview;
        readonly Dictionary<string, object> kinds = new Dictionary<string, object>();
        readonly Dictionary<ThingDef, int> cost = new Dictionary<ThingDef, int>();
        readonly List<object> at = new List<object>();
        BuildableDef hardest;
        int n;
        public readonly Dictionary<string, List<string>> Refused = new Dictionary<string, List<string>>();
        public Placing(Map map, bool preview)
        {
            this.map = map;
            this.preview = preview;
        }

        public int Count => n;

        public void Add(BuildableDef d, ThingDef stuff, IntVec3 c, Rot4 rot, bool free = false)
        {
            n++;
            if (d.GetStatValueAbstract(StatDefOf.WorkToBuild, stuff) > 0f && (hardest == null || d.constructionSkillPrerequisite + d.artisticSkillPrerequisite > hardest.constructionSkillPrerequisite + hardest.artisticSkillPrerequisite))
                hardest = d;
            kinds[d.defName] = kinds.TryGetValue(d.defName, out object k) ? (int)k + 1 : 1;
            if (at.Count < 60)
            {
                CellRect r = GenAdj.OccupiedRect(c, rot, d.Size);
                at.Add(d.defName + " " + Kit.At(c) + (r.Area > 1 ? " covers " + r.minX + "," + r.minZ + " to " + r.maxX + "," + r.maxZ : ""));
            }

            if (!free)
                foreach (ThingDefCountClass q in d.CostListAdjusted(stuff))
                    cost[q.thingDef] = (cost.TryGetValue(q.thingDef, out int v) ? v : 0) + q.count;
        }

        public Row Answer()
        {
            var missing = cost.Where(q => map.resourceCounter.GetCount(q.Key) < q.Value).ToDictionary(q => q.Key.defName, q => (object)("needs " + q.Value + ", stored " + map.resourceCounter.GetCount(q.Key)));
            return new Row
            {
                ["preview"] = preview ? true : (object)null,
                [preview ? "would" : "ordered"] = n,
                ["kinds"] = kinds,
                ["at"] = preview ? at : null,
                ["moreAt"] = preview && n > at.Count ? n - at.Count : (object)null,
                ["cost"] = cost.Count > 0 ? cost.ToDictionary(q => q.Key.defName, q => (object)q.Value) : null,
                ["notEnough"] = missing.Count > 0 ? missing : null,
                ["builders"] = Builders(),
                ["refused"] = Kit.Refusals(Refused)
            };
        }

        // Says so when nobody can build it, instead of leaving a plan that never gets done.
        object Builders()
        {
            if (hardest == null)
                return null;
            int need = hardest.constructionSkillPrerequisite, art = hardest.artisticSkillPrerequisite;
            string what = (hardest.label ?? hardest.defName) + (need > 0 ? " needs construction " + need : "") + (art > 0 ? (need > 0 ? " and" : " needs") + " artistic " + art : "");
            var able = map.mapPawns.FreeColonistsSpawned.Concat(map.mapPawns.SlavesOfColonySpawned).Where(p => p.skills != null && !p.WorkTypeIsDisabled(WorkTypeDefOf.Construction) && p.skills.GetSkill(SkillDefOf.Construction).Level >= need && p.skills.GetSkill(SkillDefOf.Artistic).Level >= art).ToList();
            if (map.mapPawns.SpawnedColonyMechs.Any(p => p.RaceProps.mechEnabledWorkTypes.Contains(WorkTypeDefOf.Construction) && p.RaceProps.mechFixedSkillLevel >= Math.Max(need, art)))
                return null;
            if (able.Count == 0)
                return need > 0 || art > 0 ? what + ", and nobody here has that" : "nobody here can do construction work";
            if (able.Any(p => !p.Downed && !p.InMentalState && p.workSettings != null && p.workSettings.WorkIsActive(WorkTypeDefOf.Construction)))
                return null;
            return (need > 0 || art > 0 ? what + ". " : "") + "Only " + string.Join(", ", able.Select(p => p.LabelShort + (p.Downed ? " (down)" : p.InMentalState ? " (mental break)" : " (construction work is off)"))) + " could build it";
        }
    }
}
