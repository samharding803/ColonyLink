using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using UnityEngine;
using Verse;

namespace ColonyLink
{
    // Requests come in on their own threads and wait here until the game's next frame runs them.
    public static class Link
    {
        public sealed class Request
        {
            public List<(string cmd, IDictionary<string, object> args)> Cmds;
            public bool Batch, StopOnError, NoNews, LookOnly;
            public readonly ManualResetEventSlim Done = new ManualResetEventSlim();
            public string Reply, Scope;
            internal Receipts.Ticket Receipt;
            public volatile bool Gone;
            public int Index;
            public List<object> Results = new List<object>();
            public Later Wait;
            public Stopwatch Clock;
            public bool Failed;
        }

        static readonly ConcurrentQueue<Request> queue = new ConcurrentQueue<Request>();
        static Request current;
        static readonly List<Request> parked = new List<Request>();
        static Server server;
        static int lastFrame = -1;
        public static string Status = "Not started.";
        static readonly object gate = new object ();
        public static string Folder => Environment.GetEnvironmentVariable("COLONYLINK_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ColonyLink");

        public static void Start()
        {
            lock (gate)
            {
                if (server != null || !LinkMod.Settings.enabled)
                {
                    if (server == null)
                        Status = "Turned off.";
                    return;
                }

                try
                {
                    Hooks.Install();
                    string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
                    var s = new Server(LinkMod.Settings.port, token);
                    s.Open();
                    server = s;
                    Directory.CreateDirectory(Folder);
                    File.WriteAllText(Path.Combine(Folder, "link.json"), Json.Write(new Dictionary<string, object> { ["port"] = s.Port, ["token"] = token, ["pid"] = Environment.ProcessId, ["version"] = LinkMod.Version }));
                    // Kept after the game closes, so the log can still be read after a crash.
                    File.WriteAllText(Path.Combine(Folder, "log.json"), Json.Write(new Dictionary<string, object> { ["log"] = Application.consoleLogPath }));
                    AppDomain.CurrentDomain.ProcessExit += (o, e) => Stop();
                    Status = "Ready on port " + s.Port + ".";
                    Log.Message("[Colony Link] " + LinkMod.Version + " ready, " + Registry.All.Count + " commands.");
                }
                catch (Exception e)
                {
                    Status = "Could not start: " + e.Message;
                    Note.Warn("[Colony Link] Could not start: " + e);
                    server?.Close();
                    server = null;
                }
            }
        }

        public static void Stop()
        {
            ChatHelper.Stop();
            lock (gate)
            {
                server?.Close();
                server = null;
                Status = "Turned off.";
                try
                {
                    File.Delete(Path.Combine(Folder, "link.json"));
                }
                catch
                {
                }
            }
        }

        public static string Submit(Request r)
        {
            queue.Enqueue(r);
            if (r.Done.Wait(TimeSpan.FromSeconds(115)))
                return r.Reply;
            r.Gone = true;
            return Json.Write(new Dictionary<string, object> { ["ok"] = false, ["error"] = "the game did not answer in time; it may be loading. Read the state before repeating an order" });
        }

        // Called every frame by the game.
        public static void Pump()
        {
            if (PauseWhenLoaded && Watchers.Playing && Verse.Find.TickManager != null)
            {
                // The game ignores pausing while the screen fades in, so set it directly and keep at it until it has held for a while.
                speed.SetValue(Verse.Find.TickManager, TimeSpeed.Paused);
                pausedFrames = Verse.Find.TickManager.CurTimeSpeed == TimeSpeed.Paused ? pausedFrames + 1 : 0;
                if (pausedFrames > 20)
                    PauseWhenLoaded = false;
            }

            int frame = Time.frameCount;
            if (frame == lastFrame)
                return;
            lastFrame = frame;
            try
            {
                Pump(6);
            }
            catch (Exception e)
            {
                Note.Once("[Colony Link] " + e, 9911820);
            }
        }

        public static void Pump(int budgetMs)
        {
            Watchers.EveryFrame();
            Receipts.Poll();
            for (int i = parked.Count - 1; i >= 0; i--)
            {
                Request p = parked[i];
                if (p.Gone)
                {
                    Abandon(p);
                    parked.RemoveAt(i);
                }
                else if (Step(p))
                {
                    parked.RemoveAt(i);
                    if (p.Index >= p.Cmds.Count || (p.Failed && p.StopOnError))
                        Finish(p);
                    else
                        queue.Enqueue(p);
                }
            }

            if (current == null && queue.IsEmpty)
                return;
            var spent = Stopwatch.StartNew();
            while (spent.ElapsedMilliseconds < budgetMs)
            {
                if (current == null)
                {
                    if (!queue.TryDequeue(out current))
                        return;
                    current.Clock = Stopwatch.StartNew();
                }

                if (current.Gone)
                {
                    Abandon(current);
                    current = null;
                    continue;
                }

                if (!Step(current))
                {
                    if (current.Wait == null || !current.Wait.Park)
                        return;
                    parked.Add(current);
                    current = null;
                    continue;
                } // waiting for a later frame

                if (current.Index >= current.Cmds.Count || (current.Failed && current.StopOnError))
                {
                    Finish(current);
                    current = null;
                }
            }
        }

