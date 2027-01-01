using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Verse;

namespace ColonyLink
{
    public static class Registry
    {
        public sealed class Entry
        {
            public CommandAttribute Info;
            public Func<IDictionary<string, object>, object> Run;
        }

        public static readonly SortedDictionary<string, Entry> All = Build();
        static SortedDictionary<string, Entry> Build()
        {
            var d = new SortedDictionary<string, Entry>(StringComparer.Ordinal);
            foreach (Type t in typeof(Registry).Assembly.GetTypes())
                foreach (MethodInfo m in t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    var a = m.GetCustomAttribute<CommandAttribute>();
                    if (a != null)
                        d.Add(a.Name, new Entry { Info = a, Run = (Func<IDictionary<string, object>, object>)Delegate.CreateDelegate(typeof(Func<IDictionary<string, object>, object>), m) });
                }

            return d;
        }

        [Command("help", "list commands {find?: word in the name or help, name?: one command in full, names?: several in full}", "Read", Menu = true)]
        public static object Help(IDictionary<string, object> args)
        {
            string name = Arguments.Text(args, "name"), find = Arguments.Text(args, "find");
            if (Arguments.Has(args, "names"))
                return Arguments.Items(args["names"]).Select(n => Find(n?.ToString())).Distinct().ToDictionary(e => e.Info.Name, e => (object)e.Info.Help);
            if (name != null)
            {
                Entry e = Find(name);
                return new Dictionary<string, object>
                {
                    ["name"] = e.Info.Name,
                    ["act"] = e.Info.Act,
                    ["help"] = e.Info.Help
                };
            }

            if (find == null)
            {
                object Names(bool act) => string.Join(" ", All.Values.Where(e => e.Info.Act == act && (!e.Info.Test || TestTools.On)).Select(e => e.Info.Name));
                return new Dictionary<string, object>
                {
                    ["read"] = Names(false),
                    ["act"] = Names(true),
                    ["note"] = "give name for one command in full, or find for a word"
                };
            }

            bool Hit(Entry e) => find == null || (e.Info.Name + " " + e.Info.Help).IndexOf(find, StringComparison.OrdinalIgnoreCase) >= 0;
            object Rows(bool act) => All.Values.Where(e => e.Info.Act == act && (!e.Info.Test || TestTools.On) && Hit(e)).ToDictionary(e => e.Info.Name, e => (object)e.Info.Help);
            return new Dictionary<string, object>
            {
                ["read"] = Rows(false),
                ["act"] = Rows(true)
            };
        }

        public static Entry Find(string name)
        {
            if (name != null && All.TryGetValue(name, out Entry e))
                return e;
            var near = All.Keys.Where(k => name != null && name.Split('-').Any(p => p.Length > 2 && k.Contains(p))).Take(6);
            throw new ArgumentException("no command " + name + (near.Any() ? "; close ones: " + string.Join(", ", near) : "; use help"));
        }
    }
}
