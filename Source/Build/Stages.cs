using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // The plan of a whole base that grows: designs for now and for later, each with a stage and with what it waits for.
    // Room for later parts is marked with the game's own map plans, and furniture can move from an old room into its bigger one.
    public static class Stages
    {
        public sealed class Piece
        {
            public Draft Draft;
            public int Stage, People;
            public string Research, Note;
            public List<string> Takes = new List<string>(); // rooms whose furniture moves here
            public string State = "planned"; // planned, ordered, built
            public bool Told;
            public string Name => Draft.Name;
            public string Sign => "Stage " + Stage + ": " + Name;
        }

        static readonly List<Piece> list = new List<Piece>();
        static readonly Store store = new Store(".base.json", () => list.Clear(), d =>
        {
            foreach (var r in Store.List(d, "pieces").Cast<Dictionary<string, object>>())
            {
                Draft draft = Designs.Unpack((Dictionary<string, object>)r["design"], new List<string>());
                if (draft.Map == null || draft.Parts.Count == 0)
                    continue;
                draft.Fit();
                list.Add(new Piece { Draft = draft, Stage = Store.Int(r, "stage", 1), People = Store.Int(r, "people"), Research = Store.Str(r, "research"), Note = Store.Str(r, "note"), Takes = Store.List(r, "takes").Cast<string>().ToList(), State = Store.Str(r, "state") ?? "planned", Told = Store.Bool(r, "told") });
            }
        }, () => new Row { ["pieces"] = list.Select(p => (object)new Row { ["design"] = Designs.Pack(p.Draft), ["stage"] = p.Stage, ["people"] = p.People, ["research"] = p.Research, ["note"] = p.Note, ["takes"] = p.Takes.Cast<object>().ToList(), ["state"] = p.State, ["told"] = p.Told }).ToList() });

        // Only free tiles are marked, so plans the player drew stay as they are.
        static void Mark(Piece p)
        {
            Map m = p.Draft.Map;
            var cells = p.Draft.Rect.Cells.Where(c => c.InBounds(m) && m.planManager.PlanAt(c) == null).ToList();
            if (cells.Count == 0)
                return;
            string[] colors = { "Green", "Yellow", "Orange", "Blue", "Purple" };
            var plan = new Plan(PlanCommands.FindColor(colors[Mathf.Clamp(p.Stage - 1, 0, colors.Length - 1)]), m.planManager);
            foreach (IntVec3 c in cells)
                plan.AddCell(c);
            plan.RenamableLabel = p.Sign;
            plan.CheckContiguous();
            Labels.Forget();
        }

        static void Unmark(Piece p)
        {
            foreach (Plan q in p.Draft.Map.planManager.AllPlans.Where(q => q.RenamableLabel != null && q.RenamableLabel.StartsWith(p.Sign) && q.Cells.All(p.Draft.Rect.Contains)).ToList())
                q.Delete(false);
            Labels.Forget();
        }

        static Piece Named(string name) => list.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException("no " + name + " in the base plan; see stages");

        internal static List<Piece> OnMap(Map map)
        {
            store.Need();
            return list.Where(p => p.Draft.Map == map).OrderBy(p => p.Stage).ToList();
        }

        internal static List<string> Missing(Piece p)
        {
            var l = new List<string>();
            int people = p.Draft.Map.mapPawns.FreeColonistsSpawnedCount;
            if (people < p.People)
                l.Add(p.People + " people (now " + people + ")");
            if (p.Research != null && DefDatabase<ResearchProjectDef>.GetNamedSilentFail(p.Research) is ResearchProjectDef r && !r.IsFinished)
                l.Add("research " + r.label);
            foreach (Draft.Part x in p.Draft.Parts.GroupBy(x => x.Def).Select(g => g.First()))
                if (!x.Def.IsResearchFinished && !l.Any(s => s.StartsWith("research")))
                    l.Add("research for " + x.Def.label);
            var before = list.Where(q => q.Stage < p.Stage && q.State != "built").Select(q => q.Name).ToList();
            if (before.Count > 0)
                l.Add("first: " + string.Join(", ", before));
            return l;
        }

        public static void Check()
        {
            if (!store.Ready())
                return;
            bool changed = false;
            foreach (Piece p in list.Where(p => Find.Maps.Contains(p.Draft.Map)))
            {
                if (p.State == "ordered" && Designs.Stands(p.Draft))
                {
                    p.State = "built";
                    changed = true;
                }

                if (p.State != "planned" || p.Told || Missing(p).Count > 0)
                    continue;
                p.Told = changed = true;
                Lookout.Happened("base " + p.Name, 11, false, "The base plan can grow: \"" + p.Name + "\" (stage " + p.Stage + ") has all it was waiting for" + (p.Takes.Count > 0 ? ", and takes over the furniture of " + string.Join(", ", p.Takes) : "") + ".");
            }

            if (changed)
                store.Save();
        }

        // Room kept for later, so nothing else is put there.
        public static bool Kept(IntVec3 c, Map m) => store.Ready() && list.Any(p => p.State == "planned" && p.Draft.Map == m && p.Draft.Rect.Contains(c));

        public static void Ordered(Draft d)
        {
            store.Need();
            Piece p = list.FirstOrDefault(x => x.Name == d.Stage);
            if (p == null)
                return;
            Unmark(p);
            string name = p.Name;
            p.Draft = d;
            d.Name = name;
            p.State = "ordered";
            store.Save();
        }

        [Command("stages", "the growing base plan: every room for now and for later, by stage, with what each one still waits for", "Read")]
        public static object List(Args a)
        {
            store.Need();
            return list.OrderBy(p => p.Stage).Select(p => (object)new Row { ["name"] = p.Name, ["stage"] = p.Stage, ["state"] = p.State, ["corner"] = Kit.At(p.Draft.Origin), ["size"] = p.Draft.W + "x" + p.Draft.H, ["waitsFor"] = p.State == "planned" && Missing(p) is List<string> l && l.Count > 0 ? l : null, ["furnitureFrom"] = p.Takes.Count > 0 ? p.Takes : null, ["note"] = p.Note }).ToList();
        }

        [Command("stage-add", "put the open design into the growing base plan and keep its place free with a map plan {stage: 1 is now, 2 and up later, name?, people?: wait for this many colonists, research?: wait for this project, furnitureFrom?: [names in the base plan whose furniture moves here when this is built], note?}; the same name takes the place of the old one. The player is told when a stage can start", "Act")]
        public static object Add(Args a)
        {
            store.Need();
            Draft d = Designs.Drawn;
            string name = Text(a, "name") ?? d.Name;
            int stage = Int(a, "stage"), people = Int(a, "people", 0);
            if (name == "Design" || name.Length > 40)
                throw new ArgumentException("give it a name of at most 40 letters");
            if (stage < 1 || stage > 9 || people < 0 || people > 200)
                throw new ArgumentException("stage is 1 to 9 and people 0 to 200");
            Piece old = list.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (old != null && old.State != "planned")
                throw new InvalidOperationException(name + " is " + old.State + " already; use another name");
            if (old == null && list.Count >= 60)
                throw new InvalidOperationException("the base plan is full");
            string research = Has(a, "research") ? Kit.Def<ResearchProjectDef>(Text(a, "research"), "research").defName : null;
            var takes = Has(a, "furnitureFrom") ? Items(a["furnitureFrom"]).Select(x => Named(x.ToString()).Name).ToList() : new List<string>();
            // Rooms may share a wall, but not more.
            var over = list.Where(p => p != old && p.Draft.Map == d.Map && !takes.Contains(p.Name) && p.Draft.Rect.ContractedBy(1).Overlaps(d.Rect.ContractedBy(1))).Select(p => p.Name).ToList();
            if (old != null)
            {
                Unmark(old);
                list.Remove(old);
            }

            d.Name = name;
            var n = new Piece { Draft = d, Stage = stage, People = people, Research = research, Note = Text(a, "note"), Takes = takes };
            list.Add(n);
            Mark(n);
            store.Save();
            Designs.Now = null;
            return new Row { ["added"] = n.Sign, ["overlaps"] = over.Count > 0 ? over : null, ["waitsFor"] = Missing(n), ["note"] = "stage-open shows it again, to change it or to build it with design-build" };
        }

        [Command("stage-open", "open a room of the base plan as the design on the map, to look at, change (then stage-add again) or build with design-build; furniture of the rooms it replaces is then moved instead of made new {name}", "Act")]
        public static object Show(Args a)
        {
            store.Need();
            Piece p = Named(Text(a, "name") ?? throw new ArgumentException("missing name"));
            if (p.State == "built")
                throw new InvalidOperationException(p.Name + " is built already");
            return Designs.OpenNow(Drawing(p));
        }

        internal static Draft Drawing(Piece p)
        {
            Draft d = Designs.Copy(p.Draft);
            d.Stage = p.Name;
            d.From = p.Takes.Select(t => list.FirstOrDefault(q => q.Name == t)).Where(q => q != null && q.Draft.Map == d.Map).Select(q => q.Draft.Rect).ToList();
            return d;
        }

        [Command("stage-remove", "take a room out of the base plan {name}; what is built stays", "Act")]
        public static object Remove(Args a)
        {
            store.Need();
            Piece p = Named(Text(a, "name") ?? throw new ArgumentException("missing name"));
            Unmark(p);
            list.Remove(p);
            store.Save();
            return new Row { ["left"] = list.Count };
        }
    }
}