        static void Abandon(Request r)
        {
            try
            {
                r.Wait?.Abandon?.Invoke();
            }
            catch (Exception e)
            {
                Note.Warn("[Colony Link] " + e);
            }

            r.Wait = null;
            r.Receipt?.Finish("unverified", "wait ended; check live state before repeating");
        }

        // Runs one command of the request, or continues one that needed more frames. False: come back next frame.
        static bool Step(Request r)
        {
            object result;
            string error = null;
            var(cmd, args) = r.Cmds[r.Index];
            try
            {
                if (r.Wait != null)
                {
                    result = r.Wait.Poll();
                    if (result == null)
                    {
                        if (r.Clock.Elapsed.TotalSeconds < r.Wait.Seconds)
                            return false;
                        Abandon(r);
                        throw new TimeoutException("the game took too long; read the state again");
                    }

                    r.Wait = null;
                }
                else
                {
                    if (cmd != "help" && cmd != "status" && cmd != "say" && LongEventHandler.AnyEventNowOrWaiting)
                    {
                        if (r.Clock.Elapsed.TotalSeconds < 60)
                            return false;
                        throw new InvalidOperationException("the game is still loading");
                    }

                    if (r.Scope == null && (cmd == "propose-plan" || cmd == "execute-plan" || cmd == "build" && args?.ContainsKey("layout") == true))
                        throw new InvalidOperationException("plans require a scoped game chat");
                    if (r.Scope != null)
                        RequestShape.CheckScope(r.Scope, Snapshot.Scope);
                    result = Run(cmd, args, r.LookOnly, r);
                    if (result is Later l)
                    {
                        r.Wait = l;
                        r.Clock.Restart();
                        return false;
                    }
                }
            }
            catch (Exception e)
            {
                r.Wait = null;
                result = null;
                error = Explain(e, cmd);
            }

            Activity.Did(cmd, Registry.All.TryGetValue(cmd, out var entry) && entry.Info.Act, error == null);
            r.Failed |= error != null;
            var row = new Dictionary<string, object>
            {
                ["ok"] = error == null
            };
            if (r.Batch)
                row["cmd"] = cmd;
            if (Watchers.Playing && Verse.Find.TickManager != null)
            {
                row["tick"] = Verse.Find.TickManager.TicksGame;
                row["mapId"] = Verse.Find.CurrentMap?.uniqueID ?? -1;
            }
            if (error == null)
            {
                row["result"] = result;
                string why = Kit.Try(() => Empty.Why(cmd, args, result)) as string;
                if (why != null)
                    row["empty"] = why;
            }
            else
                row["error"] = error;
            if (r.Receipt != null)
            {
                r.Receipt.Observe(result, error);
                row["receipt"] = r.Receipt.Report();
                r.Receipt = null;
            }
            r.Results.Add(row);
            r.Index++;
            r.Clock.Restart();
            return true;
        }

