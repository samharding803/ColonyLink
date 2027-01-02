$ErrorActionPreference='Stop'
Add-Type -Path (Join-Path $PSScriptRoot '../Source/Build/LayoutGeometry.cs')
foreach ($w in 4..9) { foreach ($h in 4..9) { foreach ($mode in 'pair','quad','wind') {
    $quad=$mode -ne 'pair'
    $wind=$mode -eq 'wind'
    $shape=[ColonyLink.LayoutGeometry]::new(($quad ? 'quad' : 'pair'),$w,$h,$wind)
    $grid=$shape.Drawing().Split([char]10)
    [Array]::Reverse($grid)
    $east=$shape.Width-1
    $north=$shape.Height-1
    $hall=$w+2
    if ($east -ne 2*$w+($quad ? 4 : 2) -or $north -ne ($quad ? 2*$h+2 : $h+1)) {throw 'Wrong dimensions'}
    $counts=@{}
    foreach ($p in $shape.Parts) {
        $counts[$p.Def]++
        if ($p.Def -eq 'SimpleResearchBench' -and $grid[$p.Z-1][$p.X+1] -ne '.') {throw 'Workbench inaccessible'}
        if ($p.Def -eq 'Cooler' -and ($p.Rot -ne 1 -or $p.X -ne $east -or $grid[$p.Z][$east-1] -ne '.')) {throw 'Cooler orientation'}
        if ($p.Def -eq 'PowerConduit' -and ($p.X -ne $east+2 -or $p.Z -lt $shape.CoolerZ -or $p.Z -gt $shape.CoolerZ+16)) {throw 'Disconnected conduit'}
        if ($p.Def -eq 'WindTurbine' -and ($grid[$p.Z][$p.X-1] -ne '|' -or $p.Z -ne $shape.CoolerZ+8*$p.Rot)) {throw 'Generator connection'}
    }
    if ($counts.Door -ne ($quad ? 6 : 2) -or $counts.Bed -ne 1 -or $counts.Shelf -ne 1 -or
        [int]$counts.Cooler -ne [int]$quad -or [int]$counts.SimpleResearchBench -ne [int]$quad) {throw 'Missing parts'}
    if ([int]$counts.PowerConduit -ne 17*[int]$wind -or [int]$counts.WindTurbine -ne 2*[int]$wind) {throw 'Power system'}
    for ($z=0;$z -le $north;$z++) { for ($x=0;$x -le $east;$x++) {
        $c=$grid[$z][$x]
        $wall=$x -eq 0 -or $x -eq $east -or $z -eq 0 -or $z -eq $north -or $x -eq $w+1 -or
            ($quad -and ($x -eq $hall+1 -or ($z -eq $h+1 -and $x -ne $hall)))
        if ($wall -ne '#+C'.Contains($c)) {throw "Wrong partition $mode $w x $h at $x,$z"}
        if (!$quad -and $x -eq $w+1 -and $c -ne '#') {throw 'Shared wall'}
        if ($quad -and $x -eq $hall -and $c -ne (($z -in 0,$north) ? '+' : '.')) {throw 'Hall blocked'}
    }}
    if ($quad) {
        foreach ($z in $shape.CoolerZ,($shape.CoolerZ+$h+1)) {
            if ($grid[$z][$hall-1] -ne '+' -or $grid[$z][$hall+1] -ne '+') {throw 'Missing doorway'}
        }
    }
}}}
foreach ($bad in @(@('pair',3,6,$false),@('quad',5,10,$true),@('pair',5,6,$true),@('other',5,6,$false))) {
    try { [ColonyLink.LayoutGeometry]::new($bad[0],$bad[1],$bad[2],$bad[3]); throw 'Accepted invalid layout' }
    catch [ArgumentException] {}
}
'108 layout configurations and invalid inputs passed'

if ($env:RIMWORLD_LAYOUT_REFS) {
    foreach ($name in 'UnityStubs','Assembly-CSharp') {
        [void][Reflection.Assembly]::LoadFrom((Join-Path $env:RIMWORLD_LAYOUT_REFS "$name.dll"))
    }
    $size=[Verse.IntVec2]::new(7,2)
    $shape=[ColonyLink.LayoutGeometry]::new('quad',5,6,$true)
    $paths=@{}
    foreach ($part in $shape.Parts | Where-Object Def -eq 'WindTurbine') {
        $r=[Verse.Rot4]::new($part.Rot)
        $p=[Verse.IntVec3]::new(100+$part.X+3,0,100+$part.Z+$part.Rot/2)
        $rect=[Verse.GenAdj]::OccupiedRect($p,$r,$size)
        if ($rect.minX -ne 100+$part.X -or $rect.minZ -ne 100+$part.Z) { throw 'Unexpected turbine origin' }
        foreach ($cell in [RimWorld.WindTurbineUtility]::CalculateWindCells($p,$r,$size)) {
            $key="$($cell.x),$($cell.z)"
            $paths[$key]++
            foreach ($other in $shape.Parts) {
                if ($cell.x -ge 100+$other.X -and $cell.x -lt 100+$other.X+$other.Width -and
                    $cell.z -ge 100+$other.Z -and $cell.z -lt 100+$other.Z+$other.Height) { throw 'Obstructed wind path' }
            }
        }
    }
    if (@($paths.Values | Where-Object { $_ -eq 2 }).Count -ne 42) { throw 'Unexpected clearance overlap' }
    'RimWorld wind paths confirmed with 42 shared cells'
}
if ($env:RIMWORLD_LAYOUT_REFS) {
    $source = Get-Content (Join-Path $PSScriptRoot '../Source/Build/WindSpacing.cs') -Raw
    $refs = @('System.Collections','System.Linq','System.Runtime','System.Runtime.Extensions',
        "$env:RIMWORLD_LAYOUT_REFS/Assembly-CSharp.dll","$env:RIMWORLD_LAYOUT_REFS/UnityStubs.dll")
    Add-Type -CompilerOptions "/nowarn:1701" -ReferencedAssemblies $refs -TypeDefinition ($source + @"
namespace ColonyLink {
    static class Kit { public static bool Seen(Thing t) => throw new NotSupportedException(); }
    public static class WindRegression {
        public static void Run() {
            var size = new IntVec2(7,2);
            foreach (bool east in new[] { true, false }) {
                var a = new WindSpacing.Site(new IntVec3(107,0,96),new Rot4(east ? 1:0),size);
                foreach (int gap in new[] {12,13,17}) {
                    var b = new WindSpacing.Site(new IntVec3(east ? 107+gap:107,0,east ? 96:96+gap),new Rot4(east ? 3:2),size);
                    bool blocked = false;
                    try { WindSpacing.CheckPair(a,b); } catch (ArgumentException) { blocked=true; }
                    if (blocked != (gap==12)) throw new Exception("Wrong facing clearance at "+gap);
                }
            }
        }
    }
}
"@)
    [ColonyLink.WindRegression]::Run()
    'Facing wind turbine regression passed at 12, 13 and 17 tiles on both axes'
}
