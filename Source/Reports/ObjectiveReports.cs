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

    public static partial class Designs
    {
        // Judge changes the status flags on its parts. Only give it a detached copy;
        // opening the stage would replace the player's drawing and change the UI.
        internal static Row InspectCopy(Draft copy) => Judge(copy);
    }

    public static partial class LocalReports
    {
        static Row Project(Map map, out List<string> priorities)
        {
            var result = Snapshot(map);
            priorities = new List<string>();
            result["priorities"] = priorities;
            return result;
        }

        static Row Only(Row source, params string[] fields) =>
            fields.Where(source.ContainsKey).ToDictionary(k => k, k => source[k]);

        // Extra cost is for unissued parts only. The shared budget already includes
        // outstanding frames and blueprints, including those outside this project.
        static Row Materials(Map map, Dictionary<ThingDef, int> extra, List<string> priorities, IntVec3? near = null)
        {
            var result = new Row();
            var gaps = new Dictionary<string, int>();
            foreach (var (item, count) in extra)
            {
                if (!Kit.Known(item)) continue;
                var budget = ResourcePlan.Read(map, item, count);
                var row = Only(budget, "available", "availableLoose", "remainingBuild", "shortfall", "projectedGap");
                int gap = (int)row["projectedGap"];
                if (near.HasValue && gap > 0)
                    row["sources"] = ResourcePlan.Sources(map, item, near.Value).Take(2).ToList();
                result[item.defName] = row;
                gaps[item.defName] = gap;
            }
            priorities.AddRange(PlannerMath.Gather(gaps).Take(4));
            return result;
        }

        static Pawn Builder(Map map) => map.mapPawns.FreeColonistsSpawned.Where(p =>
            Kit.Mine(p) && p.skills != null && !p.skills.GetSkill(SkillDefOf.Construction).TotallyDisabled)
            .OrderByDescending(p => p.skills.GetSkill(SkillDefOf.Construction).Level)
            .ThenBy(p => p.thingIDNumber).FirstOrDefault();

        static void BuilderInfo(Map map, int goal, Row result, List<string> priorities)
        {
            result["skillNeeded"] = goal;
            Pawn builder = Builder(map);
            if (builder == null) { priorities.Add("find a colonist who can build"); return; }
            var skill = builder.skills.GetSkill(SkillDefOf.Construction);
            result["id"] = builder.ThingID;
            result["person"] = builder.LabelShort;
            result["level"] = skill.Level;
            if (builder.Downed || builder.InMentalState || builder.workSettings?.WorkIsActive(WorkTypeDefOf.Construction) != true)
                priorities.Add("check availability and construction work for " + builder.LabelShort);
            if (skill.Level >= goal) return;
            priorities.Add("train Construction to " + goal + " or find a skilled builder");
            var need = Training.Needed(skill, goal);
            result["xpNeeded"] = Math.Ceiling(need);
            result["workHoursAtCurrentRate"] = PlannerMath.WorkHours(need, 0.25 * GenDate.TicksPerHour * skill.LearnRateFactor());
        }

        [Command("training-plan", "skill gap and learning rate {skill?: default Construction, level?: goal, id?: pawn, material?, by?}. Construction ranks three projects from stock. Other skills need an id if several colonists.", "Read")]
        public static object TrainingPlan(Args a)
        {
            Map map = CurrentMap();
            var r = Project(map, out var priorities);
            var args = new Row(a);
            var def = Kit.Def<SkillDef>(Text(a, "skill") ?? "Construction", "skill");
            if (def == SkillDefOf.Construction && !Has(a, "id"))
                args["id"] = Builder(map)?.ThingID ?? throw new ArgumentException("no builder on this map");
            if (def != SkillDefOf.Construction && (Has(a, "material") || Has(a, "by")))
                throw new ArgumentException("material and by apply to Construction only");
            args["skill"] = def.defName;
            args["progressOnly"] = true;
            var record = (Row)Facts.Skill(args);
            foreach (var kv in record) r[kv.Key] = kv.Value;
            r["id"] = Has(args, "id") ? Kit.Pawn(args).ThingID :
                map.mapPawns.FreeColonistsSpawned.Single(p => Kit.Mine(p) && p.skills != null).ThingID;
            if ((double)record["xpNeeded"] == 0) { priorities.Add("target already met"); return r; }
            if (Bool(a, "progressOnly") == true) return r;
            if (record["saturated"] is true) priorities.Add("learning saturated today; reassess tomorrow");
            if (def != SkillDefOf.Construction) { priorities.Add("choose work using " + def.label); return r; }
            args["limit"] = 3;
            try
            {
                var plan = (Row)Training.Construction(args);
                foreach (var kv in Only(plan, "rankedBy", "materialTarget", "bestFirst", "xpAnHour", "workHours", "success%", "note"))
                    r[kv.Key] = kv.Value;
                var table = (Row)plan["bestFirst"];
                if (((List<object[]>)table["rows"]).Count == 0)
                    priorities.Add("no ranked project in stock; gather materials or use pending work");
                else priorities.Add("use pending construction before new projects; allow for travel and failures");
            }
            catch (ArgumentException e) { priorities.Add(e.Message); }
            return r;
        }

        static int? RoofGaps(Draft draft)
        {
            if (draft.W <= 2 || draft.H <= 2) return null;
            var interior = draft.Rect.ContractedBy(1);
            return interior.Cells.Any(c => !c.InBounds(draft.Map) || c.Fogged(draft.Map)) ? null :
                interior.Cells.Count(c => !c.Roofed(draft.Map));
        }

        [Command("stage-plan", "inspect one saved room without opening it {stage?: number, name?: room}. Includes unmet prerequisites, observed progress, blockers, cost and projected map-wide shortfalls.", "Read")]
        public static object StagePlan(Args a)
        {
            Map map = CurrentMap();
            var r = Project(map, out var priorities);
            var pieces = Stages.OnMap(map);
            string name = Text(a, "name");
            int? stage = Has(a, "stage") ? Int(a, "stage") : null;
            var matches = pieces.Where(p => (stage == null || p.Stage == stage) &&
                (name == null || name.Equals(p.Name, StringComparison.OrdinalIgnoreCase))).ToList();
            if (matches.Count != 1)
            {
                r["candidates"] = (matches.Count == 0 ? pieces : matches).Take(12).Select(p => p.Sign + " " + p.State).ToList();
                priorities.Add(matches.Count == 0 ? "no matching room on this map" : "choose a room by name");
                return r;
            }
            var piece = matches.Single();
            var copy = Stages.Drawing(piece);
            var preview = Designs.InspectCopy(copy);
            foreach (var kv in Only(preview, "name", "corner", "size", "builders", "rockToMine", "refused", "tips", "kinds"))
                r[kv.Key] = kv.Value;
            r["stage"] = piece.Stage;
            r["state"] = piece.State;
            if (piece.State == "planned") priorities.AddRange(Stages.Missing(piece));
            var costs = preview["cost"] as Row ?? new Row();
            r["costs"] = costs;
            var extra = costs.ToDictionary(kv => DefDatabase<ThingDef>.GetNamed(kv.Key), kv => (int)kv.Value);
            int complete = 0, queued = 0;
            foreach (var part in copy.Parts.Where(p => p.There))
            {
                var c = copy.Cell(part);
                if (part.Rock || (part.Def is TerrainDef && map.terrainGrid.TerrainAt(c) == part.Def) ||
                    c.GetThingList(map).Any(t => t is Building && t.def == part.Def && t.Faction == Faction.OfPlayer &&
                        t.Position == c && (part.Def.Size.Area == 1 || t.Rotation == part.Rot)))
                { complete++; continue; }
                queued++;
                foreach (var cost in part.Def.CostListAdjusted(part.Stuff)) extra.TryAdd(cost.thingDef, 0);
            }
            r["total"] = copy.Parts.Count;
            r["complete"] = complete;
            r["queued"] = queued;
            r["unordered"] = PlannerMath.Unordered(copy.Parts.Count, complete, queued);
            r["roofGaps"] = RoofGaps(copy);
            if (preview["refused"] != null) priorities.Add("resolve refused placements before building");
            if (preview["rockToMine"] != null) priorities.Add("mine blocking rock first");
            r["resources"] = Materials(map, extra, priorities);
            if (queued > 0) priorities.Add("check unfinished blueprints and frames");
            if (Coop.On) priorities.Add("design-build unavailable in multiplayer");
            r["basis"] = "costs cover new parts only. Resources include all pending map builds; projectedGap credits loose stock and estimated yields. Roof gaps use inner rectangle.";
            return r;
        }
    }
}
