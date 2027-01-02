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
        internal static Row InspectForApproval(Map map)
        {
            var draft = Open;
            if (draft.Map != map || draft.From.Count != 0 || draft.Parts.Count > 300)
                throw new ArgumentException("open a local drawing without furniture transfers (max 300 parts)");
            Row report = Judge(draft);
            if (draft.Parts.Any(p => p.Bad != null || p.Rock) || Int(report, "would") == 0)
                throw new ArgumentException("open design blocked, already placed or requires mining");
            return report;
        }
    }

    // Offers only retain command data and fingerprints, never game objects across saves.
    internal static class ApprovedPlans
    {
        sealed class Step
        {
            public string Cmd, Summary, Fingerprint;
            public Row Args;
            public int Count;
            public readonly HashSet<string> Materials = new();
            public readonly HashSet<IntVec3> Cells = new();
            public readonly List<string> Ids = new();
            public readonly List<WindSpacing.Site> Turbines = new();
        }

        static PlanGate.Offer<List<Step>> current;

        static Map Check()
        {
            Map map = CurrentMap();
            if (Coop.On || Coop.Foreign(map) || LinkMod.Settings.readOnly || DebugSettings.godMode)
                throw new InvalidOperationException("plans need your own single-player map, orders enabled and god mode off");
            return map;
        }

        static string Counts(Row r) => string.Join(", ", r.Select(x => x.Value + " " + x.Key));

        static Step Preview(Map m, string cmd, Args supplied)
        {
            var step = new Step { Cmd = cmd, Args = new Row(supplied) };
            var a = step.Args;
            if (cmd == "harvest-nearest")
            {
                if (a.Remove("forBuild"))
                {
                    int need = Int(ResourcePlan.Read(m, ThingDefOf.WoodLog), "projectedGap");
                    if (need <= 0) throw new InvalidOperationException("no projected wood gap for pending buildings");
                    a["find"] = ThingDefOf.WoodLog.defName;
                    a["want"] = need;
                }
                var plants = new List<Plant>();
                var r = Harvest.SelectPlants(new Row(a) { ["preview"] = true }, plants, out var near);
                // A pawn chooses the initial center only. Freeze the displayed location.
                a.Remove("id");
                a["x"] = near.x;
                a["z"] = near.z;
                if (plants.Count > 80) throw new ArgumentException("plan at most 80 plants per approval");
                step.Count = plants.Count;
                foreach (Plant p in plants)
                {
                    step.Materials.Add(p.def.plant.harvestedThingDef.defName);
                    step.Ids.Add(p.ThingID);
                    step.Cells.Add(p.Position);
                }
                step.Summary = "Harvest " + Counts((Row)r["plants"]) + " near " + r["near"] + " (up to " +
                    r["farthest"] + " cells), estimated " + Counts((Row)r["expect"]) + ".";
                if (supplied.ContainsKey("forBuild"))
                {
                    if (step.Materials.Count != 1 || !step.Materials.Contains(ThingDefOf.WoodLog.defName))
                        throw new ArgumentException("only wood logs can fill a wood gap");
                    step.Summary += " Projected wood gap " + a["want"] + ".";
                }
                step.Fingerprint = Json.Write(step.Ids);
            }
            else if (cmd == "designate")
            {
                var ids = Kit.Names(a);
                var things = Kit.GetMany(ids);
                if (things.Any(t => t.Map != m || !t.def.mineable || !Kit.Seen(t)) ||
                    !things.Select(t => t.ThingID).SequenceEqual(ids))
                    throw new ArgumentException("specify exact visible mineable IDs on the current map");
                var r = (Row)DesignateCommands.Designate(new Row(a) { ["preview"] = true });
                if (Int(r, "would") != things.Count) throw new ArgumentException("some mining targets are blocked or ordered");
                step.Count = things.Count;
                foreach (var thing in things)
                {
                    step.Cells.Add(thing.Position);
                    var d = thing.def.building?.mineableThing;
                    if (d != null && Kit.Known(d)) step.Materials.Add(d.defName);
                }
                step.Summary = "Mine " + string.Join(", ", things.GroupBy(t => t.def.defName)
                    .Select(g => g.Count() + " " + g.Key + " at " + string.Join(" / ", g.Select(Kit.At)))) + ".";
                step.Fingerprint = Json.Write(ids);
            }
            else if (cmd == "area-edit")
            {
                var rect = (Args)a["add"];
                var tool = new Designator_AreaBuildRoof();
                foreach (IntVec3 c in Kit.Cells(rect, m, 400))
                {
                    if (c.Fogged(m) || m.areaManager.NoRoof[c])
                        throw new ArgumentException("unseen cells or a no-roof area overlap this roof");
                    if (m.areaManager.BuildRoof[c]) continue;
                    if (!tool.CanDesignateCell(c).Accepted) throw new ArgumentException("roof blocked at " + Kit.At(c));
                    step.Cells.Add(c);
                }
                step.Count = step.Cells.Count;
                if (step.Count == 0) throw new ArgumentException("roof area already marked");
                step.Summary = "Add " + step.Count + " roof cells from " + Kit.At(Kit.Cell(rect, m)) + " to " +
                    Kit.At(Kit.Cell(rect, m, "x2", "z2")) + ".";
                step.Fingerprint = Json.Write(step.Cells.Select(Kit.At).ToList());
            }
            else
            {
                Row r;
                if (cmd == "build")
                {
                    r = (Row)DesignateCommands.Build(new Row(a) { ["preview"] = true });
                    var d = DesignateCommands.Button(Text(a, "def")).PlacingDef;
                    var c = Kit.Cell(a, m);
                    var rot = new Rot4(Int(a, "rot", 0));
                    foreach (var cell in Draft.Covers(d, c, rot).Cells) step.Cells.Add(cell);
                    if (d.defName == "WindTurbine") step.Turbines.Add(new WindSpacing.Site(c,rot,d.Size));
                    step.Summary = "Build " + d.defName + " at " + Kit.At(c) + ", rotation " + rot.AsInt;
                    step.Fingerprint = Json.Write(r["at"]);
                }
                else if (cmd == "design-build")
                {
                    r = Designs.InspectForApproval(m);
                    var draft = Designs.Now;
                    step.Turbines.AddRange(draft.Parts.Where(p => !p.There && p.Def.defName=="WindTurbine")
                        .Select(p => new WindSpacing.Site(draft.Cell(p),p.Rot,p.Def.Size)));
                    WindSpacing.Check(m,draft.Parts.Where(p=>!p.There).Select(p=>(p.Def,draft.Cell(p),p.Rot)));
                    foreach (var p in draft.Parts)
                        foreach (var c in Draft.Covers(p.Def, draft.Cell(p), p.Rot).Cells) step.Cells.Add(c);
                    step.Summary = "Order open design " + r["size"] + " at " + r["corner"] + " (" + Counts((Row)r["kinds"]) + ")";
                    if (draft.Stage != null) step.Summary += ", stage " + draft.Stage;
                    step.Fingerprint = Json.Write(new object[] { draft.Name, draft.Stage, draft.Parts.Select(p => new object[] {
                        p.Def.defName, p.Stuff?.defName, Kit.At(draft.Cell(p)), p.Rot.AsInt, p.There }).ToList() });
                }
                else throw new ArgumentException("unsupported command");
                step.Count = Int(r, "would");
                if (step.Count <= 0 || (cmd == "build" && step.Count != 1))
                    throw new ArgumentException("no single clear placement, check the build preview");
                if (r["cost"] is Row cost)
                {
                    step.Materials.UnionWith(cost.Keys);
                    step.Summary += ", cost " + Counts(cost);
                }
                step.Summary += ".";
                if (r["builders"] is string why) step.Summary += " " + why;
                if (r["notEnough"] != null) step.Summary += " Insufficient materials in storage.";
                if (r.TryGetValue("tips", out var tips) && tips is List<object> alerts)
                    step.Summary += " " + string.Join(" ", alerts);
            }
            step.Summary = Json.Plain(step.Summary).Replace('\r', ' ').Replace('\n', ' ');
            return step;
        }

        static List<object> Targets(IEnumerable<Step> steps) => steps.SelectMany(s => s.Materials)
            .Distinct().Select(d => (object)new Row { ["what"] = d, ["need"] = 0 }).ToList();

        [Command("propose-plan", "preview only {steps:[{cmd,args}]} 1-6 steps. harvest-nearest {find, want?, count?, id? or x,z?, forBuild?:true computes wood gap}, designate {order:mine,ids}, area-edit {area:Roof,add:{x,z,x2,z2}}, build {def,x,z,rot?,stuff?}, design-build {}. One each except build. Single player. Wait for player approval in chat.", "Read")]
        static object Propose(Args a)
        {
            Map m = Check();
            var steps = new List<Step>();
            var used = new HashSet<IntVec3>();
            foreach (var (cmd, args) in PlanGate.Parse(a))
            {
                Step step = Preview(m, cmd, args);
                foreach (var turbine in step.Turbines)
                    foreach (var prior in steps.SelectMany(s=>s.Turbines))
                        WindSpacing.CheckPair(prior,turbine);
                // A roofing area may cover building sites, but never allow two conflicting work orders.
                if (cmd != "area-edit" && step.Cells.Any(c => !used.Add(c)))
                    throw new ArgumentException("overlapping targets, split the plan");
                if (args.ContainsKey("forBuild")) step.Args["forBuild"] = true;
                steps.Add(step);
            }
            string summary = string.Join("\n", steps.Select((s, i) => (i + 1) + ". " + s.Summary));
            if (summary.Length > 1600) throw new ArgumentException("preview too long, split the plan");
            current = new PlanGate.Offer<List<Step>>(steps, Snapshot.Scope, Find.TickManager.TicksGame);
            return new Row { ["plan"] = current.Id, ["expiresTick"] = current.Tick + PlanGate.Lifetime,
                ["summary"] = summary, ["targets"] = Targets(steps),
                ["steps"] = steps.Select(s => (object)new Row { ["cmd"] = s.Cmd, ["summary"] = s.Summary }).ToList() };
        }

        static void Recheck(Map map, Step s)
        {
            var after = Preview(map, s.Cmd, s.Args);
            if (after.Summary != s.Summary || after.Fingerprint != s.Fingerprint || !after.Cells.SetEquals(s.Cells) ||
                after.Count != s.Count || s.Args.ContainsKey("forBuild") && Int(after.Args, "want") != Int(s.Args, "want"))
                throw new InvalidOperationException(s.Cmd + " targets, cost or demand changed, ask for a new preview");
        }

        [Command("execute-plan", "game chat helper only. Requires explicit approval of an exact single-use plan on the same loaded map.", "Act")]
        static object Execute(Args a)
        {
            var map = Check();
            var steps = current?.Take(a, Snapshot.Scope, Find.TickManager.TicksGame)
                ?? throw new InvalidOperationException("no plan available, ask for a new preview");
            current = null;
            // Validate every step before the first order, then again if an earlier step changed the map.
            foreach (var s in steps) Recheck(map, s);
            var details = new List<object>();
            string state = "accepted", reason = null;
            foreach (Step s in steps)
            {
                try
                {
                    if (Check() != map) throw new InvalidOperationException("map changed");
                    if (details.Count != 0) Recheck(map, s);
                    var args = new Row(s.Args);
                    args.Remove("forBuild");
                    var result = s.Cmd == "harvest-nearest" ? Harvest.SelectPlants(args, null, out _, s.Ids)
                        : (Row)Link.Run(s.Cmd, args, false);
                    if (Int(result, s.Cmd == "area-edit" ? "changed" : "ordered", -1) != s.Count)
                        throw new InvalidOperationException("number of orders changed");
                    if (s.Cmd == "designate" && s.Cells.Any(c => map.designationManager.DesignationAt(c, DesignationDefOf.Mine) == null))
                        throw new InvalidOperationException("mining marks could not be verified");
                    if (s.Cmd == "area-edit" && s.Cells.Any(c => !map.areaManager.BuildRoof[c]))
                        throw new InvalidOperationException("roof area could not be verified");
                    if ((s.Cmd == "build" || s.Cmd == "design-build") &&
                        (!result.TryGetValue("placed", out var placed) || !(placed is List<object> plans)
                         || plans.Count + Int(result, "morePlaced", 0) != s.Count))
                        throw new InvalidOperationException("new blueprints could not be verified");
                    details.Add(new Row { ["cmd"] = s.Cmd, ["state"] = "accepted", ["summary"] = s.Summary });
                }
                catch (Exception e)
                {
                    state = "partial";
                    reason = " Stopped at " + s.Cmd + " (" + Link.Explain(e, s.Cmd) + "). Check for partial effects before retrying.";
                    details.Add(new Row { ["cmd"] = s.Cmd, ["state"] = "unverified", ["summary"] = reason });
                    break;
                }
            }
            int accepted = state == "accepted" ? details.Count : details.Count - 1;
            return new Row { ["plan"] = a["plan"], ["state"] = state, ["targets"] = Targets(steps.Take(accepted)),
                ["summary"] = accepted + "/" + steps.Count + " orders accepted. Work completion unverified." + reason,
                ["steps"] = details };
        }
    }
}
