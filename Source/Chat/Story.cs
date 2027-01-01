using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // The colony's history as a book. The mod notes what happens by itself and for free; the assistant writes a chapter
    // each season, only while the player has the switch on.
    public static class Story
    {
        public sealed class Fact
        {
            public int Tick;
            public string Date, Text;
        }

        public sealed class Chapter
        {
            public int N, Tick;
            public string Title, Text, Person, When, Picture;
        }

        const int Quadrum = 900000, MostFacts = 500, MostSent = 90;
        static readonly List<Fact> facts = new List<Fact>();
        static readonly List<Chapter> chapters = new List<Chapter>();
        static int seenTick = -1, seenTale = -1, period = -1, due, tries, pictureOf = -1;
        static string picture, waitingFor;
        static float retry;
        static bool helperTried;
        static readonly Store store = new Store(".story.json", Clear, Read, Write);

        static string Folder => Path.Combine(Link.Folder, "stories", Memory.Colony);
        static string BookFile => Path.Combine(Folder, "story.html");
        public static bool HasBook => store.Ready() && chapters.Count > 0;
        static int Today => (int)(GenTicks.TicksAbs / Quadrum);

        static void Clear()
        {
            facts.Clear();
            chapters.Clear();
            seenTick = seenTale = pictureOf = -1;
            period = Today;
            due = tries = 0;
            picture = waitingFor = null;
            helperTried = false;
        }

        static void Read(Dictionary<string, object> r)
        {
            foreach (var d in Store.List(r, "facts").Cast<Dictionary<string, object>>())
                facts.Add(new Fact { Tick = Store.Int(d, "tick"), Date = Store.Str(d, "date"), Text = Store.Str(d, "text") });
            foreach (var d in Store.List(r, "chapters").Cast<Dictionary<string, object>>())
                chapters.Add(new Chapter { N = Store.Int(d, "n"), Tick = Store.Int(d, "tick"), Title = Store.Str(d, "title"), Text = Store.Str(d, "text"), Person = Store.Str(d, "person"), When = Store.Str(d, "when"), Picture = Store.Str(d, "picture") });
            seenTick = Store.Int(r, "seenTick", -1);
            seenTale = Store.Int(r, "seenTale", -1);
            period = Store.Int(r, "period", period);
            due = Store.Int(r, "due");
            pictureOf = Store.Int(r, "pictureOf", -1);
            picture = Store.Str(r, "picture");
            // An older save does not know yet what happened later.
            int now = Find.TickManager.TicksGame;
            if (seenTick <= now)
                return;
            facts.RemoveAll(f => f.Tick > now);
            seenTick = now;
            seenTale = Find.TaleManager.AllTalesListForReading.Select(t => t.id).DefaultIfEmpty(-1).Max();
            period = Math.Min(period, Today);
        }

        static Row Write() => new Row
        {
            ["seenTick"] = seenTick,
            ["seenTale"] = seenTale,
            ["period"] = period,
            ["due"] = due,
            ["pictureOf"] = pictureOf,
            ["picture"] = picture,
            ["facts"] = facts.Select(f => (object)new Row { ["tick"] = f.Tick, ["date"] = f.Date, ["text"] = f.Text }).ToList(),
            ["chapters"] = chapters.Select(c => (object)new Row { ["n"] = c.N, ["tick"] = c.Tick, ["title"] = c.Title, ["text"] = c.Text, ["person"] = c.Person, ["when"] = c.When, ["picture"] = c.Picture }).ToList()
        };

        static string Date(int tick)
        {
            Map m = Find.AnyPlayerHomeMap ?? Find.CurrentMap;
            return m == null ? null : GenDate.DateFullStringAt(GenDate.TickGameToAbs(tick), Find.WorldGrid.LongLatOf(m.Tile));
        }

        static string Short(string s, int n) => s.Length > n ? s.Substring(0, n) + "…" : s;

        // Letters and the game's own tales, once each.
        static void Collect()
        {
            int now = Find.TickManager.TicksGame;
            var fresh = new List<Fact>();
            foreach (IArchivable a in Find.Archive.ArchivablesListForReading.Where(a => a is Letter && a.CreatedTicksGame > seenTick && a.CreatedTicksGame <= now))
            {
                string label = Kit.Clean(a.ArchivedLabel ?? ""), text = Kit.Clean(a.ArchivedTooltip ?? "").Replace("\n", " ");
                fresh.Add(new Fact { Tick = a.CreatedTicksGame, Text = Short(label + (text.Length > 0 && text != label ? ": " + text : ""), 260) });
            }

            int last = seenTale;
            foreach (Tale t in Find.TaleManager.AllTalesListForReading.Where(t => t.id > seenTale))
            {
                last = Math.Max(last, t.id);
                if (t.hidden || t.def.baseInterest < 2f && t.def.type != TaleType.PermanentHistorical || t.def == TaleDefOf.Vomited)
                    continue;
                string s = Kit.Try(() => Kit.Clean(t.ShortSummary)) as string;
                if (!string.IsNullOrEmpty(s))
                    fresh.Add(new Fact { Tick = Mathf.Max(0, GenDate.TickAbsToGame(t.date)), Text = Short(s, 200) });
            }

            seenTick = now;
            seenTale = last;
            foreach (Fact f in fresh.OrderBy(f => f.Tick))
                f.Date = Date(f.Tick);
            facts.AddRange(fresh.OrderBy(f => f.Tick));
            if (facts.Count > MostFacts)
                facts.RemoveRange(0, facts.Count - MostFacts);
        }

        static bool Allowed => LinkMod.Settings.enabled && LinkMod.Settings.chat && LinkMod.Settings.story && LinkMod.Settings.chatUsed && !Practice.On;

        public static void Check()
        {
            if (Find.AnyPlayerHomeMap == null)
                return;
            store.Need();
            int tick = Find.TickManager.TicksGame;
            if (seenTick < 0 || tick - seenTick >= 15000)
            {
                Collect();
                if (Today != period)
                {
                    if (LinkMod.Settings.story && Since().Count >= 3)
                    {
                        due = tick;
                        tries = 0;
                        helperTried = false;
                        retry = 0f;
                    }

                    period = Today;
                }

                store.Save();
            }

            TakePicture();
            if (Waiting && Chat.State == "Not connected" && !ChatHelper.Alive && LinkMod.Settings.autoHelper && !helperTried)
            {
                helperTried = true;
                Chat.Tell(ChatHelper.Start());
            }
        }

        static bool Waiting => due > 0 && Allowed && store.Ready() && tries < 3 && Time.realtimeSinceStartup >= retry;
        static int LastChapter => chapters.Where(c => c.Person == null).Select(c => c.Tick).DefaultIfEmpty(-1).Max();
        static List<Fact> Since()
        {
            int from = LastChapter;
            return facts.Where(f => f.Tick > from).ToList();
        }

        static List<object> Lines(List<Fact> l) => l.Skip(Math.Max(0, l.Count - MostSent)).Select(f => (object)(f.Date + ": " + f.Text)).ToList();
        static List<string> People() => PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists.Take(30).Select(p => p.Name?.ToStringFull + ", " + p.ageTracker.AgeBiologicalYears + ", " + (p.story == null ? "" : Kit.Clean(p.story.TitleCap) + (p.story.traits == null ? "" : ", " + string.Join(", ", p.story.traits.allTraits.Select(t => Kit.Clean(t.LabelCap))))) + (Partner(p) is Pawn q ? ", with " + q.LabelShort : "")).ToList();
        static Pawn Partner(Pawn p) => p.relations?.DirectRelations.FirstOrDefault(r => (r.def == PawnRelationDefOf.Spouse || r.def == PawnRelationDefOf.Lover || r.def == PawnRelationDefOf.Fiance) && !r.otherPawn.Dead)?.otherPawn;

        static Row Material()
        {
            Chapter old = chapters.LastOrDefault(c => c.Person == null);
            return new Row
            {
                ["colony"] = Faction.OfPlayer.Name,
                ["now"] = Date(Find.TickManager.TicksGame),
                ["chapters"] = chapters.Count(c => c.Person == null),
                ["before"] = old == null ? null : old.Title + "\n" + Short(old.Text, 1500),
                ["people"] = People().Cast<object>().ToList(),
                ["facts"] = Lines(Since())
            };
        }

        // Handed to the chat helper when nothing else is going on.
        public static Row Take()
        {
            if (Current.ProgramState != ProgramState.Playing || !Waiting)
                return null;
            tries++;
            retry = Time.realtimeSinceStartup + 1200f;
            return Material();
        }

        // ---------- pictures ----------

        static int hideAt = -1;

        // One picture a season, in daylight, with the screen's buttons hidden for a moment.
        static void TakePicture()
        {
            Map m = Find.CurrentMap;
            if (!LinkMod.Settings.story || pictureOf == Today || waitingFor != null || hideAt >= 0 || m == null || !m.IsPlayerHome || !Application.isFocused || Find.World.renderer.wantedMode != RimWorld.Planet.WorldRenderMode.None || Find.WindowStack.AnyWindowAbsorbingAllInput || Designs.Now != null || Find.UIRoot.screenshotMode.Active)
                return;
            int hour = GenLocalDate.HourOfDay(m), day = GenLocalDate.DayOfQuadrum(m);
            if (day < 4 || hour < 9 || hour > 16 || Find.CameraDriver.CurrentViewRect.Area > 6000 || !m.areaManager.Home[Find.CameraDriver.MapPosition])
                return;
            Directory.CreateDirectory(Folder);
            waitingFor = Path.Combine(Folder, "season-" + Today + ".png");
            Find.UIRoot.screenshotMode.Active = true;
            hideAt = Time.frameCount;
        }

        public static void EveryFrame()
        {
            if (hideAt >= 0)
            {
                int n = Time.frameCount - hideAt;
                if (n == 2 && waitingFor != null)
                    ScreenCapture.CaptureScreenshot(waitingFor);
                if (n < 4)
                    return;
                hideAt = -1;
                if (Find.UIRoot != null)
                    Find.UIRoot.screenshotMode.Active = false;
                return;
            }

            if (waitingFor == null || Time.frameCount % 120 != 0 || !System.IO.File.Exists(waitingFor))
                return;
            string file = waitingFor;
            waitingFor = null;
            try
            {
                if (Path.GetDirectoryName(file) == Folder)
                {
                    picture = Path.GetFileName(ProgramCommands.Smaller(file));
                    pictureOf = Today;
                    store.Save();
                }
            }
            catch (Exception e)
            {
                Note.Once("[Colony Link] a story picture: " + e, 9911882);
            }
        }

        // ---------- the book ----------

        static string Html(string s) => WebUtility.HtmlEncode(s ?? "");

        public static string Book(string colony, List<Chapter> l)
        {
            var b = new StringBuilder("<!DOCTYPE html>\n<html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><title>" + Html(colony) + "</title><style>body{background:#f4eee2;color:#2b241c;font:18px/1.65 Georgia,serif;margin:0}main{max-width:42rem;margin:0 auto;padding:3rem 1.2rem}h1{font-size:2.6rem;text-align:center;margin:0 0 3rem}h2{margin:3.5rem 0 .2rem;line-height:1.25}.when{color:#7a6a55;font-style:italic;margin:0 0 1rem}img{width:100%;border-radius:4px;margin:.5rem 0 1rem}nav{border-block:1px solid #cdbfa6;padding:1rem 0;margin-bottom:2rem}nav a{color:inherit;display:block}@media(prefers-color-scheme:dark){body{background:#1d1a16;color:#e6dccb}.when{color:#a8977d}nav{border-color:#4a4032}}</style></head><body><main><h1>" + Html(colony) + "</h1>\n");
            b.Append("<nav>").Append(string.Concat(l.Select(c => "<a href=\"#c" + c.N + "\">" + Html(c.Title) + "</a>"))).Append("</nav>\n");
            foreach (Chapter c in l)
            {
                b.Append("<h2 id=\"c" + c.N + "\">" + Html(c.Title) + "</h2><p class=\"when\">" + Html(c.When) + "</p>\n");
                if (c.Picture != null)
                    b.Append("<img src=\"" + Html(c.Picture) + "\" alt=\"The colony at that time\">\n");
                foreach (string p in c.Text.Replace("\r", "").Split('\n').Select(p => p.Trim()).Where(p => p.Length > 0))
                    b.Append("<p>" + Html(p) + "</p>\n");
            }

            return b.Append("</main></body></html>\n").ToString();
        }

        static void WriteBook()
        {
            Directory.CreateDirectory(Folder);
            System.IO.File.WriteAllText(BookFile, Book(Faction.OfPlayer.Name, chapters.Where(c => c.Person == null).Concat(chapters.Where(c => c.Person != null)).ToList()), new UTF8Encoding(false));
        }

        public static void OpenBook()
        {
            store.Need();
            WriteBook();
            Application.OpenURL(new Uri(BookFile).AbsoluteUri);
        }

        [Command("story", "the colony's history book: chapter titles and the facts since the last chapter {n?: a chapter in full, person?: all facts that name this person}", "Read")]
        public static object Show(Args a)
        {
            store.Need();
            if (Has(a, "n"))
            {
                int n = Int(a, "n");
                Chapter c = chapters.FirstOrDefault(x => x.N == n) ?? throw new ArgumentException("no chapter " + n);
                return new Row { ["n"] = c.N, ["title"] = c.Title, ["person"] = c.Person, ["when"] = c.When, ["text"] = c.Text };
            }

            Collect();
            store.Save();
            string who = Text(a, "person");
            if (who != null)
                return new Row { ["facts"] = Lines(facts.Where(f => f.Text.IndexOf(who, StringComparison.OrdinalIgnoreCase) >= 0).ToList()), ["people"] = People().Where(p => Kit.Match(who, (string)p)).ToList<object>(), ["written"] = chapters.Where(c => c.Person != null && Kit.Match(who, c.Person)).Select(c => (object)c.N).ToList() };
            Row r = Material();
            r.Remove("before");
            r["on"] = LinkMod.Settings.story;
            r["book"] = chapters.Select(c => (object)(c.N + " " + c.Title + (c.Person == null ? "" : " (about " + c.Person + ")"))).ToList();
            return r;
        }

        [Command("story-set", "a new chapter each season, on or off {on}; it uses the player's Claude or ChatGPT plan, so only when they ask", "Act", Always = true)]
        public static object Set(Args a)
        {
            LinkMod.Settings.story = Bool(a, "on") ?? throw new ArgumentException("missing on");
            LinkMod.Settings.Write();
            return new Row { ["on"] = LinkMod.Settings.story };
        }

        [Command("story-add", "put a chapter into the colony's history book {title, text: paragraphs on their own lines, person?: a page about someone instead of a chapter, n?: a chapter to write over}", "Act", Always = true)]
        public static object Add(Args a)
        {
            store.Need();
            string title = (Text(a, "title") ?? throw new ArgumentException("missing title")).Trim(), text = (Text(a, "text") ?? throw new ArgumentException("missing text")).Trim(), who = Text(a, "person");
            if (title.Length == 0 || title.Length > 120 || text.Length < 40 || text.Length > 12000)
                throw new ArgumentException("title is 1 to 120 letters and text 40 to 12000");
            Collect();
            int tick = Find.TickManager.TicksGame;
            Chapter c = null;
            if (Has(a, "n"))
            {
                int n = Int(a, "n");
                c = chapters.FirstOrDefault(x => x.N == n) ?? throw new ArgumentException("no chapter " + n);
            }
            else if (who != null)
                c = chapters.FirstOrDefault(x => x.Person != null && x.Person.Equals(who, StringComparison.OrdinalIgnoreCase));
            if (c == null)
            {
                chapters.Add(c = new Chapter { N = chapters.Select(x => x.N).DefaultIfEmpty(0).Max() + 1, Tick = tick, Person = who, When = Date(tick) });
                if (who == null)
                {
                    c.Picture = picture;
                    picture = null;
                    due = 0;
                }
            }

            c.Title = title;
            c.Text = text;
            store.Save();
            WriteBook();
            return new Row { ["n"] = c.N, ["note"] = "the player reads it with Read under Alerts in the chat window" };
        }
    }
}
