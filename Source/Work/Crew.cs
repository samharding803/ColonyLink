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

    // Spreads the work: a main person and a backup for each job, nobody with too much, and more hands where they are needed now.
    public static class Crew
    {
        /// <summary>How many people a job wants, and how much it matters when hands are short.</summary>
        sealed class Need
        {
            public WorkTypeDef Work;
            public int Main;
            public bool Backup;
        }

        static bool auto;
        static readonly HashSet<string> locked = new HashSet<string>(); // "pawn" or "pawn/work"
        static readonly Dictionary<string, int> wanted = new Dictionary<string, int>(); // set by the player or the assistant
        static readonly HashSet<string> told = new HashSet<string>();
        static int last = -1;
        static readonly Store store = new Store(".crew.json", () =>
        {
            auto = false;
            locked.Clear();
            wanted.Clear();
            told.Clear();
            last = -1;
        }, d =>
        {
            auto = Store.Bool(d, "auto");
            foreach (string s in Store.List(d, "locked").Cast<string>())
                locked.Add(s);
            if (d.TryGetValue("wanted", out object w) && w is Dictionary<string, object> n)
                foreach (var x in n)
                    wanted[x.Key] = (int)Kit.Num(x.Value);
        }, () => new Row { ["auto"] = auto, ["locked"] = locked.Cast<object>().ToList(), ["wanted"] = wanted.ToDictionary(x => x.Key, x => (object)x.Value) });

        public static bool Auto => store.Ready() && auto;
        public static void SetAuto(bool on)
        {
            store.Need();
            auto = on;
            last = -1;
            store.Save();
        }

        // Jobs from the most to the least important; the ones not named here come after.
        static readonly string[] Order = { "Doctor", "Cooking", "Growing", "Warden", "Construction", "Childcare", "Handling", "Hunting", "Fishing", "Mining", "PlantCutting", "Smithing", "Tailoring", "Crafting", "Research", "DarkStudy", "Art" };
        static readonly string[] Always = { "Firefighter", "Patient", "PatientBedRest" };
        static readonly string[] Simple = { "BasicWorker", "Hauling", "Cleaning" };
        const float LoadCost = 4f, BackupLoad = 0.4f;

        static List<Pawn> Workers(Map m) => m.mapPawns.FreeColonistsSpawned.Concat(m.mapPawns.SlavesOfColonySpawned).Distinct().Where(p => p.workSettings != null && p.workSettings.EverWork && !p.DevelopmentalStage.Baby()).ToList();
        static bool Able(Pawn p) => !p.Downed && !p.InMentalState && !p.Deathresting && !(p.InBed() && HealthAIUtility.ShouldSeekMedicalRest(p));
        static bool Locked(Pawn p, WorkTypeDef w) => locked.Contains(p.ThingID) || locked.Contains(p.ThingID + "/" + w.defName);

        static float Skill(Pawn p, WorkTypeDef w) => p.skills == null || w.relevantSkills.Count == 0 ? 5f : p.skills.AverageOfRelevantSkillsFor(w);
        static float Score(Pawn p, WorkTypeDef w) => Skill(p, w) + (p.skills == null ? 0f : p.skills.MaxPassionOfRelevantSkillsFor(w) == Passion.Major ? 5f : p.skills.MaxPassionOfRelevantSkillsFor(w) == Passion.Minor ? 2.5f : 0f);

        static int Main(string work, int n, Map m)
        {
            float food = Lookout.FoodDays(m) ?? 99f;
            bool hungry = food < 5f;
            switch (work)
            {
                case "Doctor":
                    int hurt = m.mapPawns.FreeColonistsAndPrisonersSpawned.Count(p => p.health.HasHediffsNeedingTend());
                    return 1 + (n >= 12 ? 1 : 0) + (hurt >= 3 && n >= 4 ? 1 : 0);
                case "Cooking":
                    return 1 + n / 9 + (hungry && n >= 6 ? 1 : 0);
                case "Growing":
                    return m.zoneManager.AllZones.Any(z => z is Zone_Growing) ? 1 + n / 5 + (hungry ? 1 : 0) : 0;
                case "Construction":
                    return 1 + n / 6;
                case "Mining":
                    return 1 + n / 9;
                case "Warden":
                    return m.mapPawns.PrisonersOfColonySpawnedCount > 0 ? 1 : 0;
                case "Handling":
                    return m.mapPawns.SpawnedColonyAnimals.Count > 0 ? 1 : 0;
                case "Research":
                    return Find.ResearchManager.GetProject() != null ? 1 + n / 8 : 0;
                case "Hunting":
                    return n >= 3 || hungry ? 1 : 0;
                case "Childcare":
                    return m.mapPawns.FreeColonistsSpawned.Any(p => p.DevelopmentalStage.Juvenile()) ? 1 : 0;
                case "Smithing":
                case "Tailoring":
                case "Crafting":
                case "Art":
                    return n >= 4 && m.listerBuildings.allBuildingsColonist.Any(b => b is IBillGiver g && g.BillStack != null && g.BillStack.Bills.Any(x => (x.recipe.requiredGiverWorkType ?? Giver(b))?.defName == work)) ? 1 : 0;
                default:
                    return 0;
            }
        }

        static WorkTypeDef Giver(Building b) => DefDatabase<WorkGiverDef>.AllDefsListForReading.FirstOrDefault(g => g.fixedBillGiverDefs != null && g.fixedBillGiverDefs.Contains(b.def))?.workType;

        static List<Need> Needs(Map m, int people) => WorkTypeDefsUtility.WorkTypeDefsInPriorityOrder.Where(w => w.visible && !Always.Contains(w.defName) && !Simple.Contains(w.defName)).Select(w =>
        {
            int main = wanted.TryGetValue(w.defName, out int n) ? n : Main(w.defName, people, m);
            return new Need { Work = w, Main = Mathf.Min(main, people), Backup = main > 0 && w.defName != "Art" && w.defName != "Research" };
        }).OrderBy(x => Array.IndexOf(Order, x.Work.defName) is int i && i >= 0 ? i : 99).ToList();

        /// <summary>The priorities everyone should have, and the jobs that rest on nobody or on one person.</summary>
        static Dictionary<Pawn, Dictionary<WorkTypeDef, int>> Spread(Map m, List<Pawn> all, List<string> gaps)
        {
            var plan = all.ToDictionary(p => p, p => new Dictionary<WorkTypeDef, int>());
            var load = all.ToDictionary(p => p, p => 0f);
            var able = all.Where(Able).ToList();
            var doctors = new HashSet<Pawn>();
            foreach (Need need in Needs(m, able.Count))
            {
                WorkTypeDef w = need.Work;
                string name = w.defName;
                bool Can(Pawn p) => !p.WorkTypeIsDisabled(w) && !Locked(p, w) && !(name == "Hunting" && (doctors.Contains(p) || !WorkGiver_HunterHunt.HasHuntingWeapon(p)));
                var best = able.Where(Can).ToList();
                // Someone locked into this job already counts.
                int main = need.Main - able.Count(p => Locked(p, w) && !p.WorkTypeIsDisabled(w) && p.workSettings.GetPriority(w) is int q && q > 0 && q <= 2);
                var picked = new List<Pawn>();
                for (int i = 0; i < main && best.Count > 0; i++)
                {
                    Pawn p = best.OrderByDescending(x => Score(x, w) - LoadCost * load[x]).First();
                    best.Remove(p);
                    picked.Add(p);
                    load[p] += 1f;
                    plan[p][w] = name == "Doctor" ? 1 : 2;
                    if (name == "Doctor" && i == 0)
                        doctors.Add(p);
                }

                Pawn second = need.Backup && best.Count > 0 ? best.OrderByDescending(x => Score(x, w) - LoadCost * BackupLoad * load[x]).First() : null;
                if (second != null)
                {
                    best.Remove(second);
                    load[second] += BackupLoad;
                    plan[second][w] = name == "Doctor" ? 2 : 3;
                }

                // Others help out only where they are good at it or like it.
                foreach (Pawn p in best)
                    plan[p][w] = need.Main > 0 && Score(p, w) >= 6f ? 4 : 0;
                if (need.Main > 0 && w.relevantSkills.Count > 0)
                    if (picked.Count == 0 && main > 0)
                        gaps.Add(w.labelShort.CapitalizeFirst() + ": nobody can do it");
                    else if (picked.Count > 0 && Skill(picked[0], w) < 4f)
                        gaps.Add(w.labelShort.CapitalizeFirst() + ": your best is " + picked[0].LabelShort + " with only skill " + Mathf.RoundToInt(Skill(picked[0], w)));
                    else if (picked.Count == 1 && need.Backup && (name == "Doctor" || name == "Cooking" || name == "Construction") && (second == null || Skill(second, w) < 4f) && all.Count > 2)
                        gaps.Add(w.labelShort.CapitalizeFirst() + ": it rests on " + picked[0].LabelShort + " alone" + (second == null ? "" : "; " + second.LabelShort + " has only skill " + Mathf.RoundToInt(Skill(second, w))));
            }

            // Hauling and cleaning go first to those with the least to do.
            var idle = able.OrderBy(p => load[p]).ToList();
            foreach (WorkTypeDef w in WorkTypeDefsUtility.WorkTypeDefsInPriorityOrder.Where(w => w.visible))
                if (Always.Contains(w.defName))
                    foreach (Pawn p in all)
                        plan[p][w] = 1;
                else if (Simple.Contains(w.defName))
                {
                    int many = wanted.TryGetValue(w.defName, out int n) ? n : Mathf.CeilToInt(able.Count / 3f);
                    var can = idle.Where(p => !p.WorkTypeIsDisabled(w)).ToList();
                    for (int i = 0; i < can.Count; i++)
                        plan[can[i]][w] = i < many ? 3 : 4;
                }

            return plan;
        }

        // What would change, without what is locked or cannot be done. People who are down keep what they have.
        static List<(Pawn p, WorkTypeDef w, int to)> Changes(Map m, List<string> gaps)
        {
            var all = Workers(m);
            return Spread(m, all, gaps).Where(x => Able(x.Key)).SelectMany(x => x.Value.Where(y => !x.Key.WorkTypeIsDisabled(y.Key) && !Locked(x.Key, y.Key) && Now(x.Key, y.Key) != y.Value).Select(y => (x.Key, y.Key, y.Value))).ToList();
        }

        // Without numbers the game shows only on and off; an old number behind it does not count.
        static int Now(Pawn p, WorkTypeDef w) => Current.Game.playSettings.useWorkPriorities ? p.workSettings.GetPriority(w) : p.workSettings.GetPriority(w) > 0 ? -1 : 0;

        static object Told(List<(Pawn p, WorkTypeDef w, int to)> l) => l.GroupBy(x => x.p).ToDictionary(g => g.Key.LabelShort, g => (object)string.Join(", ", g.Select(x => x.w.defName + " " + (Now(x.p, x.w) < 0 ? "on" : Now(x.p, x.w).ToString()) + " to " + x.to)));

        static void Apply(List<(Pawn p, WorkTypeDef w, int to)> l)
        {
            Current.Game.playSettings.useWorkPriorities = true;
            foreach (var(p, w, to) in l)
                p.workSettings.SetPriority(w, to);
        }

        public static void Check()
        {
            if (!Auto)
                return;
            int tick = Find.TickManager.TicksGame;
            Map m = Kit.HomeMap();
            // Not in the middle of a fight, when hurt people come and go.
            if (m == null || last >= 0 && tick >= last && tick - last < 5000 || m.dangerWatcher.DangerRating == StoryDanger.High)
                return;
            last = tick;
            var gaps = new List<string>();
            Apply(Changes(m, gaps));
            foreach (string g in gaps.Where(told.Add))
                Lookout.Happened("work " + g, 13, false, g + ". Train someone, or look for this when you take in new people.");
        }

        [Command("crew", "how the work is best spread: what would change, jobs that rest on nobody or one person, what is locked, and whether the mod keeps it so by itself", "Read")]
        public static object Show(Args a)
        {
            store.Need();
            Map m = CurrentMap();
            var gaps = new List<string>();
            var l = Changes(m, gaps);
            return new Row
            {
                ["auto"] = auto,
                ["changes"] = l.Count > 0 ? Told(l) : null,
                ["gaps"] = gaps.Cast<object>().ToList(),
                ["wants"] = Needs(m, Workers(m).Count(Able)).Where(x => x.Main > 0).ToDictionary(x => x.Work.defName, x => (object)x.Main),
                ["set"] = wanted.Count > 0 ? wanted.ToDictionary(x => x.Key, x => (object)x.Value) : null,
                ["locked"] = locked.Select(s => (object)((Kit.FindPawn(s.Split('/')[0], false)?.LabelShort ?? s.Split('/')[0]) + (s.Contains('/') ? " " + s.Split('/')[1] : ""))).ToList(),
                ["note"] = "1 is first, 4 last, 0 off"
            };
        }

        [Command("crew-set", "spread the work well {apply?: true does it once now, auto?: true keeps it so by itself as people get hurt, join or food runs low, people?: {Cooking: 2} how many main people a job gets, null for the usual number, lock?: [{id, work?}] never touches that person, or only that job, unlock?: same}; show the player the changes from crew first", "Act")]
        public static object Set(Args a)
        {
            store.Need();
            Map m = CurrentMap();
            string Key(object o)
            {
                var x = o as Args ?? throw new ArgumentException("lock and unlock are lists of {id, work?}");
                return Kit.Pawn(x).ThingID + (Has(x, "work") ? "/" + Kit.Def<WorkTypeDef>(Text(x, "work"), "work type").defName : "");
            }

            var add = Has(a, "lock") ? Items(a["lock"]).Select(Key).ToList() : new List<string>();
            var drop = Has(a, "unlock") ? Items(a["unlock"]).Select(Key).ToList() : new List<string>();
            var people = new Dictionary<string, int?>();
            if (Has(a, "people"))
                foreach (var x in a["people"] as Args ?? throw new ArgumentException("people is like {Cooking: 2}"))
                {
                    int? n = x.Value == null ? (int?)null : ToInt(x.Value);
                    if (n < 0 || n > 50)
                        throw new ArgumentException("0 to 50 people");
                    people[Kit.Def<WorkTypeDef>(x.Key, "work type").defName] = n;
                }

            locked.UnionWith(add);
            locked.ExceptWith(drop);
            foreach (var x in people)
                if (x.Value == null)
                    wanted.Remove(x.Key);
                else
                    wanted[x.Key] = x.Value.Value;
            auto = Bool(a, "auto") ?? auto;
            store.Save();
            var gaps = new List<string>();
            var l = Changes(m, gaps);
            bool now = Bool(a, "apply") == true || Bool(a, "auto") == true;
            object what = l.Count > 0 ? Told(l) : null;
            if (now)
                Apply(l);
            return new Row { ["auto"] = auto, [now ? "changed" : "wouldChange"] = what, ["gaps"] = gaps.Cast<object>().ToList() };
        }
    }
}
