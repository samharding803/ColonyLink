using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using static ColonyLink.Arguments;

namespace ColonyLink
{
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;

    // Local only. A successful command and the completion of the pawn's work are different events.
    internal static class Receipts
    {
        const int Keep = 128;
        static readonly List<Ticket> recent = new List<Ticket>();
        static Game game;
        static int lastPoll;

        internal sealed class Ticket
        {
            public readonly string Id, Cmd, Scope;
            public readonly int Start;
            readonly bool preview;
            readonly Func<string> observe;
            string state = "submitted", detail;
            bool active;
            public Ticket(string id, string cmd, Args args)
            {
                Id = id;
                Cmd = cmd;
                Scope = Snapshot.Scope;
                Start = Find.TickManager.TicksGame;
                preview = Bool(args, "preview") == true;
                if (preview) return;
                if (cmd == "haul-confirm")
                    observe = Hauling.Observer(Text(args, "plan"));
                if (cmd == "move" && !Has(args, "moves") && Bool(args, "near") != true)
                {
                    Pawn p = Kit.Pawn(args);
                    if (!p.Spawned) throw new ArgumentException("pawn is not on a map");
                    var cell = Kit.Cell(args, p.Map);
                    Map m = p.Map;
                    observe = () => p.Map != m ? "unverified" : p.Position == cell ? "completed" :
                        p.CurJob?.targetA.Cell == cell ? "in progress" : "accepted";
                }
                if (cmd == "draft")
                {
                    var who = Kit.People(args);
                    bool on = Bool(args, "on") ?? true;
                    bool? fire = Bool(args, "fire");
                    observe = () => who.Count > 0 && who.All(p => p.Drafted == on &&
                        (!on || !fire.HasValue || p.drafter.FireAtWill == fire)) ? "completed" : "unverified";
                }
            }

            internal void Finish(string status, string why = null)
            {
                state = status;
                detail = why;
                active = false;
            }

            internal void Observe(object result, string error)
            {
                if (state == "unverified") return;
                if (error != null) { Finish("failed", "command failed; check for partial effects"); return; }
                if (preview) { Finish("preview"); return; }
                if (observe == null)
                {
                    if ((Cmd == "execute-plan" || Cmd == "build") && result is Row report && report.TryGetValue("state", out object outcome))
                        Finish((string)outcome, (string)report["summary"]);
                    else if (Cmd == "order" && result is Row row && row.TryGetValue("noNewJob", out object idle) && idle != null)
                        Finish("unverified", "some pawns did not take a new job");
                    else if (Coop.On && Cmd is "order" or "gizmo" or "target" or "menu-choose")
                        Finish("submitted", "waiting for game effects; inspect live state");
                    else Finish("accepted", "command returned; inspect result for refusals, work not verified");
                    return;
                }
                active = true;
                Check();
            }

            internal void Check()
            {
                if (!active) return;
                try
                {
                    if (game != Current.Game || Find.TickManager.TicksGame < Start || Find.TickManager.TicksGame - Start > 60000)
                    {
                        Finish("unverified", "observation expired");
                        return;
                    }
                    state = observe();
                    active = state == "accepted" || state == "in progress";
                    if (state == "unverified") detail = "could not verify the final outcome";
                }
                catch { Finish("unverified", "state changed"); }
            }

            public Row Report() => new Row { ["id"] = Id, ["cmd"] = Cmd, ["state"] = state, ["tick"] = Start, ["detail"] = detail };
        }

        static void Reset()
        {
            if (game == Current.Game) return;
            recent.Clear();
            Hauling.Reset();
            game = Current.Game;
            lastPoll = -1;
        }

        internal static void Poll()
        {
            Reset();
            if (recent.Count == 0 || !Watchers.Playing || Find.TickManager == null) return;
            int now = Find.TickManager.TicksGame;
            if (now >= lastPoll && now - lastPoll < 30) return;
            lastPoll = now;
            foreach (Ticket t in recent) t.Check();
        }

        internal static Ticket Begin(string cmd, Args args)
        {
            Reset();
            string id = Text(args, "requestId") ?? Guid.NewGuid().ToString("N");
            RequestShape.RequireNew(id, recent.Select(x => x.Id));
            args.Remove("requestId");
            Ticket t = new Ticket(id, cmd, args);
            if (recent.Count >= Keep) recent.RemoveAt(0);
            recent.Add(t);
            return t;
        }

        [Command("order-status", "recent orders on this map {receipt?: receipt id or requestId}. In-game orders may include requestId to reject retries within the last 128 orders of this loaded game. Accepted does not mean finished.", "Read")]
        static object Status(Args a)
        {
            Reset();
            string id = Text(a, "receipt"), scope = Snapshot.Scope;
            var found = recent.AsEnumerable().Reverse().Where(x => x.Scope == scope && (id == null || id == x.Id)).Take(10).ToList();
            if (id != null && found.Count == 0) throw new ArgumentException("unknown or expired receipt on this map; check current state before retrying");
            foreach (Ticket t in found) t.Check();
            return found.Select(x => (object)x.Report()).ToList();
        }
    }
}
