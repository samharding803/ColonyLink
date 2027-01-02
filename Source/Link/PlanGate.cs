using System;
using System.Collections.Generic;
using System.Linq;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;

    // Only these narrowly specified forms may cross the approval boundary.
    internal static class PlanGate
    {
        internal const int Lifetime = 30000;

        internal static void Fields(Args a, params string[] allowed)
        {
            if (a == null || a.Any(p => !allowed.Contains(p.Key) || p.Value == null))
                throw new ArgumentException("unexpected plan arguments, allowed: " + string.Join(", ", allowed));
        }

        static string Word(Args a, string k)
        {
            if (!a.TryGetValue(k, out var v) || !(v is string s) || string.IsNullOrWhiteSpace(s)
                || s.Length > 100 || s.Any(char.IsControl))
                throw new ArgumentException("missing or invalid " + k);
            return s;
        }

        static void Number(Args a, string key, int min = 0, int max = 10000)
        {
            if (a.TryGetValue(key, out var v) && (v is int || v is long || v is double))
            {
                double n = Convert.ToDouble(v);
                if (n >= min && n <= max && n == Math.Truncate(n)) return;
            }
            throw new ArgumentException("missing or invalid " + key);
        }

        internal static List<(string cmd, Args args)> Parse(Args input)
        {
            Fields(input, "steps");
            if (!input.TryGetValue("steps", out object list) || !(list is List<object> steps) || steps.Count is < 1 or > 6)
                throw new ArgumentException("supply 1-6 plan steps");
            var parsed = new List<(string cmd, Args args)>();
            var single = new HashSet<string>();
            foreach (var step in steps)
            {
                var row = step as Args;
                Fields(row, "cmd", "args");
                var cmd = Word(row, "cmd");
                if (!row.TryGetValue("args", out object obj) || !(obj is Args a))
                    throw new ArgumentException("every plan step requires args");
                if (cmd != "build" && !single.Add(cmd)) throw new ArgumentException("duplicate step: " + cmd);
                switch (cmd)
                {
                    case "harvest-nearest":
                        Fields(a, "find", "x", "z", "radius", "count", "want", "id", "forBuild");
                        Word(a, "find");
                        if (a.ContainsKey("id")) Word(a, "id");
                        if (a.ContainsKey("x") || a.ContainsKey("z"))
                        {
                            Number(a, "x"); Number(a, "z");
                            if (a.ContainsKey("id")) throw new ArgumentException("choose a center or pawn, never both");
                        }
                        if (a.ContainsKey("radius")) Number(a, "radius", 1, 250);
                        if (a.ContainsKey("count")) Number(a, "count", 1, 80);
                        if (a.ContainsKey("want")) Number(a, "want", 1);
                        if (a.TryGetValue("forBuild", out object gap) &&
                            (gap is not true || Word(a, "find") != "wood" || a.ContainsKey("want")))
                            throw new ArgumentException("forBuild:true requires find:wood without want");
                        break;
                    case "designate":
                        Fields(a, "order", "ids");
                        if (Word(a, "order") != "mine" || !a.TryGetValue("ids", out var ids)
                            || !(ids is List<object> targets) || targets.Count is < 1 or > 32 ||
                            targets.Any(n => !(n is string id) || string.IsNullOrWhiteSpace(id)) ||
                            targets.Distinct().Count() != targets.Count)
                            throw new ArgumentException("only mine with 1-32 distinct visible target ids");
                        break;
                    case "area-edit":
                        Fields(a, "area", "add");
                        if (Word(a, "area") != "Roof" || !a.TryGetValue("add", out var add) || !(add is Args rect))
                            throw new ArgumentException("only add a Roof rectangle");
                        Fields(rect, "x", "z", "x2", "z2");
                        foreach (string k in new[] { "x", "z", "x2", "z2" }) Number(rect, k);
                        break;
                    case "build":
                        Fields(a, "def", "x", "z", "stuff", "rot");
                        Word(a, "def"); Number(a, "x"); Number(a, "z");
                        if (a.ContainsKey("stuff")) Word(a, "stuff");
                        if (a.ContainsKey("rot")) Number(a, "rot", 0, 3);
                        break;
                    case "design-build":
                        Fields(a);
                        break;
                    default: throw new ArgumentException("unsupported plan step: " + cmd);
                }
                parsed.Add((cmd, a));
            }
            return parsed;
        }

        // A matching execution attempt consumes the offer even on preflight failure.
        internal sealed class Offer<T>
        {
            public readonly string Id = Guid.NewGuid().ToString("N");
            public readonly int Tick;
            readonly string scope;
            readonly T value;
            bool used;

            public Offer(T value, string scope, int tick)
            {
                this.value = value;
                this.scope = scope;
                Tick = tick;
            }

            public T Take(Args args, string current, int now)
            {
                Fields(args, "plan", "approved");
                if (!args.TryGetValue("approved", out var ok) || ok is not true || Word(args, "plan") != Id || used)
                    throw new InvalidOperationException("missing approval, unknown plan or already used");
                used = true;
                if (!RequestShape.Fresh(scope, current, Tick, now, Lifetime))
                    throw new InvalidOperationException("stale plan, request a new preview");
                return value;
            }
        }
    }
}
