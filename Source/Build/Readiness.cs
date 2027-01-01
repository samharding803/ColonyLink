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

    // Can this be built now: research, skill, material and power, all in one answer.
    public static class Readiness
    {
        [Command("ready", "can it be built now {x?, z?: planned connection for the whole request, what: building or floor, or list: [{what, count?, stuff?}] for a whole room such as walls, door and cooler}: research, construction skill and who has it, material against stock, power against what is spare", "Read")]
        public static object Ready(Args a)
        {
            Map m = CurrentMap();
            var parts = Has(a, "list") ? Items(a["list"]).Select(x => x as Args ?? new Row { ["what"] = x }).ToList() : new List<Args> { a };
            var missing = new List<object>();
            var need = new Dictionary<ThingDef, int>();
            var rows = new List<object>();
            float watts = 0f;
            if (Has(a, "x") != Has(a, "z"))
                throw new ArgumentException("supply both x and z for the planned connection");
            int skill = 0;
            var research = new HashSet<ResearchProjectDef>();
            foreach (Args part in parts)
            {
                string name = Text(part, "what") ?? throw new ArgumentException("missing what");
                BuildableDef d = Find(name);
                int count = Mathf.Clamp(Int(part, "count", 1), 1, 10000);
                ThingDef stuff = null;
                if (d.MadeFromStuff)
                {
                    var allowed = GenStuff.AllowedStuffsFor(d).ToList();
                    string asked = Text(part, "stuff");
                    // Without a choice, the material there is most of.
                    stuff = asked == null ? allowed.OrderByDescending(x => Kit.Stock(x, m)).FirstOrDefault() : allowed.FirstOrDefault(x => x.defName.Equals(asked, StringComparison.OrdinalIgnoreCase) || x.label.Equals(asked, StringComparison.OrdinalIgnoreCase)) ?? allowed.FirstOrDefault(x => Kit.Match(asked, x.defName, x.label)) ?? throw new ArgumentException(d.label + " cannot be made of " + asked + "; it can be " + string.Join(", ", allowed.Take(20).Select(x => x.defName)));
                }

                foreach (var c in d.CostListAdjusted(stuff))
                    need[c.thingDef] = (need.TryGetValue(c.thingDef, out int had) ? had : 0) + c.count * count;
                if (d.researchPrerequisites != null)
                    research.UnionWith(d.researchPrerequisites.Where(r => !r.IsFinished));
                skill = Mathf.Max(skill, d.constructionSkillPrerequisite);
                float w = (d as ThingDef)?.GetCompProperties<CompProperties_Power>()?.PowerConsumption ?? 0f;
                watts += Mathf.Max(0f, w) * count; // A planned generator is not generating yet.
                rows.Add(d.defName + (stuff == null ? "" : " of " + stuff.defName) + " x" + count + (w == 0f ? "" : ", " + (w > 0f ? "uses " + w : "makes up to " + -w) + "W each"));
            }

            foreach (ResearchProjectDef r in research)
                missing.Add("research " + r.label + " (" + Mathf.RoundToInt(r.CostApparent - r.ProgressApparent) + " points left" + (r.PrerequisitesCompleted ? "" : ", other research first") + ")");
            var builders = m.mapPawns.FreeColonistsSpawned.Where(p => !p.Downed && !p.WorkTypeIsDisabled(WorkTypeDefOf.Construction)).OrderByDescending(p => p.skills.GetSkill(SkillDefOf.Construction).Level).ToList();
            var able = builders.Where(p => p.skills.GetSkill(SkillDefOf.Construction).Level >= skill).ToList();
            if (able.Count == 0)
                missing.Add("a builder with construction " + skill + (builders.Count == 0 ? "" : "; the best is " + builders[0].LabelShort + " with " + builders[0].skills.GetSkill(SkillDefOf.Construction).Level));
            else if (!able.Any(p => p.workSettings?.WorkIsActive(WorkTypeDefOf.Construction) == true))
                missing.Add("construction switched on for " + able[0].LabelShort);
            foreach (var c in need.Where(c => Kit.Stock(c.Key, m) < c.Value))
                missing.Add(c.Value - Kit.Stock(c.Key, m) + " more " + c.Key.label);
            string power = null;
            if (watts > 0f)
            {
                bool site = Has(a, "x");
                var nets = m.powerNetManager.AllNetsListForReading
                    .Where(n => n.powerComps.Count > 0 || n.batteryComps.Count > 0).ToList();
                PowerNet net = site
                    ? PowerConnectionMaker.BestTransmitterForConnector(Kit.Cell(a, m), m, new List<PowerNet>())?.PowerNet
                    : nets.Count == 1 ? nets[0] : null;
                power = Mathf.CeilToInt(watts) + "W required";
                if (net == null)
                {
                    missing.Add(site ? "no connection at the planned cell" : nets.Count == 0
                        ? "a powered grid" : "multiple grids; supply x,z to check the intended connection");
                    power += "; supply unverified";
                }
                else
                {
                    var on = net.powerComps.Where(c => c.PowerOn).ToList();
                    float made = on.Sum(c => Mathf.Max(0f, c.PowerOutput));
                    float used = on.Sum(c => Mathf.Max(0f, -c.PowerOutput));
                    float variable = on.Where(c => c is CompPowerPlantWind || c is CompPowerPlantSolar)
                        .Sum(c => Mathf.Max(0f, c.PowerOutput));
                    float deficit = Planning.Shortfall(watts, made, used);
                    if (deficit > 0f)
                        missing.Add(Mathf.CeilToInt(deficit) + "W more generation on this grid now");
                    power += (site ? "; target grid" : "; only grid, placement unverified")
                        + ": " + Mathf.RoundToInt(made - used) + "W spare now, "
                        + Mathf.RoundToInt(net.CurrentStoredEnergy()) + "Wd stored; "
                        + Mathf.RoundToInt(made - variable - used - watts)
                        + "W margin after build without current wind/solar. Snapshot, not guaranteed.";
                }
            }
            return new Row
            {
                ["ready"] = missing.Count == 0,
                ["missing"] = missing.Count == 0 ? null : missing,
                ["parts"] = rows,
                ["material"] = need.ToDictionary(c => c.Key.defName, c => (object)(c.Value + " (have " + Kit.Stock(c.Key, m) + ")")),
                ["skillNeeded"] = skill,
                ["builders"] = able.Take(4).Select(p => (object)(p.LabelShort + " " + p.skills.GetSkill(SkillDefOf.Construction).Level)).ToList(),
                ["power"] = power,
                ["note"] = "the place itself is not checked; build with preview:true does that"
            };
        }

        static BuildableDef Find(string name)
        {
            var all = DefDatabase<ThingDef>.AllDefsListForReading.Cast<BuildableDef>().Concat(DefDatabase<TerrainDef>.AllDefsListForReading).Where(d => d.BuildableByPlayer).ToList();
            return all.FirstOrDefault(d => d.defName.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? all.FirstOrDefault(d => name.Equals(d.label, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException("nothing to build is called " + name + "; close: " + string.Join(", ", all.Where(d => Kit.Match(name, d.defName, d.label)).Take(12).Select(d => d.defName)));
        }
    }
}
