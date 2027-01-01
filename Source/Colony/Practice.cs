using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using RimWorld;
using UnityEngine;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // An exact copy of a colony to try things on. The colony's own save is only read here, never written.
    // A copy is known by the end of its planet's name, which stays with it in every save made from it.
    public static class Practice
    {
        const string Mark = " (practice)", Start = "Practice - ", Tail = "-practice";
        public static bool On => Current.ProgramState == ProgramState.Playing && Find.World?.info?.name?.EndsWith(Mark, StringComparison.Ordinal) == true;
        public static string Id(string id) => On ? id + Tail : id;
        static string Notes(string id, string what) => Store.PathOf(id, what);
        static string PathOf(string save) => GenFilePaths.FilePathForSavedGame(save);

        static string load;
        static int loadAt;

        static void LoadSoon(string save)
        {
            load = save;
            loadAt = Time.frameCount + 45;
        }

        static readonly System.Reflection.FieldInfo since = typeof(Autosaver).GetField("ticksSinceSave", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        public static void Check()
        {
            // The autosaves belong to real colonies, so a practice copy makes none.
            if (On)
                since?.SetValue(Find.Autosaver, 0);
            Waiting();
        }

        public static void EveryFrame()
        {
            if (load == null || Time.frameCount < loadAt || LongEventHandler.AnyEventNowOrWaiting)
                return;
            string name = load;
            load = null;
            SaveCommands.Load(name, Current.ProgramState != ProgramState.Playing);
        }

        // The save's text with commitment mode off and the planet marked. Anything unexpected stops it, so a wrong copy is never loaded.
        public static string Turn(string s, out string id)
        {
            int game = s.IndexOf("<game>", StringComparison.Ordinal);
            int from = game < 0 ? -1 : s.IndexOf("<info>", game, StringComparison.Ordinal), to = from < 0 ? -1 : s.IndexOf("</info>", from, StringComparison.Ordinal);
            if (to < 0)
                throw new InvalidOperationException("this save is not laid out as expected, so no copy was made");
            string info = s.Substring(from, to - from);
            info = Regex.Replace(info, @"<permadeathMode>[^<]*</permadeathMode>", "<permadeathMode>False</permadeathMode>");
            info = Regex.Replace(info, @"<permadeathModeUniqueName>[^<]*</permadeathModeUniqueName>\s*", "");
            Match w = new Regex(@"<world>\s*<info>\s*<name>([^<]*)</name>").Match(s, to);
            int end = w.Success ? s.IndexOf("</info>", w.Index, StringComparison.Ordinal) : -1;
            if (end < 0)
                throw new InvalidOperationException("the planet was not found in this save, so no copy was made");
            string planet = s.Substring(w.Index, end - w.Index);
            Match v = Regex.Match(planet, @"<persistentRandomValue>(-?\d+)</persistentRandomValue>");
            id = ((uint)(v.Success ? int.Parse(v.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0)).ToString("x8");
            if (w.Groups[1].Value.EndsWith(Mark))
                throw new InvalidOperationException("that save is a practice copy already");
            int at = w.Groups[1].Index + w.Groups[1].Length;
            return new StringBuilder(s.Length + 64).Append(s, 0, from).Append(info).Append(s, to, at - to).Append(Mark).Append(s, at, s.Length - at).ToString();
        }

        // True when the file is a copy made here: marked, and not in commitment mode.
        public static bool IsCopy(string s)
        {
            int game = s.IndexOf("<game>", StringComparison.Ordinal);
            int from = game < 0 ? -1 : s.IndexOf("<info>", game, StringComparison.Ordinal), to = from < 0 ? -1 : s.IndexOf("</info>", from, StringComparison.Ordinal);
            if (to < 0)
                return false;
            string info = s.Substring(from, to - from);
            return !info.Contains("<permadeathMode>True") && !info.Contains("<permadeathModeUniqueName>") && new Regex(@"<world>\s*<info>\s*<name>[^<]*" + Regex.Escape(Mark) + "</name>").IsMatch(s, to);
        }

        static string Make(string home)
        {
            string from = PathOf(home), name = Start + home, to = PathOf(name);
            if (Path.GetFullPath(from).Equals(Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("the copy needs another name");
            if (System.IO.File.Exists(to) && !IsCopy(System.IO.File.ReadAllText(to)))
                throw new InvalidOperationException("a save named \"" + name + "\" exists that is not a practice copy; rename it first");
            string text = Turn(System.IO.File.ReadAllText(from), out string id);
            if (!IsCopy(text))
                throw new InvalidOperationException("the copy did not pass its check, so it was not made");
            System.IO.File.WriteAllText(to + ".new", text, new UTF8Encoding(false));
            System.IO.File.Move(to + ".new", to, true);
            Directory.CreateDirectory(Path.GetDirectoryName(Notes(id, "")));
            // All that is kept about the colony goes along: notes, orders, plans, stations and so on.
            foreach (string f in Directory.GetFiles(Path.GetDirectoryName(Notes(id, "")), id + ".*json"))
                System.IO.File.Copy(f, Notes(id + Tail, Path.GetFileName(f).Substring(id.Length)), true);
            System.IO.File.WriteAllText(Notes(id + Tail, ".home.txt"), home);
            return name;
        }

        static string HomeSave()
        {
            string f = Notes(Memory.Colony, ".home.txt");
            string home = System.IO.File.Exists(f) ? System.IO.File.ReadAllText(f).Trim() : null;
            return home != null && System.IO.File.Exists(PathOf(home)) ? home : throw new InvalidOperationException("the colony's own save was not found; the player can load it from the main menu");
        }

        // Saves the running colony and tells under which name.
        static string SaveNow()
        {
            GameInfo info = Find.GameInfo;
            string name = info.permadeathMode ? info.permadeathModeUniqueName : "Before practice - " + GenFile.SanitizedFileName(Faction.OfPlayer.Name);
            DateTime start = DateTime.UtcNow.AddSeconds(-2);
            SaveCommands.SaveAs(name);
            if (!System.IO.File.Exists(PathOf(name)) || System.IO.File.GetLastWriteTimeUtc(PathOf(name)) < start)
                throw new InvalidOperationException("the colony could not be saved, so nothing else was done");
            return name;
        }

        // Used by save: a practice copy may only write practice saves, and not over the untouched copy.
        public static void Check(string name)
        {
            if (!On)
                return;
            if (!name.StartsWith(Start, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("this is a practice copy, so its saves must start with \"" + Start + "\"");
            string f = Notes(Memory.Colony, ".home.txt");
            if (System.IO.File.Exists(f) && name.Equals(Start + System.IO.File.ReadAllText(f).Trim(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("that name is the untouched copy; add a word to it");
        }

        [Command("practice", "make an exact copy of the colony and open it, to try a raid or a plan without risk {name?: a save, at the main menu only; again?: true starts the open copy over, from where practice-keep was used if it was, fresh?: with again, true starts from the untouched copy}. The player clicks yes first. The running colony is saved before, and practice-end goes back to it", "Act", Menu = true)]
        public static object Begin(Args a)
        {
            bool playing = Current.ProgramState == ProgramState.Playing;
            if (On)
            {
                if (Bool(a, "again") != true)
                    throw new InvalidOperationException("this is a practice copy already; again:true starts it over, practice-end goes back");
                string home = HomeSave(), copy = Start + home, kept = Kept(home);
                if (Bool(a, "fresh") != true && System.IO.File.Exists(PathOf(kept)) && System.IO.File.GetLastWriteTimeUtc(PathOf(kept)) > System.IO.File.GetLastWriteTimeUtc(PathOf(copy)) && IsCopy(System.IO.File.ReadAllText(PathOf(kept))))
                    copy = kept;
                if (!System.IO.File.Exists(PathOf(copy)))
                    throw new InvalidOperationException("the untouched copy is gone; go back with practice-end and make a new one");
                LoadSoon(copy);
                return new Row { ["loading"] = copy };
            }

            string name = Text(a, "name");
            if (playing && name != null)
                throw new ArgumentException("name is for the main menu; here the running colony is copied");
            if (!playing && Current.ProgramState != ProgramState.Entry)
                throw new InvalidOperationException("wait until the game is ready");
            if (playing && (Find.WindowStack.WindowsPreventSave || GameDataSaveLoader.SavingIsTemporarilyDisabled))
                throw new InvalidOperationException("the game cannot be saved at this moment");
            if (!playing)
            {
                if (name == null)
                    throw new ArgumentException("missing name; see saves");
                name = Path.GetFileNameWithoutExtension((GenFilePaths.AllSavedGameFiles.FirstOrDefault(f => Path.GetFileNameWithoutExtension(f.Name).Equals(name, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException("no saved game " + name)).Name);
            }

            string made = null;
            return Consent.Ask("Open a practice copy?", (playing ? "Your colony is saved now, as it always is" + (Find.GameInfo.permadeathMode ? "" : " (as \"Before practice\")") + ". Then" : "\"" + name + "\" is only read, not changed.") + " an exact copy of it opens: the same map, people, animals, items and wealth.\n\nThe copy is not in commitment mode and has its own save, \"" + Start + "...\". It makes no autosaves. Nothing that happens there reaches your real colony.\n\nTo go back, ask the assistant, or go to the main menu and load your colony.", () =>
            {
                made = Make(playing ? SaveNow() : name);
                LoadSoon(made);
            }, () => new Row { ["loading"] = made, ["note"] = "the copy is paused once it is loaded; status shows practice:true. practice-raid makes a raid there, practice-end goes back" });
        }

        static string Kept(string home) => Start + home + " (kept)";

        [Command("practice-keep", "practice copy only: keep it as it is now, with everything built and everyone where they are, so that practice again:true starts from here each time", "Act")]
        public static object Keep(Args a)
        {
            if (!On)
                throw new InvalidOperationException("this is not a practice copy");
            if (Find.WindowStack.WindowsPreventSave || GameDataSaveLoader.SavingIsTemporarilyDisabled)
                throw new InvalidOperationException("the game cannot be saved at this moment");
            string name = Kept(HomeSave());
            DateTime start = DateTime.UtcNow.AddSeconds(-2);
            SaveCommands.SaveAs(name);
            if (!System.IO.File.Exists(PathOf(name)) || System.IO.File.GetLastWriteTimeUtc(PathOf(name)) < start)
                throw new InvalidOperationException("the copy could not be saved");
            bool danger = Find.CurrentMap?.dangerWatcher.DangerRating == StoryDanger.High;
            return new Row { ["kept"] = name, ["warning"] = danger ? "enemies are on the map and were kept too" : null };
        }

        [Command("practice-end", "leave the practice copy and open the real colony again, paused {confirm: true}; what happened in the copy is thrown away", "Act")]
        public static object End(Args a)
        {
            if (!On)
                throw new InvalidOperationException("this is not a practice copy");
            if (Bool(a, "confirm") != true)
                throw new ArgumentException("add confirm:true if the player wants to go back");
            string home = HomeSave();
            LoadSoon(home);
            return new Row { ["loading"] = home };
        }

        [Command("practice-raid", "practice copy only: send a threat {name?: default RaidEnemy, or Infestation, ManhunterPack, MechCluster and others of that kind, times?: size against what the colony would get now, 0.25 to 5, default 1, faction?, strategy?: such as ImmediateAttack, ImmediateAttackSappers, Siege, arrive?: such as EdgeWalkIn, CenterDrop, EdgeDrop, stations?: name of battle stations, sends everyone there first and the raid comes once all are in place}", "Act")]
        public static object Raid(Args a)
        {
            if (!On)
                throw new InvalidOperationException("only in a practice copy; make one with practice");
            Map m = CurrentMap();
            var def = Kit.Def<IncidentDef>(Text(a, "name") ?? "RaidEnemy", "event");
            if (def.category != IncidentCategoryDefOf.ThreatBig && def.category != IncidentCategoryDefOf.ThreatSmall)
                throw new ArgumentException(def.defName + " is not a threat; there are: " + string.Join(" ", DefDatabase<IncidentDef>.AllDefsListForReading.Where(d => (d.category == IncidentCategoryDefOf.ThreatBig || d.category == IncidentCategoryDefOf.ThreatSmall) && d.TargetAllowed(m)).Select(d => d.defName)));
            double times = Has(a, "times") ? Kit.Num(a["times"]) : 1;
            if (!(times >= 0.25 && times <= 5))
                throw new ArgumentException("times is 0.25 to 5");
            IncidentParms p = StorytellerUtility.DefaultParmsNow(IncidentCategoryDefOf.ThreatBig, m);
            int normal = (int)p.points;
            p.forced = true;
            p.points = Mathf.Clamp(p.points * (float)times, 35f, 20000f);
            if (Has(a, "faction"))
                p.faction = TestTools.FactionNamed(Text(a, "faction"));
            if (Has(a, "strategy"))
                p.raidStrategy = Kit.Def<RaidStrategyDef>(Text(a, "strategy"), "strategy");
            if (Has(a, "arrive"))
                p.raidArrivalMode = Kit.Def<PawnsArrivalModeDef>(Text(a, "arrive"), "way to arrive");
            if (Text(a, "stations") is string stations)
            {
                object went = Stations.Go(new Row { ["name"] = stations });
                waiting = (Current.Game, m, def, p, stations, Find.TickManager.TicksGame + 7500);
                return new Row { ["waiting"] = "the raid comes once everyone is in place, at the latest after 3 hours; let the game run", ["stations"] = went, ["points"] = (int)p.points, ["normalNow"] = normal };
            }

            if (!def.Worker.TryExecute(p))
                throw new InvalidOperationException("the game could not make this happen; try without strategy, arrive or faction, or a bigger size");
            return new Row { ["sent"] = def.defName, ["points"] = (int)p.points, ["normalNow"] = normal, ["faction"] = p.faction?.Name, ["strategy"] = p.raidStrategy?.defName, ["arrive"] = p.raidArrivalMode?.defName };
        }

        static (Game game, Map map, IncidentDef def, IncidentParms parms, string stations, int last)? waiting;

        // A raid that was asked for waits until the battle stations are manned.
        static void Waiting()
        {
            if (waiting == null)
                return;
            var w = waiting.Value;
            if (!On || Current.Game != w.game || Find.CurrentMap != w.map)
            {
                waiting = Current.Game == w.game ? waiting : null;
                return;
            }

            bool late = Find.TickManager.TicksGame >= w.last;
            if (!Stations.Called)
            {
                waiting = null;
                Messages.Message("The practice raid was called off, as everyone stood down.", MessageTypeDefOf.NeutralEvent, false);
                return;
            }

            if (!late && Stations.Late(w.stations).Count > 0)
                return;
            waiting = null;
            if (!w.def.Worker.TryExecute(w.parms))
                Messages.Message("The game could not make the practice raid. Try another kind or size.", MessageTypeDefOf.RejectInput, false);
        }

        // So nobody takes the copy for the real colony.
        public static void Sign()
        {
            if (!On || Event.current.type != EventType.Repaint)
                return;
            var r = new Rect(UI.screenWidth / 2f - 110f, HelperBar.UnderPortraits(), 220f, 26f);
            Verse.Text.Font = GameFont.Small;
            Verse.Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.DrawBoxSolid(r, new Color(0.1f, 0.35f, 0.5f, 0.85f));
            Widgets.Label(r, "PRACTICE COPY");
            Verse.Text.Anchor = TextAnchor.UpperLeft;
        }
    }
}
