using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using UnityEngine;
using Verse;

namespace ColonyLink
{
    public static class PlanCommands
    {
        const string Letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
        [Command("plans", "map plans with name, color, size and position {x?,z?,radius?: only plans touching that area, plus a text map}", "Read")]
        public static object Plans(IDictionary<string, object> args)
        {
            Map map = CurrentMap();
            IEnumerable<Plan> found = map.planManager.AllPlans;
            CellRect area = default;
            bool near = Has(args, "x") && Has(args, "z");
            if (near)
            {
                int r = Mathf.Clamp(Int(args, "radius", 20), 0, 60);
                area = CellRect.CenteredOn(new IntVec3(Int(args, "x"), 0, Int(args, "z")), r).ClipInsideMap(map);
                found = found.Where(p => p.Cells.Any(area.Contains));
            }

            List<Plan> list = found.Where(p => p.CellCount > 0).ToList();
            var marks = new Dictionary<Plan, char>();
            var plans = new List<object>();
            foreach (Plan p in list)
            {
                char mark = marks.Count < Letters.Length ? Letters[marks.Count] : '*';
                marks[p] = mark;
                Dictionary<string, object> row = Describe(p);
                if (near)
                    row["mark"] = mark.ToString();
                plans.Add(row);
            }

            var result = new Dictionary<string, object>
            {
                ["plans"] = plans
            };
            if (near)
            {
                var rows = new List<object>();
                for (int z = area.maxZ; z >= area.minZ; z--)
                {
                    var line = new char[area.Width];
                    for (int x = area.minX; x <= area.maxX; x++)
                    {
                        Plan p = map.planManager.PlanAt(new IntVec3(x, 0, z));
                        line[x - area.minX] = p != null && marks.TryGetValue(p, out char c) ? c : '.';
                    }

                    rows.Add(new string (line));
                }

                result["topLeft"] = new List<object>
                {
                    area.minX,
                    area.maxZ
                };
                result["rows"] = rows;
            }

            return result;
        }

        // The game keeps this setter private; it also refreshes the plan's material.
        static readonly MethodInfo SetColor = typeof(Plan).GetProperty("Color").GetSetMethod(true);
        sealed class Job
        {
            public CellRect Rect;
            public Plan Existing;
            public string Label;
            public ColorDef Color;
        }

        [Command("plan-set", "draw, name and color plans {plans:[{x,z,x2?,z2?,label?,color?}]}; with x2,z2 the rectangle becomes one plan, without them the existing plan at x,z is changed; colors: Gray Red Orange Yellow Green Cyan Blue Purple Pink", "Act")]
        public static object PlanSet(IDictionary<string, object> args)
        {
            Map map = CurrentMap();
            var items = new List<IDictionary<string, object>>();
            if (args.TryGetValue("plans", out object raw) && raw is System.Collections.IEnumerable many && !(raw is string))
            {
                foreach (object o in many)
                    items.Add(o as IDictionary<string, object> ?? throw new ArgumentException("each plan must be an object"));
            }
            else
                items.Add(args);
            if (items.Count == 0 || items.Count > 200)
                throw new ArgumentException("give 1-200 plans");
            // Check everything first, so a mistake changes nothing.
            var jobs = new List<Job>();
            foreach (IDictionary<string, object> it in items)
            {
                var a = new IntVec3(Int(it, "x"), 0, Int(it, "z"));
                var job = new Job
                {
                    Label = Text(it, "label"),
                    Color = FindColor(Text(it, "color"))
                };
                if (!a.InBounds(map))
                    throw new ArgumentException("cell is off the map: " + a);
                if (Has(it, "x2") || Has(it, "z2"))
                {
                    var b = new IntVec3(Int(it, "x2", a.x), 0, Int(it, "z2", a.z));
                    if (!b.InBounds(map))
                        throw new ArgumentException("cell is off the map: " + b);
                    job.Rect = CellRect.FromLimits(a, b);
                    if (job.Rect.Area > 10000)
                        throw new ArgumentException("one plan can have at most 10000 cells");
                }
                else
                {
                    job.Existing = map.planManager.PlanAt(a) ?? throw new ArgumentException("no plan at " + a + "; give x2 and z2 to draw one");
                    if (job.Label == null && job.Color == null)
                        throw new ArgumentException("give a label or a color");
                }

                jobs.Add(job);
            }

            var touched = new HashSet<Plan>();
            var done = new List<Plan>();
            foreach (Job job in jobs)
            {
                Plan plan = job.Existing;
                if (plan == null)
                {
                    List<IntVec3> cells = job.Rect.Cells.ToList();
                    foreach (IntVec3 c in cells)
                    {
                        Plan old = map.planManager.PlanAt(c);
                        if (old == null)
                            continue;
                        old.RemoveCell(c);
                        touched.Add(old);
                    }

                    plan = new Plan(job.Color ?? FindColor("Gray"), map.planManager); // registers itself
                    foreach (IntVec3 c in cells)
                        plan.AddCell(c);
                }
                else if (job.Color != null)
                    SetColor.Invoke(plan, new object[] { job.Color });
                if (job.Label != null)
                    plan.RenamableLabel = job.Label;
                done.Add(plan);
            }

            foreach (Plan p in touched)
                if (p.CellCount > 0)
                    p.CheckContiguous();
            Labels.Forget();
            return new Dictionary<string, object>
            {
                ["changed"] = done.Where(p => p.CellCount > 0).Distinct().Select(p => (object)Describe(p)).ToList()
            };
        }

        static Dictionary<string, object> Describe(Plan p)
        {
            List<IntVec3> cells = p.Cells;
            return new Dictionary<string, object>
            {
                ["label"] = p.RenamableLabel,
                ["color"] = (p.Color?.defName ?? "").Replace("Plan", ""),
                ["tiles"] = cells.Count,
                ["x"] = new List<object>
                {
                    cells.Min(c => c.x),
                    cells.Max(c => c.x)
                },
                ["z"] = new List<object>
                {
                    cells.Min(c => c.z),
                    cells.Max(c => c.z)
                },
                ["hidden"] = p.Hidden
            };
        }

        static Map CurrentMap()
        {
            if (Current.ProgramState != ProgramState.Playing || Find.CurrentMap == null)
                throw new InvalidOperationException("no map is open");
            return Find.CurrentMap;
        }

        internal static ColorDef FindColor(string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;
            string wanted = name.StartsWith("Plan", StringComparison.OrdinalIgnoreCase) ? name : "Plan" + name;
            return DefDatabase<ColorDef>.AllDefsListForReading.FirstOrDefault(d => string.Equals(d.defName, wanted, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException("unknown plan color: " + name);
        }

        static bool Has(IDictionary<string, object> a, string k) => a.TryGetValue(k, out object v) && v != null;
        static int Int(IDictionary<string, object> a, string k, int? fallback = null)
        {
            if (Has(a, k))
                return Convert.ToInt32(a[k], System.Globalization.CultureInfo.InvariantCulture);
            return fallback ?? throw new ArgumentException("missing " + k);
        }

        static string Text(IDictionary<string, object> a, string k)
        {
            if (!Has(a, k))
                return null;
            string s = a[k].ToString().Replace('\n', ' ').Trim();
            if (s.Length == 0)
                return null;
            return s.Length > 40 ? s.Substring(0, 40) : s;
        }
    }
}
