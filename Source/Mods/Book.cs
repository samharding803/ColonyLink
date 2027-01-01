using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using RimWorld;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // Which mods each colony was played with, and mod lists by name.
    public static class Book
    {
        public sealed class Entry
        {
            public string Id, Name;
            public ulong Workshop;
            public uint Stamp;
        }

        static string Dir(string sub) => Path.Combine(Link.Folder, sub);
        static string ColonyFile(string id) => Path.Combine(Dir("colonies"), id + ".mods.json");
        static string ListFile(string name) => Path.Combine(Dir("modlists"), name + ".json");
        const string Steam = "_steam"; // the game puts this behind the id of a Workshop mod that is also in the Mods folder
        public static string Bare(string id) => (id = id.ToLowerInvariant()).EndsWith(Steam) ? id.Substring(0, id.Length - Steam.Length) : id;
        public static ulong WorkshopId(ModMetaData m) => m != null && m.OnSteamWorkshop && ulong.TryParse(m.FolderName, out ulong n) ? n : 0;

        static uint Stamp(ModContentPack p, ulong workshop)
        {
            uint t = workshop == 0 ? 0 : Shop.Stamp(workshop);
            if (t > 0)
                return t;
            // A mod put in the Mods folder by hand has no Steam date, so its own files tell.
            DateTime last = new DirectoryInfo(p.RootDir).EnumerateFiles("About.xml", SearchOption.AllDirectories).Concat(new DirectoryInfo(p.RootDir).EnumerateFiles("*.dll", SearchOption.AllDirectories)).Select(f => f.LastWriteTimeUtc).DefaultIfEmpty(DateTime.UnixEpoch).Max();
            return (uint)Math.Max(0, new DateTimeOffset(last).ToUnixTimeSeconds());
        }

        public static List<Entry> Running() => LoadedModManager.RunningModsListForReading.Select(p =>
        {
            ulong w = WorkshopId(p.ModMetaData);
            uint s = 0;
            if (!p.IsOfficialMod)
                try
                {
                    s = Stamp(p, w);
                }
                catch (Exception e)
                {
                    Note.Once("[Colony Link] mod dates: " + e, 9911829);
                }

            return new Entry { Id = p.PackageId, Name = p.Name, Workshop = w, Stamp = s };
        }).ToList();

        static object Rows(IEnumerable<Entry> l) => l.Select(e => (object)new Row { ["id"] = e.Id, ["name"] = e.Name, ["workshop"] = e.Workshop.ToString(), ["stamp"] = (long)e.Stamp }).ToList();
        static List<Entry> Entries(object rows) => ((List<object>)rows).Cast<Dictionary<string, object>>().Select(d => new Entry { Id = (string)d["id"], Name = d.TryGetValue("name", out object n) ? n as string : null, Workshop = d.TryGetValue("workshop", out object w) && ulong.TryParse(w as string, out ulong u) ? u : 0, Stamp = d.TryGetValue("stamp", out object s) ? (uint)Kit.Num(s) : 0 }).ToList();
        static Dictionary<string, object> ReadFile(string f) => File.Exists(f) ? Store.ReadFile(f) : null;
        // Called when a colony starts or was loaded: what is different since it was last played?
        public static void Arrived()
        {
            try
            {
                string id = Memory.Colony;
                if (id == null)
                    return;
                Dictionary<string, object> old = null;
                try
                {
                    old = ReadFile(ColonyFile(id));
                }
                catch (Exception e)
                {
                    Note.Warn("[Colony Link] this colony's mod list could not be read and is written new: " + e.Message);
                }

                List<Entry> now = Running(), was = old == null ? null : Entries(old["mods"]);
                // Before there was a list, the save itself names its mods.
                if (was == null && Find.TickManager.TicksGame > 2500 && ScribeMetaHeaderUtility.loadedModIdsList is List<string> ids)
                    was = ids.Select((x, i) => new Entry { Id = x, Name = ScribeMetaHeaderUtility.loadedModNamesList is List<string> n && i < n.Count ? n[i] : x }).ToList();
                var history = old != null && old.TryGetValue("history", out object h) && h is List<object> hl ? hl : new List<object>();
                string change = was == null ? null : Change(was, now);
                if (change != null)
                {
                    history.Add(new Row { ["day"] = DateTime.Now.ToString("yyyy-MM-dd"), ["tick"] = Find.TickManager.TicksGame, ["what"] = change });
                    if (history.Count > 40)
                        history.RemoveRange(0, history.Count - 40);
                    Lookout.Happened("mods", 9, false, "The mods are different from the last time this colony was played. " + change);
                }

                Store.WriteFile(ColonyFile(id), new Row { ["colony"] = Faction.OfPlayer.Name, ["played"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm"), ["game"] = VersionControl.CurrentVersionString, ["mods"] = Rows(now), ["history"] = history });
            }
            catch (Exception e)
            {
                Note.Once("[Colony Link] " + e, 9911830);
            }
        }

        public static string Change(List<Entry> was, List<Entry> now)
        {
            var a = was.ByKey(e => Bare(e.Id));
            var b = now.ByKey(e => Bare(e.Id));
            var s = new List<string>();
            void Say(string what, IEnumerable<string> l)
            {
                var x = l.ToList();
                if (x.Count > 0)
                    s.Add(what + ": " + string.Join(", ", x.Take(15)) + (x.Count > 15 ? " and " + (x.Count - 15) + " more" : "") + ".");
            }

            Say("Missing now", was.Where(e => !b.ContainsKey(Bare(e.Id))).Select(e => e.Name ?? e.Id));
            Say("New", now.Where(e => !a.ContainsKey(Bare(e.Id))).Select(e => e.Name ?? e.Id));
            Say("Updated", now.Where(e => Bare(e.Id) != "sam.colonylink" && e.Stamp > 0 && a.TryGetValue(Bare(e.Id), out Entry o) && o.Stamp > 0 && e.Stamp != o.Stamp).Select(e => e.Name ?? e.Id));
            if (s.Count == 0 && !was.Select(e => Bare(e.Id)).SequenceEqual(now.Select(e => Bare(e.Id))))
                s.Add("The load order changed.");
            return s.Count == 0 ? null : string.Join(" ", s);
        }

        static Dictionary<string, Entry> ByKey(this IEnumerable<Entry> l, Func<Entry, string> key)
        {
            var d = new Dictionary<string, Entry>();
            foreach (Entry e in l)
                d[key(e)] = e;
            return d;
        }

        public static List<Entry> OfSave(string name)
        {
            FileInfo f = GenFilePaths.AllSavedGameFiles.FirstOrDefault(x => Path.GetFileNameWithoutExtension(x.Name).Equals(name, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException("no saved game " + name);
            return OfSave(f) ?? throw new InvalidOperationException("that save does not say which mods it used");
        }

        // Only the first lines of a save are read; the rest can be very big.
        static List<Entry> OfSave(FileInfo f)
        {
            using var input = new StreamReader(f.FullName);
            using var x = new XmlTextReader(input);
            if (!ScribeMetaHeaderUtility.ReadToMetaElement(x))
                return null;
            List<string> ids = new List<string>(), names = new List<string>(), into = null;
            while (x.Read())
            {
                if (x.NodeType == XmlNodeType.EndElement && x.Name == "meta")
                    break;
                if (x.NodeType == XmlNodeType.Element && x.Name != "li")
                    into = x.Name == "modIds" ? ids : x.Name == "modNames" ? names : null;
                else if (x.NodeType == XmlNodeType.Text && into != null)
                    into.Add(x.Value);
            }

            return ids.Count == 0 ? null : ids.Select((id, i) => new Entry { Id = id, Name = i < names.Count ? names[i] : id }).ToList();
        }

        // Saved games that would miss one of these mods.
        public static List<string> SavesUsing(ICollection<string> bare)
        {
            var hit = new List<string>();
            foreach (FileInfo f in GenFilePaths.AllSavedGameFiles.OrderByDescending(f => f.LastWriteTime).Take(30))
                try
                {
                    if (OfSave(f)?.Any(e => bare.Contains(Bare(e.Id))) == true)
                        hit.Add(Path.GetFileNameWithoutExtension(f.Name));
                }
                catch (Exception e)
                {
                    Note.Once("[Colony Link] " + f.Name + ": " + e.Message, f.Name.GetHashCode());
                }

            return hit;
        }

        public static List<Entry> Named(string from)
        {
            if (from.StartsWith("save:"))
                return OfSave(from.Substring(5));
            if (from.StartsWith("colony:"))
                return Entries((Colonies().FirstOrDefault(c => ((string)c.data["colony"]).Equals(from.Substring(7), StringComparison.OrdinalIgnoreCase) || c.id == from.Substring(7)).data ?? throw new ArgumentException("no colony " + from.Substring(7) + "; see mod-lists"))["mods"]);
            if (!GenText.IsValidFilename(from))
                throw new ArgumentException("that name cannot be used");
            return Entries((ReadFile(ListFile(from)) ?? throw new ArgumentException("no list " + from + "; see mod-lists"))["mods"]);
        }

        static IEnumerable<(string id, Dictionary<string, object> data)> Colonies() => Files("colonies", "*.mods.json").Select(f => (f.Name.Replace(".mods.json", ""), Kit.Try(() => ReadFile(f.FullName)) as Dictionary<string, object>)).Where(x => x.Item2 != null && x.Item2.ContainsKey("mods"));
        static IEnumerable<FileInfo> Files(string dir, string what) => Directory.Exists(Dir(dir)) ? new DirectoryInfo(Dir(dir)).EnumerateFiles(what).OrderByDescending(f => f.LastWriteTime).ToList() : Enumerable.Empty<FileInfo>();
        public static void Keep(string name, string note, List<Entry> mods) => Store.WriteFile(ListFile(name), new Row { ["name"] = name, ["note"] = note, ["day"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm"), ["mods"] = Rows(mods) });
        // The list before every change, the last ten of them.
        public static string Backup(List<Entry> mods)
        {
            string name = "before " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss");
            Keep(name, "kept by itself before a change", mods);
            foreach (FileInfo f in Files("modlists", "before *.json").Skip(10))
                f.Delete();
            return name;
        }

        [Command("mod-lists", "mod lists you can go back to: of each colony with what changed over time, lists kept by name, and the list before each change {colony?: name, shows its mods and history, list?: a name, shows its mods}", "Read", Menu = true)]
        public static object Lists(Args a)
        {
            string c = Text(a, "colony"), n = Text(a, "list");
            if (c != null)
            {
                var hit = Colonies().FirstOrDefault(x => ((string)x.data["colony"]).Equals(c, StringComparison.OrdinalIgnoreCase) || x.id == c);
                if (hit.data == null)
                    throw new ArgumentException("no colony " + c);
                return new Row { ["colony"] = hit.data["colony"], ["played"] = hit.data["played"], ["mods"] = Entries(hit.data["mods"]).Select(e => (object)(e.Name + " (" + e.Id + ")")).ToList(), ["history"] = hit.data["history"] };
            }

            if (n != null)
                return Named(n).Select(e => (object)(e.Name + " (" + e.Id + ")")).ToList();
            return new Row
            {
                ["colonies"] = Colonies().Select(x => (object)new Row { ["colony"] = x.data["colony"], ["id"] = x.id, ["played"] = x.data["played"], ["mods"] = Entries(x.data["mods"]).Count, ["changes"] = ((List<object>)x.data["history"]).Count }).ToList(),
                ["lists"] = Files("modlists", "*.json").Select(f => Kit.Try(() => ReadFile(f.FullName)) as Dictionary<string, object>).Where(d => d != null).Select(d => (object)new Row { ["name"] = d["name"], ["note"] = d.TryGetValue("note", out object t) ? t : null, ["day"] = d["day"], ["mods"] = Entries(d["mods"]).Count }).ToList(),
                ["use"] = "mod-set {from: a list name, \"colony:<name>\" or \"save:<name>\"}"
            };
        }

        [Command("mod-list-save", "keep the mods that run now, or a planned list, under a name {name, note?: what it is for, mods?: package ids in order}", "Act", Menu = true, Always = true)]
        public static object SaveList(Args a)
        {
            string name = Text(a, "name") ?? throw new ArgumentException("missing name");
            if (!GenText.IsValidFilename(name) || name.StartsWith("before ") || name.Contains(":") || name.Length > 60)
                throw new ArgumentException("that name cannot be used");
            var l = Has(a, "mods") ? Items(a["mods"]).Select(x => ModCommands.Find(x.ToString())).Select(m => new Entry { Id = m.PackageId, Name = m.Name, Workshop = WorkshopId(m) }).ToList() : Running();
            Keep(name, Text(a, "note"), l);
            return new Row { ["kept"] = name, ["mods"] = l.Count };
        }

        [Command("save-mods", "does the running mod list fit a saved game? What it used that is missing, off or new {name: from saves}. Look before loading an important colony", "Read", Menu = true)]
        public static object SaveMods(Args a)
        {
            string name = Text(a, "name") ?? throw new ArgumentException("missing name");
            List<Entry> was = OfSave(name), now = Running();
            var have = new HashSet<string>(now.Select(e => Bare(e.Id)));
            var used = new HashSet<string>(was.Select(e => Bare(e.Id)));
            var gone = was.Where(e => !have.Contains(Bare(e.Id))).ToList();
            string change = Change(was, now);
            return new Row
            {
                ["save"] = name,
                ["same"] = change == null,
                ["change"] = change,
                ["off"] = gone.Where(e => ModCommands.Installed(e.Id) != null).Select(e => (object)(e.Name + " (" + e.Id + ")")).ToList() is List<object> o && o.Count > 0 ? o : null,
                ["notInstalled"] = gone.Where(e => ModCommands.Installed(e.Id) == null).Select(e => (object)(e.Name + " (" + e.Id + ")")).ToList() is List<object> g && g.Count > 0 ? g : null,
                ["advice"] = gone.Count > 0 ? "Do not load and save it like this: what the missing mods added would be lost for good. mod-set {from:\"save:" + name + "\"} puts its list back." : change != null ? "Extra mods are usually fine; a changed order rarely matters." : null
            };
        }
    }
}
