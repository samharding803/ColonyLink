# Compile the actual JSON decoder and wire parser offline. A stub prevents any game dispatch.
$ErrorActionPreference = 'Stop'
$src = Join-Path $PSScriptRoot ../Source
$parts = foreach ($file in 'Core/Json.cs','Link/RequestShape.cs','Link/Server.cs') {
    Get-Content -Raw (Join-Path $src $file)
}
$imports = $parts -split '\r?\n' | Where-Object { $_ -match '^using ' } | Sort-Object -Unique
$code = ($imports -join [Environment]::NewLine) + [Environment]::NewLine + (($parts -replace '(?m)^using .*;\r?$','') -join [Environment]::NewLine)
Add-Type -TypeDefinition ($code + @"
namespace ColonyLink {
    public static class Link {
        public class Request {
            public List<(string cmd, IDictionary<string, object> args)> Cmds;
            public bool Batch, StopOnError, NoNews, LookOnly;
            public string Scope;
        }
        public static string Submit(Request r) => throw new Exception("no dispatch allowed");
        public static void CheckFreshness() {
            if (!RequestShape.Fresh("a", "a", 3, 1803, 1800) ||
                RequestShape.Fresh("a", "a", 3, 1804, 1800) ||
                RequestShape.Fresh("a", "a", 3, 2, 1800) ||
                RequestShape.Fresh("a", "b", 3, 3, 1800)) throw new Exception("plan expiry or scope");
        }
        public static void Check(string id, string scope) {
            RequestShape.CheckScope(scope, "session:map");
            RequestShape.RequireNew(id, new [] { "first" });
        }
    }
}
"@)
function Assert-ColonyRejection([scriptblock]$Call) {
    try { & $Call | Out-Null } catch {
        $reason = $_.Exception.GetBaseException()
        if ($reason -is [ArgumentException] -or $reason -is [InvalidOperationException]) { return }
        throw
    }
    throw "Expected a rejection for $Call"
}
$valid = [ColonyLink.Server]::Parse('{"scope":"session:map","lookOnly":true,"cmds":[{"cmd":"food"},{"cmd":"things","args":{"group":"items"}}]}')
if (!$valid.LookOnly -or !$valid.Batch -or $valid.Cmds.Count -ne 2 -or $valid.Scope -ne "session:map") { throw "bad round trip" }
[ColonyLink.Link]::CheckFreshness()
[ColonyLink.Link]::Check("fresh", "session:map")
Assert-ColonyRejection { [ColonyLink.Link]::Check("first", "session:map") }
Assert-ColonyRejection { [ColonyLink.Link]::Check("fresh", "another:map") }
foreach ($bad in @(
    '{"cmd":"draft","args":[]}',
    '{"cmd":"move","args":{"requestId":"not allowed"}}',
    '{"cmd":"move","args":{"preview":"true"}}',
    '{"cmd":"draft","lookOnly":"false"}',
    '{"cmd":"move","cmds":[{"cmd":"status"}]}',
    '{"cmds":[{"cmd":"food"},{"cmd":"move","x":77}]}',
    '{"cmd":"things","group":"items"}',
    '{"cmds":[{"cmd":"status","scope":"nested"}]}',
    '{"cmds":[{"cmd":"draft","args":{"requestId":"same"}},{"cmd":"move","args":{"requestId":"same"}}]}'
    '{"cmd":"status","scope":0}'
)) { Assert-ColonyRejection { [ColonyLink.Server]::Parse($bad) } }
'Order parser, scope and duplicate checks passed'
