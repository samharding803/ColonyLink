using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using RimWorld;
using UnityEngine;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    public static class ModCommands
    {
        const string Me = "sam.colonylink";
        public static ModMetaData Installed(string id)
        {
            string b = Book.Bare(id);
            var l = ModLister.AllInstalledMods.Where(m => Book.Bare(m.PackageId) == b).ToList();
            return l.FirstOrDefault(m => m.PackageId.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? l.FirstOrDefault(m => m.Active) ?? l.FirstOrDefault();
        }

        // By package id, workshop number or name.
        public static ModMetaData Find(string s)
        {
            ModMetaData m = Installed(s) ?? ModLister.AllInstalledMods.FirstOrDefault(x => Book.WorkshopId(x).ToString() == s && s != "0");
            if (m != null)
                return m;
            var l = ModLister.AllInstalledMods.Where(x => x.Name.Equals(s, StringComparison.OrdinalIgnoreCase)).ToList();
            if (l.Count == 0)
                l = ModLister.AllInstalledMods.Where(x => Kit.Match(s, x.Name)).ToList();
            return l.Count == 1 ? l[0] : throw new ArgumentException(l.Count == 0 ? "no installed mod " + s : s + " could be " + string.Join(", ", l.Take(8).Select(x => x.PackageIdPlayerFacing)));
        }

        // New downloads show up only after the game looks again. During play that waits, as it would touch the running list.
        static void Refresh()
        {
            if (Current.ProgramState == ProgramState.Entry && Verse.Find.WindowStack.WindowOfType<Page_ModsConfig>() == null)
                ModLister.RebuildModList();
        }

        [Command("mods", "active mods in load order with problems {find?, details?: versions and order access, installed?: true also those that are off}", "Read", Menu = true)]
        public static object List(Args a)
        {
            string f = Text(a, "find");
            bool all = Bool(a, "installed") ?? false;
            if (all)
                Refresh();
            var run = LoadedModManager.RunningModsListForReading;
            var metas = run.Select(p => p.ModMetaData).Where(m => m != null).ToList();
            var r = new Row
            {
                ["running"] = run.Where(m => Kit.Match(f, m.Name, m.PackageId)).Select(m => (object)(m.Name + " (" + m.PackageIdPlayerFacing + ")")).ToList(),
                ["problems"] = Problems(metas) is List<string> p && p.Count > 0 ? p.Cast<object>().ToList() : null
            };
            if (Bool(a,"details")==true)
            {
                r["versions"]=run.Where(m=>Kit.Match(f,m.Name,m.PackageId)).Select(m=>(object)(m.Name +
                    (string.IsNullOrWhiteSpace(m.ModMetaData?.ModVersion) ? "" : " " + m.ModMetaData.ModVersion))).ToList();
                r["access"]=Coop.Access();
            }
            if (all)
                r["off"] = ModLister.AllInstalledMods.Where(m => !run.Any(x => x.PackageId == m.PackageId) && Kit.Match(f, m.Name, m.PackageId)).OrderBy(m => m.Name).Select(m => (object)(m.Name + " (" + m.PackageIdPlayerFacing + ")" + (m.VersionCompatible ? "" : " not for " + Shop.Version))).ToList();
            return r;
        }

        [Command("mod", "one installed mod: description, what it needs, load order rules, and what it adds to the game {id: package id, workshop number or name, find?: words in the things it adds}", "Read", Menu = true)]
        public static object One(Args a)
        {
            ModMetaData m = Find(Text(a, "id") ?? throw new ArgumentException("missing id"));
            string find = Text(a, "find");
            ModContentPack p = LoadedModManager.RunningModsListForReading.FirstOrDefault(x => x.PackageId == m.PackageId);
            string d = Kit.Clean(m.Description) ?? "";
            var r = new Row
            {
                ["name"] = m.Name,
                ["id"] = m.PackageIdPlayerFacing,
                ["workshop"] = Book.WorkshopId(m) is ulong w && w > 0 ? w.ToString() : null,
                ["by"] = m.AuthorsString,
                ["version"] = m.ModVersion,
                ["running"] = p != null,
                ["fitsThisGame"] = m.VersionCompatible,
                ["about"] = find != null ? null : d.Length > 1500 ? d.Substring(0, 1500) + "…" : d,
                ["needs"] = Or(m.Dependencies.Select(x => x.displayName ?? x.packageId)),
                ["loadAfter"] = Or(m.LoadAfter.Concat(m.ForceLoadAfter).Distinct()),
                ["loadBefore"] = Or(m.LoadBefore.Concat(m.ForceLoadBefore).Distinct()),
                ["clashesWith"] = Or(m.IncompatibleWith),
                ["hasCode"] = p?.assemblies.loadedAssemblies.Count > 0
            };
            if (p != null)
                r["adds"] = p.AllDefs.Where(x => Kit.Match(find, x.defName, x.label) && !(x is ThingDef t && Current.ProgramState == ProgramState.Playing && !Kit.Known(t))).GroupBy(x => x is ThingDef t ? t.IsWeapon ? "weapons" : t.IsApparel ? "clothes and armor" : t.building != null ? "buildings" : t.race != null ? "creatures" : t.plant != null ? "plants" : t.category == ThingCategory.Item ? "items" : "other things" : x.GetType().Name).OrderByDescending(g => g.Count()).Take(30).ToDictionary(g => g.Key, g => (object)(g.Count() + ": " + string.Join(", ", g.Where(x => !string.IsNullOrEmpty(x.label)).Take(find == null ? 12 : 40).Select(x => x.label + " [" + x.defName + "]"))));
            return r;
        }

        static object Or(IEnumerable<string> l) => l.Select(x => (object)x).ToList() is List<object> o && o.Count > 0 ? o : null;

        // What a mod says about itself, as far as the order of the list goes.
        public sealed class Rules
        {
            public string Id, Name;
            public bool Fits = true;
            public List<(string id, string name, List<string> or)> Needs = new List<(string, string, List<string>)>();
            public List<string> After = new List<string>(), Before = new List<string>(), Clash = new List<string>();
            public bool Is(string id) => Book.Bare(id.Trim()) == Book.Bare(Id);
        }

        static Rules Of(ModMetaData m) => new Rules
        {
            Id = m.PackageId,
            Name = m.Name,
            Fits = m.VersionCompatible,
            Needs = m.Dependencies.Select(d => (d.packageId, d.displayName ?? d.packageId, d.alternativePackageIds ?? new List<string>())).ToList(),
            After = m.LoadAfter.Concat(m.ForceLoadAfter).Distinct().ToList(),
            Before = m.LoadBefore.Concat(m.ForceLoadBefore).Distinct().ToList(),
            Clash = m.IncompatibleWith
        };

        static List<string> Problems(List<ModMetaData> l) => Problems(l.Select(Of).ToList(), id => Installed(id) != null);
        static List<ModMetaData> Sort(List<ModMetaData> l, out string loop) => Sort(l.Select(Of).ToList(), out loop).Select(r => l.First(m => m.PackageId == r.Id)).ToList();

        public static List<string> Problems(List<Rules> l, Func<string, bool> installed)
        {
            var bad = new List<string>();
            int At(string id) => l.FindIndex(m => m.Is(id));
            for (int i = 0; i < l.Count; i++)
            {
                Rules m = l[i];
                if (!m.Fits)
                    bad.Add(m.Name + " is not made for this game version");
                foreach (var d in m.Needs)
                    if (At(d.id) < 0 && !d.or.Any(x => At(x) >= 0))
                        bad.Add(m.Name + " needs " + d.name + (installed(d.id) ? ", which is installed but off" : ", which is not installed"));
                foreach (string x in m.Clash.Where(x => At(x) >= 0))
                    bad.Add(m.Name + " does not work with " + l[At(x)].Name);
                foreach (string x in m.After.Where(x => At(x) > i))
                    bad.Add(m.Name + " has to load after " + l[At(x)].Name);
                foreach (string x in m.Before.Where(x => At(x) >= 0 && At(x) < i))
                    bad.Add(m.Name + " has to load before " + l[At(x)].Name);
            }

            foreach (var g in l.GroupBy(m => Book.Bare(m.Id)).Where(g => g.Count() > 1))
                bad.Add(g.First().Name + " is in the list twice");
            return bad;
        }

        // Keeps the given order as far as the mods' own rules allow.
        public static List<Rules> Sort(List<Rules> l, out string loop)
        {
            loop = null;
            var before = l.ToDictionary(m => m, m => new HashSet<Rules>());
            foreach (Rules m in l)
            {
                foreach (string x in m.After.Concat(m.Needs.Select(d => d.id)))
                    if (l.FirstOrDefault(o => o.Is(x)) is Rules o && o != m && !(m.Before.Any(o.Is) && !m.After.Contains(x)))
                        before[m].Add(o);
                foreach (string x in m.Before)
                    if (l.FirstOrDefault(o => o.Is(x)) is Rules o && o != m)
                        before[o].Add(m);
            }

            // What has to come first is pulled up. Pushing things down instead would drag the game itself behind other mods.
            var order = new List<Rules>();
            var open = new HashSet<Rules>();
            string circle = null;
            void Place(Rules m)
            {
                if (order.Contains(m))
                    return;
                if (!open.Add(m))
                {
                    circle = circle ?? "the load order rules go in a circle near " + m.Name;
                    return;
                }

                foreach (Rules o in l.Where(before[m].Contains))
                    Place(o);
                order.Add(m);
            }

            foreach (Rules m in l)
                Place(m);
            loop = circle;
            return order;
        }

        [Command("mod-set", "change which mods are on and their order; the player gets a window and has to click yes, then the game restarts. Main menu only, except preview {from?: list name, \"colony:<name>\" or \"save:<name>\" to start from, default the running mods, add?: [ids], remove?: [ids], order?: [all ids in order], sort?: default true by the mods' own rules, name?: also keep it under this name, note?, preview?: true shows the result, problems and saves it would hurt}", "Act", Menu = true)]
        public static object Set(Args a)
        {
            bool preview = Bool(a, "preview") ?? false;
            if (!preview && Current.ProgramState != ProgramState.Entry)
                throw new InvalidOperationException("this needs a restart, so go to the main menu first: quit {confirm:true, menu:true} saves and does that, with the player's yes. preview works now");
            Refresh();
            var lost = new List<string>();
            var l = new List<ModMetaData>();
            void Put(ModMetaData m)
            {
                if (!l.Any(x => Book.Bare(x.PackageId) == Book.Bare(m.PackageId)))
                    l.Add(m);
            }

            var now = Book.Running();
            foreach (Book.Entry e in Text(a, "from") is string from ? Book.Named(from) : now)
                if (Installed(e.Id) is ModMetaData m)
                    Put(m);
                else
                    lost.Add(e.Name + (e.Workshop > 0 ? " (workshop " + e.Workshop + ")" : " (" + e.Id + ")"));
            if (Has(a, "order"))
            {
                var o = Items(a["order"]).Select(x => Find(x.ToString())).ToList();
                l = o.Concat(l.Where(m => !o.Contains(m))).ToList();
            }

            if (Has(a, "remove"))
                foreach (object x in Items(a["remove"]))
                {
                    ModMetaData m = Find(x.ToString());
                    if (l.RemoveAll(y => Book.Bare(y.PackageId) == Book.Bare(m.PackageId)) == 0)
                        throw new ArgumentException(m.Name + " is not in that list");
                }

            if (Has(a, "add"))
                foreach (object x in Items(a["add"]))
                    Put(Find(x.ToString()));
            if (!l.Any(m => m.IsCoreMod))
                throw new InvalidOperationException("the game itself (Core) has to stay on");
            // Without these two there would be nobody left to put things right again.
            foreach (string must in new[] { "brrainz.harmony", Me })
                if (!l.Any(m => Book.Bare(m.PackageId) == must) && Installed(must) is ModMetaData x && now.Any(e => Book.Bare(e.Id) == must))
                {
                    if (Text(a, "from") == null || Has(a, "remove") && Items(a["remove"]).Any(y => Book.Bare(Find(y.ToString()).PackageId) == must))
                        throw new InvalidOperationException(x.Name + " has to stay on, or the assistant is gone; the player can switch it off in the Mods screen");
                    l.Add(x);
                }

            string loop = null;
            if (Bool(a, "sort") ?? true)
                l = Sort(l, out loop);
            var bad = Problems(l);
            if (loop != null)
                bad.Add(loop);
            var then = l.Select(m => new Book.Entry { Id = m.PackageId, Name = m.Name, Workshop = Book.WorkshopId(m) }).ToList();
            string change = Book.Change(now, then);
            var off = new HashSet<string>(now.Select(e => Book.Bare(e.Id)).Except(then.Select(e => Book.Bare(e.Id))));
            var saves = off.Count == 0 ? new List<string>() : Book.SavesUsing(off);
            var r = new Row
            {
                ["change"] = change?.Replace("Missing now:", "Switched off:").Replace("New:", "Switched on:"),
                ["mods"] = l.Select(m => (object)(m.Name + " (" + m.PackageIdPlayerFacing + ")")).ToList(),
                ["problems"] = Or(bad),
                ["notInstalled"] = Or(lost),
                ["savesThatNeedWhatGoesOff"] = Or(saves)
            };
            if (preview)
                return r;
            if (change == null)
                throw new InvalidOperationException("that is the list that runs now");
            string text = "The assistant wants to change your mods and restart the game.\n\n" + r["change"] + "\n\n" + l.Count + " mods will be on." + (lost.Count == 0 ? "" : "\n\nNot installed, so left out: " + string.Join(", ", lost)) + (bad.Count == 0 ? "" : "\n\nProblems:\n" + string.Join("\n", bad.Take(20).Select(x => "- " + x))) + (saves.Count == 0 ? "" : "\n\nWARNING: these saves use mods that would be switched off. Loading and saving them that way can break them:\n" + string.Join("\n", saves.Take(12).Select(x => "- " + x)) + "\nPut the old list back before you play them.");
            string kept = null, name = Text(a, "name");
            if (name != null && (!GenText.IsValidFilename(name) || name.StartsWith("before ") || name.Contains(":")))
                throw new ArgumentException("that name cannot be used");
            return Consent.Ask("Change mods and restart?", text, () =>
            {
                if (Current.ProgramState != ProgramState.Entry)
                    throw new InvalidOperationException("a colony is loaded now; go to the main menu first");
                kept = Book.Backup(now);
                if (name != null)
                    Book.Keep(name, Text(a, "note"), then);
                ModsConfig.SaveFromList(l.Select(m => m.PackageId).ToList());
                restart = Time.realtimeSinceStartup + 2f;
            }, () => new Row { ["changed"] = true, ["before"] = kept, ["note"] = "the game restarts now; the old list is kept under \"" + kept + "\"" });
        }

        static float restart;
        public static void Check()
        {
            if (restart <= 0f || Time.realtimeSinceStartup < restart)
                return;
            restart = 0f;
            GenCommandLine.Restart();
        }

        [Command("mod-remove", "unsubscribe from Workshop mods that are off, which deletes their files; the player gets a window and has to click yes {ids}", "Act", Menu = true)]
        public static object Remove(Args a)
        {
            var l = Kit.Names(a).Select(Find).Distinct().ToList();
            foreach (ModMetaData m in l)
            {
                if (Book.WorkshopId(m) == 0)
                    throw new InvalidOperationException(m.Name + " is not from the Workshop; the player can delete its folder");
                if (LoadedModManager.RunningModsListForReading.Any(p => p.PackageId == m.PackageId))
                    throw new InvalidOperationException(m.Name + " is running; switch it off with mod-set first");
            }

            var saves = Book.SavesUsing(new HashSet<string>(l.Select(m => Book.Bare(m.PackageId))));
            var ids = l.Select(Book.WorkshopId).ToList();
            return Consent.Ask("Remove mods?", "The assistant wants to unsubscribe from these Workshop mods. Steam then deletes them from this computer; you can download them again as long as they are on the Workshop.\n\n" + string.Join("\n", l.Select(m => "- " + m.Name)) + (saves.Count == 0 ? "" : "\n\nWARNING: these saves use them:\n" + string.Join("\n", saves.Take(12).Select(x => "- " + x))), () => ids.ForEach(Shop.Drop), () => new Row { ["removed"] = l.Select(m => (object)m.Name).ToList() });
        }

        static readonly Regex Frame = new Regex(@"([A-Za-z_][\w`+<>]*(?:\.[\w`+<>]+)+)[:.]([\w<>.]+)\s*(?=\()", RegexOptions.Compiled);

        [Command("mod-errors", "which mods stand behind the errors in the log {last?: default 20 errors, warnings?: true}: mods whose own code is in the trace, mods that changed the game's code on the way, and mods named in the text. A lead, not proof", "Read", Menu = true)]
        public static object Errors(Args a)
        {
            bool warn = Bool(a, "warnings") ?? false;
            var msgs = Log.Messages.Where(m => m.type == LogMessageType.Error || warn && m.type == LogMessageType.Warning).ToList();
            var mods = LoadedModManager.RunningModsListForReading.Where(m => !m.IsOfficialMod).ToList();
            var spaces = new Dictionary<string, ModContentPack>();
            var byAssembly = new Dictionary<Assembly, ModContentPack>();
            foreach (ModContentPack m in mods)
                foreach (Assembly s in m.assemblies.loadedAssemblies)
                {
                    byAssembly[s] = m;
                    foreach (Type t in Types(s))
                        if (t.FullName != null && !t.FullName.StartsWith("<") && !t.FullName.StartsWith("System.") && !t.FullName.StartsWith("Microsoft."))
                            spaces[t.FullName.Replace('+', '.')] = m;
                }

            var patched = Patched(byAssembly);
            var score = new Dictionary<ModContentPack, int>();
            var rows = new List<object>();
            foreach (LogMessage g in msgs.Skip(Math.Max(0, msgs.Count - Mathf.Clamp(Int(a, "last", 20), 1, 100))))
            {
                var own = new List<ModContentPack>();
                var touched = new List<ModContentPack>();
                foreach (Match f in Frame.Matches(g.text + "\n" + g.StackTrace))
                {
                    string type = f.Groups[1].Value.Replace('+', '.'), key = type + "." + f.Groups[2].Value;
                    if (spaces.TryGetValue(type, out ModContentPack m) || type.LastIndexOf('.') is int cut && cut > 0 && spaces.TryGetValue(type.Substring(0, cut), out m))
                        own.Add(m);
                    if (patched.TryGetValue(key, out var p))
                        touched.AddRange(p);
                }

                own = own.Where(m => Book.Bare(m.PackageId) != Me).Distinct().ToList();
                touched = touched.Distinct().Except(own).Where(m => Book.Bare(m.PackageId) != Me).ToList();
                var named = mods.Where(m => !own.Contains(m) && (m.Name.Length > 5 && g.text.IndexOf(m.Name, StringComparison.OrdinalIgnoreCase) >= 0 || g.text.IndexOf(Book.Bare(m.PackageId), StringComparison.OrdinalIgnoreCase) >= 0 || g.text.IndexOf(m.RootDir, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
                foreach (ModContentPack m in own.Concat(named))
                    score[m] = (score.TryGetValue(m, out int n) ? n : 0) + 5;
                foreach (ModContentPack m in touched)
                    score[m] = (score.TryGetValue(m, out int n) ? n : 0) + 1;
                rows.Add(new Row { ["error"] = g.text.Length > 260 ? g.text.Substring(0, 260) + "…" : g.text, ["times"] = g.repeats > 1 ? (object)g.repeats : null, ["code"] = Or(own.Select(m => m.Name)), ["named"] = Or(named.Select(m => m.Name)), ["changedTheGameThere"] = Or(touched.Take(8).Select(m => m.Name)) });
            }

            return new Row
            {
                ["total"] = msgs.Count,
                ["suspects"] = Or(score.OrderByDescending(s => s.Value).Take(8).Select(s => s.Key.Name + " (" + s.Key.PackageIdPlayerFacing + "), weight " + s.Value)),
                ["errors"] = rows,
                ["next"] = msgs.Count == 0 ? null : "To be sure: switch the first suspect off on a throwaway colony, never on an important save, and see if the error is gone. If nobody stands out, switch off half of the mods and halve again. mod-lists shows what changed before the errors began."
            };
        }

        static Type[] Types(Assembly s)
        {
            try
            {
                return s.GetTypes();
            }
            catch (ReflectionTypeLoadException e)
            {
                return e.Types.Where(t => t != null).ToArray();
            }
        }

        // Harmony is reached by name, as in Hooks. The key is the game method, the value every mod that changed it.
        static Dictionary<string, List<ModContentPack>> Patched(Dictionary<Assembly, ModContentPack> byAssembly)
        {
            var d = new Dictionary<string, List<ModContentPack>>();
            try
            {
                Type h = AppDomain.CurrentDomain.GetAssemblies().Select(x => x.GetType("HarmonyLib.Harmony", false)).FirstOrDefault(t => t != null);
                if (h == null)
                    return d;
                MethodInfo info = h.GetMethod("GetPatchInfo", BindingFlags.Public | BindingFlags.Static);
                foreach (MethodBase m in ((IEnumerable<MethodBase>)h.GetMethod("GetAllPatchedMethods", BindingFlags.Public | BindingFlags.Static).Invoke(null, null)).ToList())
                {
                    object p = info.Invoke(null, new object[] { m });
                    if (p == null || m.DeclaringType == null)
                        continue;
                    var by = new List<ModContentPack>();
                    foreach (string kind in new[] { "Prefixes", "Postfixes", "Transpilers", "Finalizers" })
                        if (p.GetType().GetField(kind)?.GetValue(p) is System.Collections.IEnumerable l)
                            foreach (object one in l)
                                if (one.GetType().GetProperty("PatchMethod")?.GetValue(one) is MethodInfo own && own.DeclaringType != null && byAssembly.TryGetValue(own.DeclaringType.Assembly, out ModContentPack mod) && !by.Contains(mod))
                                    by.Add(mod);
                    if (by.Count > 0)
                        d[m.DeclaringType.FullName.Replace('+', '.') + "." + m.Name] = by;
                }
            }
            catch (Exception e)
            {
                Note.Once("[Colony Link] patches could not be read: " + e, 9911831);
            }

            return d;
        }
    }
}
