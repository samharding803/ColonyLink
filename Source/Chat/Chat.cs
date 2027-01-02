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

    // The chat between the player and the assistant. It is not saved in the game.
    public static class Chat
    {
        public sealed class Line
        {
            public int N;
            public bool Mine;
            public string Text, With, Shown, Scope;
            public float Width, Height;
        }

        // Which assistant the player talks to; the switch in the chat window changes it.
        public static readonly string[] Assistants =
        {
            "Claude",
            "ChatGPT"
        };
        public static string With => LinkMod.Settings.chatWith == 1 ? Assistants[1] : Assistants[0];

        public static readonly List<Line> Lines = new List<Line>();
        static int read;
        public static int Unread;
        static readonly System.Diagnostics.Stopwatch heard = new System.Diagnostics.Stopwatch();
        static bool waiting; // a question was handed over and has no answer yet
        public static string State => heard.IsRunning && heard.Elapsed.TotalSeconds < 5 ? "Listening" : waiting && heard.Elapsed.TotalMinutes < 10 ? "Thinking" : ChatHelper.Alive ? "Starting" : "Not connected";

        static Line Add(bool mine, string text, string with)
        {
            var l = new Line
            {
                N = Lines.Count == 0 ? 1 : Lines[Lines.Count - 1].N + 1,
                Mine = mine,
                Scope = mine ? Snapshot.Scope : null,
                Text = text,
                With = with
            };
            Lines.Add(l);
            if (Lines.Count > 300)
                Lines.RemoveRange(0, 100);
            ChatWindow.Bottom = true;
            return l;
        }

        public static void FromPlayer(string text)
        {
            text = text.Trim();
            if (text.Length == 0)
                return;
            if (!LinkMod.Settings.chatUsed)
            {
                // Nothing goes to an assistant before the player has written something for the first time.
                LinkMod.Settings.chatUsed = true;
                LinkMod.Settings.Write();
            }

            bool alone = State == "Not connected";
            Add(true, text, With);
            if (alone && LinkMod.Settings.autoHelper)
                Tell(ChatHelper.Start());
        }

        // A line from the mod itself, not from an assistant.
        public static void Tell(string text)
        {
            if (text != null)
                Add(false, text, "Colony Link");
        }

        // A warning from the mod itself, also shown on the screen when the chat is closed.
        public static void Warn(string text, bool urgent)
        {
            Tell(text);
            if (ChatWindow.Reading)
                return;
            Unread++;
            Messages.Message(text, urgent ? MessageTypeDefOf.NegativeEvent : MessageTypeDefOf.SilentInput, false);
        }

        static Row About(Row r)
        {
            Snapshot.Stamp(r);
            r["colony"] = Memory.Colony;
            r["memory"] = Memory.AsText();
            r["now"] = Kit.Try(Snapshot.Now);
            r["people"] = Kit.Try(Snapshot.People);
            // The compact JSON writer omits empty strings. Preserve a deletion as a change.
            if (r["people"] is string people && people.Length == 0) r["emptyPeople"] = true;
            if (r["memory"] is string notes && notes.Length == 0) r["emptyMemory"] = true;
            return r;
        }

        // The chat helper gets the colony's memory and the trouble too; others only what the player wrote.
        static object Take(bool helper)
        {
            var fresh = Lines.Where(l => l.Mine && l.N > read).ToList();
            if (fresh.Count > 0 && fresh[0].Scope != Snapshot.Scope)
            {
                // Leave alerts pending. Never move an unsent order to a different map or game.
                string current = Snapshot.Scope;
                read = fresh.TakeWhile(l => l.Scope != current).Last().N;
                Tell("A queued message was skipped because the map or save changed. Ask again here.");
                return null;
            }
            var trouble = helper ? Lookout.Take(fresh.Count > 0) : null;
            if (fresh.Count == 0)
            {
                if (trouble == null)
                {
                    Row chapter = helper ? Story.Take() : null;
                    if (chapter == null)
                        return null;
                    waiting = true;
                    var story = new Row { ["to"] = With, ["messages"] = new List<object>(), ["trouble"] = null, ["colony"] = Memory.Colony, ["story"] = chapter };
                    Snapshot.Stamp(story);
                    return story;
                }

                waiting = true;
                return About(new Row { ["to"] = With, ["messages"] = new List<object>(), ["trouble"] = trouble });
            }

            string scope = fresh[0].Scope;

            // One assistant at a time: stop where the player switched.
            string with = fresh[0].With;
            // Send slash shortcuts separately. Do not turn two local reports into a paid question.
            fresh = fresh[0].Text.StartsWith("/") ? fresh.Take(1).ToList()
                : fresh.TakeWhile(l => l.With == with && l.Scope == scope && !l.Text.StartsWith("/")).ToList();
            read = fresh[fresh.Count - 1].N;
            waiting = true;
            var r = new Row
            {
                ["to"] = with,
                ["firstLine"] = fresh[0].N,
                ["lastLine"] = Lines[Lines.Count - 1].N,
                ["messages"] = fresh.Select(l => (object)l.Text).ToList(),
                ["trouble"] = trouble
            };
            return helper ? About(r) : r;
        }

        [Command("say", "write to the player in the in-game chat window {text, from?: your name, Claude or ChatGPT, quiet?: true shows nothing and only ends the waiting}", "Act", Menu = true, Always = true)]
        public static object Say(Args a)
        {
            if (Bool(a, "quiet") == true)
            {
                waiting = false;
                return null;
            }

            string t = Text(a, "text") ?? throw new ArgumentException("missing text");
            if (t.Length > 6000)
                throw new ArgumentException("at most 6000 letters");
            string from = Text(a, "from");
            waiting = false;
            Add(false, t.Replace("<", "‹").Replace(">", "›"), Assistants.Contains(from) ? from : "Assistant");
            if (!ChatWindow.Reading)
            {
                Unread++;
                if (Current.ProgramState == ProgramState.Playing)
                    Messages.Message("Chat: " + (t.Length > 90 ? t.Substring(0, 90) + "…" : t), MessageTypeDefOf.SilentInput, false);
            }

            return new Row
            {
                ["shown"] = true,
                ["line"] = Lines[Lines.Count - 1].N
            };
        }

        [Command("listen", "wait for the player to write in the in-game chat {seconds?: 1-50, default 40, wake?: true also returns when a threat letter arrives}; returns at once if something is waiting", "Read", Menu = true)]
        public static object Listen(Args a)
        {
            int s = Mathf.Clamp(Int(a, "seconds", 40), 1, 50);
            bool wake = Bool(a, "wake") ?? true, helper = Bool(a, "helper") ?? false;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            int threats = Events.Threats;
            return new Later(() =>
            {
                heard.Restart();
                object m = Take(helper);
                if (m != null)
                    return m;
                if (wake && Events.Threats != threats)
                    return new Row
                    {
                        ["messages"] = new List<object>(),
                        ["wokeFor"] = "threat"
                    };
                if (clock.Elapsed.TotalSeconds < s) return null;
                var idle = new Row { ["messages"] = new List<object>() };
                if (helper) Snapshot.Stamp(idle);
                return idle;
            }, s + 5)
            {
                Park = true
            };
        }

        [Command("chat", "the last lines of the in-game chat {last?: default 20}", "Read", Menu = true)]
        public static object Read(Args a) => Lines.Skip(Math.Max(0, Lines.Count - Mathf.Clamp(Int(a, "last", 20), 1, 200))).Select(l => (object)((l.Mine ? "player: " : l.With + ": ") + l.Text)).ToList();
    }
}
