# Exercise the actual receipt tracker with simulated ticks, pawn positions and job state.
$ErrorActionPreference = 'Stop'
$src = Join-Path $PSScriptRoot ../Source
$parts = foreach ($file in 'Link/RequestShape.cs','Link/Receipts.cs') {
    Get-Content -Raw (Join-Path $src $file)
}
$imports = $parts -split '\r?\n' | Where-Object { $_ -match '^using ' } | Sort-Object -Unique
$code = ($imports -join [Environment]::NewLine) + [Environment]::NewLine + (($parts -replace '(?m)^using .*;\r?$','') -join [Environment]::NewLine)
Add-Type -TypeDefinition ($code + @"
namespace RimWorld { }
namespace Verse {
    public class Game {}
    public class Map {}
    public static class Current { public static Game Game = new Game(); }
    public class Clock { public int TicksGame; }
    public static class Find { public static Clock TickManager = new Clock(); }
    public class Job { public (int Cell,int Z) targetA; public Job(int cell) { targetA = (cell,0); } }
    public class Pawn {
        public bool Spawned = true, Drafted, FireAtWill;
        public int Position;
        public Map Map = new Map();
        public Job CurJob;
        public Pawn drafter => this;
    }
}
namespace ColonyLink {
    using Args = IDictionary<string, object>;
    using Row = Dictionary<string, object>;
    class CommandAttribute : Attribute { public CommandAttribute(string a,string b,string c) {} }
    static class Snapshot { public static string Scope = "test-a"; }
    static class Coop { public static bool On = false; }
    static class Watchers { public static bool Playing = true; }
    static class Hauling {
        public static void Reset() {}
        public static string Outcome = "accepted";
        public static Func<string> Observer(string key) => () => Outcome;
    }
    static class Arguments {
        public static bool Has(Args a,string k) => a.ContainsKey(k);
        public static string Text(Args a,string k) => Has(a,k) ? (string)a[k] : null;
        public static bool? Bool(Args a,string k) => Has(a,k) ? (bool?)a[k] : null;
    }
    static class Kit {
        public static Pawn Player = new Pawn();
        public static Pawn Pawn(Args args) => Player;
        public static int Cell(Args args, Map map) => (int)args["x"];
        public static List<Pawn> People(Args args) => new List<Pawn> { Player };
    }
    public class ReceiptChecks {
        static int n;
        static void Check(Receipts.Ticket ticket, string expected) {
            string state = (string)ticket.Report()["state"];
            if (state != expected) throw new Exception(ticket.Cmd + " expected " + expected + ", got " + state);
            n++;
        }
        public static int Run() {
            var move = Receipts.Begin("move",new Row { ["x"] = 40 });
            Check(move,"submitted");
            move.Observe(null,null);
            Check(move,"accepted");
            Kit.Player.CurJob = new Job(40);
            Find.TickManager.TicksGame += 31;
            Receipts.Poll();
            Check(move,"in progress");
            Kit.Player.Position = 40;
            Find.TickManager.TicksGame += 31;
            Receipts.Poll();
            Check(move,"completed");
            var expired = Receipts.Begin("move",new Row { ["x"] = 80 });
            expired.Observe(null,null);
            Find.TickManager.TicksGame += 60001;
            Receipts.Poll();
            Check(expired,"unverified");
            var draft = Receipts.Begin("draft",new Row { ["fire"] = true });
            Kit.Player.Drafted = true;
            Kit.Player.FireAtWill = false;
            draft.Observe(null,null);
            Check(draft,"unverified");
            var idle = Receipts.Begin("order",new Row());
            idle.Observe(new Row { ["noNewJob"] = new [] { "A" } },null);
            Check(idle,"unverified");
            Coop.On = true;
            var submitted = Receipts.Begin("order",new Row());
            submitted.Observe(null,null);
            Check(submitted,"submitted");
            Coop.On = false;
            var haul = Receipts.Begin("haul-confirm",new Row { ["plan"] = "fake" });
            haul.Observe(null,null);
            Check(haul,"accepted");
            Hauling.Outcome = "unverified";
            haul.Check();
            Check(haul,"unverified");
            var preview = Receipts.Begin("build",new Row { ["preview"] = true });
            preview.Observe(null,null);
            Check(preview,"preview");
            var partial = Receipts.Begin("execute-plan",new Row());
            partial.Observe(new Row { ["state"] = "partial", ["summary"] = "1/2 orders accepted" },null);
            Check(partial,"partial");
            var layout = Receipts.Begin("build",new Row());
            layout.Observe(new Row { ["state"] = "partial", ["summary"] = "3/4 layout placements verified" },null);
            Check(layout,"partial");
            var fail = Receipts.Begin("build",new Row { ["requestId"] = "once" });
            fail.Observe(null,"refused");
            Check(fail,"failed");
            bool duplicate = false;
            try { Receipts.Begin("build",new Row { ["requestId"] = "once" }); }
            catch(InvalidOperationException) { duplicate = true; }
            if (!duplicate) throw new Exception("accepted duplicate");
            Current.Game = new Game();
            var again = Receipts.Begin("build",new Row { ["requestId"] = "once" });
            Check(again,"submitted");
            return n;
        }
    }
}
"@)
"Verified $([ColonyLink.ReceiptChecks]::Run()) receipt states and duplicate protection"
