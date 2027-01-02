# Exercise the actual plan decoder and single-use approval gate without loading the game.
$ErrorActionPreference = 'Stop'
$parts = foreach ($file in 'Core/Json.cs','Link/RequestShape.cs','Link/PlanGate.cs') {
    Get-Content -Raw (Join-Path $PSScriptRoot "../Source/$file")
}
$imports = $parts -split '\r?\n' | Where-Object { $_ -match '^using ' } | Sort-Object -Unique
$code = ($imports -join [Environment]::NewLine) + [Environment]::NewLine + (($parts -replace '(?m)^using .*;\r?$','') -join [Environment]::NewLine)
Add-Type -TypeDefinition ($code + @"
namespace ColonyLink {
    using Row = Dictionary<string,object>;
    public static class ApprovalTest {
        public static int Parse(string json) => PlanGate.Parse((Row)Json.Read(json)).Count;
        static void Denied(Action run) {
            try { run(); }
            catch (InvalidOperationException) { return; }
            catch (ArgumentException) { return; }
            throw new Exception("approval should have failed");
        }
        public static void Check() {
            var offer = new PlanGate.Offer<string>("order","save:map",100);
            var a = new Row { ["plan"] = offer.Id };
            Denied(() => offer.Take(a,"save:map",100));
            a["approved"] = "true";
            Denied(() => offer.Take(a,"save:map",100));
            a["approved"] = true;
            a["steps"] = new List<object>();
            Denied(() => offer.Take(a,"save:map",100));
            a.Remove("steps");
            a["plan"] = "different";
            Denied(() => offer.Take(a,"save:map",100));
            a["plan"] = offer.Id;
            if (offer.Take(a,"save:map",100+PlanGate.Lifetime) != "order") throw new Exception("wrong plan");
            Denied(() => offer.Take(a,"save:map",100+PlanGate.Lifetime));
            foreach (var test in new[] { ("save:other",100), ("other:map",100), ("save:map",99), ("save:map",101+PlanGate.Lifetime) }) {
                offer = new PlanGate.Offer<string>("order","save:map",100);
                a["plan"] = offer.Id;
                Denied(() => offer.Take(a,test.Item1,test.Item2));
                Denied(() => offer.Take(a,"save:map",100));
            }
        }
    }
}
"@)
[ColonyLink.ApprovalTest]::Check()
$valid = '{"steps":[
    {"cmd":"harvest-nearest","args":{"find":"wood","forBuild":true,"count":15}},
    {"cmd":"designate","args":{"order":"mine","ids":["rock1","rock2"]}},
    {"cmd":"area-edit","args":{"area":"Roof","add":{"x":1,"z":2,"x2":5,"z2":8}}},
    {"cmd":"build","args":{"def":"Wall","x":3,"z":8,"stuff":"WoodLog","rot":0}},
    {"cmd":"build","args":{"def":"Door","x":4,"z":8}},
    {"cmd":"design-build","args":{}}
]}'
if ([ColonyLink.ApprovalTest]::Parse($valid) -ne 6) { throw "valid steps rejected" }
foreach ($bad in @(
    '',
    '{"cmd":"execute-plan","args":{}}',
    '{"cmd":"build","args":{"def":"Wall","x":0.5,"z":2}}',
    '{"cmd":"build","args":{"def":"Wall","x":0,"z":2,"preview":false}}',
    '{"cmd":"design-build","args":{"requestId":"abc"}}',
    '{"cmd":"design-build","args":{}},{"cmd":"design-build","args":{}}',
    '{"cmd":"area-edit","args":{"area":"Roof","add":{"x":1,"z":2,"x2":3,"z2":4,"invert":true}}}',
    '{"cmd":"designate","args":{"order":"mine","ids":["a","a"]}}',
    '{"cmd":"designate","args":{"order":"hunt","ids":["a"]}}',
    '{"cmd":"harvest-nearest","args":{"find":"wood","id":"p","x":1,"z":2}}',
    '{"cmd":"harvest-nearest","args":{"find":"wood","count":81}}',
    '{"cmd":"harvest-nearest","args":{"find":"wood","forBuild":true,"want":20}}',
    '{"cmd":"harvest-nearest","args":{"find":"berries","forBuild":true}}',
    ((@('{"cmd":"build","args":{"def":"Wall","x":1,"z":2}}') * 7) -join ',')
)) {
    try { [ColonyLink.ApprovalTest]::Parse('{"steps":[' + $bad + ']}') | Out-Null }
    catch {
        if ($_.Exception.GetBaseException() -is [ArgumentException]) { continue }
        throw
    }
    throw "unexpectedly accepted $bad"
}
'Plan schema, scope, freshness and single-use approval checks passed'
