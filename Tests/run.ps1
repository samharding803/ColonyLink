# Offline checks only. Use a fresh PowerShell process per C# harness so test doubles cannot leak between suites.
$ErrorActionPreference = 'Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    foreach ($file in Get-ChildItem Tools,Tests -Recurse -File -Filter '*.js') {
        node --check $file.FullName
        if ($LASTEXITCODE) { throw "Syntax error in $($file.FullName)" }
    }
    node --test Tests/*.test.js
    if ($LASTEXITCODE) { throw "Node tests failed" }
    node Tests/replay.js
    if ($LASTEXITCODE) { throw "Replay failed" }
    foreach ($suite in 'planning','reports','nutrition','orders','receipts','resources','planners','approval','layout') {
        pwsh -NoProfile -File (Join-Path $PSScriptRoot "$suite.ps1")
        if ($LASTEXITCODE) { throw "$suite checks failed" }
    }
} finally {
    Pop-Location
}