        public static bool PauseWhenLoaded;
        static int pausedFrames;
        static readonly FieldInfo speed = typeof(TickManager).GetField("curTimeSpeed", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        // zone#7 stays the same when the zone grows or shrinks; the commands themselves look zones up by a cell.
        static void ZoneIds(IDictionary<string, object> args, Dictionary<string, string> used)
        {
            if (args == null || args.IsReadOnly)
                return;
            object Fix(object o)
            {
                if (!(o is string s))
                    return o;
                if (s.StartsWith("zone@"))
                {
                    string[] xz = s.Substring(5).Split(',');
                    Map map = Verse.Find.CurrentMap;
                    if (map != null && xz.Length == 2 && int.TryParse(xz[0], out int x) && int.TryParse(xz[1], out int y) && new IntVec3(x, 0, y).InBounds(map) && map.zoneManager.ZoneAt(new IntVec3(x, 0, y)) is Zone there)
                        used[s] = "zone#" + there.ID;
                    return s;
                }

                if (!s.StartsWith("zone#"))
                    return o;
                Zone z = Verse.Find.Maps.SelectMany(m => m.zoneManager.AllZones).FirstOrDefault(x => "zone#" + x.ID == s) ?? throw new ArgumentException("no " + s + "; see zones");
                if (z.Map != Verse.Find.CurrentMap)
                    throw new ArgumentException(s + " is on another map; use map-switch");
                string cell = "zone@" + z.Cells[0].x + "," + z.Cells[0].z;
                used[cell] = s;
                return cell;
            }

            foreach (string k in new[] { "id", "ids" })
                if (args.TryGetValue(k, out object v))
                    args[k] = v is System.Collections.IList l && !(v is string) ? l.Cast<object>().Select(Fix).ToList() : Fix(v);
        }

        // Answers name a zone by its lasting id, whichever way it was asked for.
        static object Named(object o, Dictionary<string, string> zones)
        {
            if (o is string s)
                return zones.TryGetValue(s, out string id) ? id : s;
            if (o is Dictionary<string, object> d)
                return d.ToDictionary(p => zones.TryGetValue(p.Key, out string id) ? id : p.Key, p => Named(p.Value, zones));
            return o is List<object> l ? l.Select(x => Named(x, zones)).ToList() : o;
        }

        internal static object Run(string cmd, IDictionary<string, object> args, bool lookOnly, Request request = null)
        {
            Registry.Entry e = Registry.Find(cmd);
            if (lookOnly && e.Info.Act)
                throw new InvalidOperationException(cmd + " changes something; send it as an order");
            if (!e.Info.Menu && (Current.ProgramState != ProgramState.Playing || Verse.Find.CurrentMap == null && !Verse.Find.WorldObjects.Caravans.Any()))
                throw new InvalidOperationException("no colony is loaded; see status");
            if (e.Info.Act && !e.Info.Always && LinkMod.Settings.readOnly)
                throw new InvalidOperationException("the player set Colony Link to look only");

            if (e.Info.Act && Arguments.Bool(args, "preview") == true &&
                !(cmd is "build" or "build-area" or "copy-area" or "floor" or "install" or "harvest-nearest"
                or "designate" or "undo" or "slaughter-set" or "mod-set"))
                throw new ArgumentException(cmd + " has no safe preview");
            if (request != null && e.Info.Act && !e.Info.Always && !e.Info.Menu && Watchers.Playing)
                request.Receipt = Receipts.Begin(cmd, args);
            else if (args != null && args.ContainsKey("requestId"))
                throw new ArgumentException("requestId is for in-game orders");
            if (e.Info.Act && Coop.On)
            {
                Later sent = Coop.Route(e.Info, cmd, args);
                if (sent != null)
                    return sent;
            }

            if (e.Info.Test)
                TestTools.Check();
            return Carry(cmd, args, true);
        }

        /// <summary>What an error means for whoever gave the order; only real faults go into the log.</summary>
        internal static string Explain(Exception e, string what)
        {
            while (e is TargetInvocationException && e.InnerException != null)
                e = e.InnerException;
            if (e is ArgumentException || e is InvalidOperationException || e is TimeoutException || e is FormatException)
                return e.Message;
            Note.Warn("[Colony Link] " + what + " failed: " + e);
            return e.GetType().Name + ": " + e.Message;
        }

        /// <summary>Carries a command out in this game. Listening: pass on what the game says on the screen, which is only for the player who asked.</summary>
        internal static object Carry(string cmd, IDictionary<string, object> args, bool listening)
        {
            Registry.Entry e = Registry.Find(cmd);
            var zones = new Dictionary<string, string>();
            ZoneIds(args, zones);
            bool listen = listening && e.Info.Act && !e.Info.Menu && !(cmd == "tick");
            if (listen)
                Said.Clear();
            object result = Undo.Watch(cmd, args, e.Run);
            if (listen && Said.Lines() is List<object> said && said.Count > 0 && (result == null || result is Dictionary<string, object>))
            {
                var row = result as Dictionary<string, object> ?? new Dictionary<string, object> { ["done"] = true };
                row["gameSaid"] = said;
                result = row;
            }

            if (zones.Count > 0)
                result = Named(result, zones);
            return result ?? new Dictionary<string, object>
            {
                ["done"] = true
            };
        }

        static void Finish(Request r)
        {
            var reply = r.Batch ? new Dictionary<string, object>
            {
                ["ok"] = !r.Failed,
                ["results"] = r.Results
            }

            : (Dictionary<string, object>)r.Results[0];
            if (r.Batch && r.Index < r.Cmds.Count)
                reply["notRun"] = r.Cmds.Count - r.Index;
            try
            {
                if (!r.NoNews)
                {
                    object news = Events.News();
                    if (news != null)
                        reply["news"] = news;
                }
            }
            catch (Exception e)
            {
                Note.Once("[Colony Link] " + e, 9911821);
            }

            try
            {
                r.Reply = Json.Write(reply);
            }
            catch (Exception e)
            {
                r.Reply = Json.Write(new Dictionary<string, object> { ["ok"] = false, ["error"] = "could not write the answer: " + e.Message });
            }

            r.Done.Set();
        }
    }
}
