using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // Letters and messages that came in since the assistant last looked.
    public static class Events
    {
        static readonly HashSet<object> seen = new HashSet<object>();
        static Game game;
        public static int Threats, Deaths;
        public static string LastThreat, LastDeath;
        static int threatLetters = -1;
        public static int LastLetter => Find.LetterStack.LettersListForReading.Select(l => l.ID).DefaultIfEmpty(0).Max();

        static readonly List<string> newDeaths = new List<string>();
        static readonly List<(int tick, string text)> dead = new List<(int, string)>();
        static List<IArchivable> All => Find.Archive.ArchivablesListForReading;

        public static void Watch()
        {
            if (Current.ProgramState != ProgramState.Playing)
            {
                if (game != null)
                    Leave();
                return;
            }

            if (game != Current.Game)
            {
                game = Current.Game;
                seen.Clear();
                newDeaths.Clear();
                dead.Clear();
                foreach (IArchivable x in All)
                    seen.Add(x);
                threatLetters = -1;
            }

            int n = 0;
            List<Letter> letters = Find.LetterStack.LettersListForReading;
            for (int i = 0; i < letters.Count; i++)
                if (letters[i].ID > n && Danger(letters[i]))
                    n = letters[i].ID;
            if (threatLetters >= 0 && n > threatLetters)
            {
                Threats++;
                LastThreat = Kit.Clean(Find.LetterStack.LettersListForReading.First(l => l.ID == n).Label);
            }

            threatLetters = Math.Max(n, threatLetters);
        }

        // Lets go of everything from a game that was closed, or its whole map would stay in memory.
        static void Leave()
        {
            game = null;
            seen.Clear();
            newDeaths.Clear();
            dead.Clear();
            ChangeCommands.Forget();
            Clock.Forget();
            Labels.Leave();
            Screens.Leave();
            Memory.Leave();
            Undo.Leave();
        }

        // Runs after the game has killed a pawn. Deaths out of sight are not reported.
        public static void OnKill(Pawn __instance)
        {
            try
            {
                Pawn p = __instance;
                if (Current.ProgramState != ProgramState.Playing || !p.Dead || dead.Count > 0 && dead[dead.Count - 1].text.EndsWith(p.ThingID))
                    return;
                bool mine = p.Faction == Faction.OfPlayer || p.IsPrisonerOfColony;
                if (!mine && (!p.RaceProps.Humanlike || p.Corpse == null || !Kit.Seen(p.Corpse)))
                    return;
                string who = p.LabelShort + (mine ? p.RaceProps.Humanlike ? "" : " (your " + p.kindDef.label + ")" : " (" + (p.Faction?.Name ?? "no faction") + ")");
                dead.Add((Find.TickManager.TicksGame, who + " died " + p.ThingID));
                if (dead.Count > 200)
                    dead.RemoveRange(0, 100);
                newDeaths.Add(who + " died");
                if (mine && p.RaceProps.Humanlike)
                {
                    Deaths++;
                    LastDeath = p.LabelShort;
                    Memory.Log(p.LabelShort + (p.IsPrisonerOfColony ? ", a prisoner," : "") + " died" + (p.health.hediffSet.GetFirstHediffOfDef(HediffDefOf.BloodLoss)?.Severity >= 0.95f ? " of blood loss" : "") + ".");
                }
            }
            catch (Exception e)
            {
                Note.Once("[Colony Link] " + e, 9911824);
            }
        }

        [Command("deaths", "who died lately, as far as you could see {last?: default 20}", "Read")]
        public static object DeathList(Args a) => dead.Skip(Math.Max(0, dead.Count - Mathf.Clamp(Int(a, "last", 20), 1, 200))).Select(d => (object)(d.text + ", " + Kit.Clock(Find.TickManager.TicksGame - d.tick) + " ago")).ToList();
        public static bool Danger(Letter l) => l.def == LetterDefOf.ThreatBig || l.def == LetterDefOf.ThreatSmall;
        public static object News()
        {
            if (Current.ProgramState != ProgramState.Playing || game != Current.Game)
                return null;
            var fresh = All.Where(x => !seen.Contains(x)).ToList();
            var died = newDeaths.Skip(Math.Max(0, newDeaths.Count - 8)).Select(x => (object)x).ToList();
            newDeaths.Clear();
            if (fresh.Count == 0)
                return died.Count == 0 ? null : died;
            foreach (IArchivable x in fresh)
                seen.Add(x);
            if (seen.Count > 2 * All.Count + 50)
                seen.IntersectWith(All); // the game drops old letters; so do we
            var show = fresh.Where(x => !(x is Message m && m.def == MessageTypeDefOf.SilentInput)).ToList();
            return show.Count + died.Count == 0 ? null : show.Skip(Math.Max(0, show.Count - 12)).Select(x => (object)(x is Letter l ? "letter " + l.ID + ": " + Kit.Clean(l.Label) : Kit.Clean(x.ArchivedLabel))).Concat(died).ToList();
        }

        [Command("events", "recent letters and messages, newest last {last?: default 15, find?, full?: with the text}", "Read")]
        public static object Recent(Args a)
        {
            string find = Text(a, "find");
            bool full = Bool(a, "full") ?? false;
            int now = Find.TickManager.TicksGame;
            var l = All.Where(x => Kit.Match(find, x.ArchivedLabel, find == null ? null : x.ArchivedTooltip)).ToList();
            return l.Skip(Math.Max(0, l.Count - Mathf.Clamp(Int(a, "last", 15), 1, 100))).Select(x =>
            {
                var r = new Row
                {
                    ["what"] = Kit.Clean(x.ArchivedLabel),
                    ["ago"] = Kit.Clock(now - x.CreatedTicksGame)
                };
                if (x is Letter t)
                    r["letter"] = t.ID;
                if (full)
                    r["text"] = Kit.Clean(x.ArchivedTooltip);
                return (object)r;
            }).ToList();
        }

        [Command("letters", "letters waiting on the right side with their text and choices {id?}", "Read")]
        public static object Letters(Args a)
        {
            string id = Text(a, "id");
            var l = Find.LetterStack.LettersListForReading.Where(x => id == null || x.ID.ToString() == id).ToList();
            return l.Select(x =>
            {
                var r = new Row
                {
                    ["id"] = x.ID,
                    ["label"] = Kit.Clean(x.Label),
                    ["kind"] = x.def.defName
                };
                if (x is ChoiceLetter c)
                {
                    r["text"] = Kit.Clean(c.Text);
                    r["choices"] = Kit.Try(() => c.Choices.Select(o => (object)(OptionText(o) + (o.disabled ? " (off: " + o.disabledReason + ")" : ""))).ToList());
                    r["quest"] = c.quest?.id;
                }

                r["at"] = Kit.Try(() =>
                {
                    var t = x.lookTargets?.TryGetPrimaryTarget() ?? GlobalTargetInfo.Invalid;
                    return !t.IsValid ? null : t.Thing != null ? t.Thing.ThingID + " " + Kit.At(t.Thing) : t.WorldObject != null ? "world " + t.WorldObject.Label : Kit.At(t.Cell);
                });
                return (object)r;
            }).ToList();
        }

        static string OptionText(DiaOption o) => Kit.Clean((string)typeof(DiaOption).GetField("text", (System.Reflection.BindingFlags)52).GetValue(o));
        [Command("letter", "open or dismiss a letter {id, dismiss?: true}; opening shows its window, then use dialog or press", "Act")]
        public static object LetterAct(Args a)
        {
            int id = Int(a, "id");
            Letter l = Find.LetterStack.LettersListForReading.FirstOrDefault(x => x.ID == id) ?? throw new ArgumentException("no letter " + id);
            if (Bool(a, "dismiss") == true)
            {
                if (!l.CanDismissWithRightClick)
                    throw new InvalidOperationException("this letter needs an answer; open it");
                Find.LetterStack.RemoveLetter(l);
                return null;
            }

            l.OpenLetter();
            return Screens.After();
        }
    }
}
