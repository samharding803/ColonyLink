using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RimWorld;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    // Pausing, saving and loading.
    public static class SaveCommands
    {
        [Command("hold", "pause the game and show the player why, before a risky change {reason}", "Act")]
        public static object Hold(IDictionary<string, object> args)
        {
            CurrentMap();
            string reason = Text(args, "reason") ?? throw new ArgumentException("missing reason");
            if (reason.Length > 120)
                throw new ArgumentException("reason can have at most 120 letters");
            Pause(reason);
            return new Dictionary<string, object>
            {
                ["paused"] = Find.TickManager.Paused
            };
        }

        internal static void Pause(string reason)
        {
            Find.TickManager.Pause();
            Messages.Message("The assistant paused the game: " + reason, MessageTypeDefOf.NeutralEvent, false);
        }

        [Command("saves", "saved games, newest first; works from the main menu", "Read", Menu = true)]
        public static object Saves(IDictionary<string, object> args) => Files().Select(f => (object)new Dictionary<string, object> { ["name"] = Path.GetFileNameWithoutExtension(f.Name), ["saved"] = f.LastWriteTime.ToString("yyyy-MM-dd HH:mm") }).ToList();
        // Main menu only: loading over a running game would undo what happened in it.
        [Command("load-game", "load a saved game from the main menu; it is paused when it is ready {name: from saves, or 'newest'}", "Act", Menu = true)]
        public static object LoadGame(IDictionary<string, object> args)
        {
            if (Current.ProgramState != ProgramState.Entry)
                throw new InvalidOperationException("this only works from the main menu");
            string name = Text(args, "name") ?? throw new ArgumentException("missing name");
            FileInfo file = name == "newest" ? Files().FirstOrDefault() : Files().FirstOrDefault(f => Path.GetFileNameWithoutExtension(f.Name) == name);
            if (file == null)
                throw new ArgumentException("no saved game " + name);
            name = Path.GetFileNameWithoutExtension(file.Name);
            Load(name, true);
            return new Dictionary<string, object>
            {
                ["loading"] = name,
                ["note"] = "the game is paused once it is loaded"
            };
        }

        [Command("save", "save the game {name?: not used in commitment mode, overwrite?: true to replace a save of that name}", "Act")]
        public static object Save(IDictionary<string, object> args)
        {
            CurrentMap();
            if (Find.WindowStack.WindowsPreventSave)
                throw new InvalidOperationException("an open window does not allow saving now");
            GameInfo info = Find.GameInfo;
            string name = info.permadeathMode ? info.permadeathModeUniqueName : Text(args, "name") ?? throw new ArgumentException("missing name");
            if (!GenText.IsValidFilename(name))
                throw new ArgumentException("that name cannot be used for a file");
            if (!info.permadeathMode && Bool(args, "overwrite") != true && Files().Any(f => string.Equals(Path.GetFileNameWithoutExtension(f.Name), name, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("a save with that name exists; add overwrite:true to replace it");
            Practice.Check(name);
            SaveAs(name);
            return new Dictionary<string, object>
            {
                ["saved"] = name
            };
        }

        [Command("save-delete", "delete saved games the player asked to get rid of {names: [from saves]}; the player gets a window, can untick any of them and has to click yes; they go to the Recycle Bin; saves in commitment mode are refused", "Act", Menu = true)]
        public static object Delete(IDictionary<string, object> args)
        {
            List<string> names = (Has(args, "names") ? Items(args["names"]).Select(o => o?.ToString()) : new[] { Text(args, "name") ?? throw new ArgumentException("missing names") }).Distinct().ToList();
            if (names.Count == 0 || names.Count > 100)
                throw new ArgumentException("give 1-100 names");
            List<FileInfo> all = Files();
            var chosen = names.Select(n => (file: all.FirstOrDefault(f => Path.GetFileNameWithoutExtension(f.Name) == n) ?? throw new ArgumentException("no saved game " + n + "; see saves"), name: n)).ToList();
            foreach (var (file, name) in chosen)
                if (Committed(file.FullName) != false)
                    throw new InvalidOperationException(name + " is a commitment mode save, or could not be read, so it stays; the player can delete it in the game's own load window");
            var picks = chosen.Select(c => new Consent.Pick { Label = c.name + "  (" + c.file.LastWriteTime.ToString("yyyy-MM-dd HH:mm") + ", " + (c.file.Length / 1048576f).ToString("0.#") + " MB)" }).ToList();
            var deleted = new List<object>();
            var failed = new List<object>();
            return Consent.Ask("Delete saved games?", "The assistant wants to delete these saved games. Untick any you want to keep.\n\nThey go to the Windows Recycle Bin, where you can get them back until it is emptied. A file too big for it is deleted for good.", () =>
            {
                for (int i = 0; i < chosen.Count; i++)
                    if (picks[i].On)
                        try
                        {
                            RecycleBin.Move(chosen[i].file.FullName);
                            deleted.Add(chosen[i].name);
                        }
                        catch (Exception e)
                        {
                            failed.Add(chosen[i].name + ": " + e.Message);
                        }

                Chat.Tell("Deleted " + deleted.Count + " saved games." + (failed.Count == 0 ? "" : " Not deleted: " + string.Join("; ", failed)));
            }, () => new Dictionary<string, object>
            {
                ["deleted"] = deleted,
                ["keptByPlayer"] = chosen.Where((c, i) => !picks[i].On).Select(c => (object)c.name).ToList(),
                ["failed"] = failed.Count == 0 ? null : failed
            }, picks);
        }

        /// <summary>Whether a save is in commitment mode, from its first part only. Null when it is not laid out as expected.</summary>
        internal static bool? Committed(string file)
        {
            try
            {
                using var x = System.Xml.XmlReader.Create(file, new System.Xml.XmlReaderSettings { CheckCharacters = false });
                if (!x.ReadToFollowing("game") || !x.ReadToDescendant("info"))
                    return null;
                using var info = x.ReadSubtree();
                return info.ReadToFollowing("permadeathMode") && info.ReadElementContentAsString().Trim().Equals("True", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception e) when (e is System.Xml.XmlException || e is IOException || e is UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>Loads a save, which is paused once it is open.</summary>
        internal static void Load(string name, bool checkVersion)
        {
            // With someone selected, the game could still draw their buttons while the old map is being taken apart.
            if (Current.ProgramState == ProgramState.Playing)
                Find.Selector.ClearSelection();
            Link.PauseWhenLoaded = true;
            if (checkVersion)
                GameDataSaveLoader.CheckVersionAndLoadGame(name);
            else
                GameDataSaveLoader.LoadGame(name);
        }

        internal static void SaveAs(string name)
        {
            DropDeadJobs();
            GameDataSaveLoader.SaveGame(name);
        }

        // Cancel a building while the game is paused and its builder still holds the job. Saved like that, the job points at nothing and fails on loading.
        static void DropDeadJobs()
        {
            foreach (Map m in Find.Maps)
                foreach (Pawn p in m.mapPawns.AllPawnsSpawned.ToList())
                    if (p.CurJob?.targetA.Thing is Thing t && t.Destroyed && (t is Frame || t is Blueprint))
                        p.jobs.EndCurrentJob(Verse.AI.JobCondition.Incompletable);
        }

        static List<FileInfo> Files() => GenFilePaths.AllSavedGameFiles.OrderByDescending(f => f.LastWriteTime).ToList();
    }
}
