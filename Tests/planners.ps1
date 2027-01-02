$ErrorActionPreference = 'Stop'
Add-Type -Path "$PSScriptRoot/../Source/Reports/PlannerMath.cs"
function Assert-PlanValue($Actual, $Expected) {
    if ($Actual -ne $Expected) { throw "Expected [$Expected], got [$Actual]" }
}

# Planned orders do not count as completed work or require another blueprint.
Assert-PlanValue ([ColonyLink.PlannerMath]::Unordered(16, 4, 9)) 3
Assert-PlanValue ([ColonyLink.PlannerMath]::Unordered(16, 0, 16)) 0
Assert-PlanValue ([ColonyLink.PlannerMath]::Unordered(16, 16, 0)) 0

# A roof alone does not make an enclosed freezer. An unknown grid margin calls
# for a connection check, not an assumed power shortfall.
Assert-PlanValue ([ColonyLink.PlannerMath]::Enclosed($true, 0)) $false
Assert-PlanValue ([ColonyLink.PlannerMath]::Enclosed($false, 1)) $false
Assert-PlanValue ([ColonyLink.PlannerMath]::Enclosed($false, 0)) $true
Assert-PlanValue ([ColonyLink.PlannerMath]::CropCells(1.6, 8, 0.55)) 24
Assert-PlanValue ([ColonyLink.PlannerMath]::CropCells(2, 5, 0.5)) 20
$points = [System.ValueTuple[int,int][]]@([ValueTuple]::Create(5,4),[ValueTuple]::Create(1,4),[ValueTuple]::Create(2,4),[ValueTuple]::Create(2,5))
$runs = @([ColonyLink.PlannerMath]::Runs($points))
Assert-PlanValue ($runs.Count) 3
Assert-PlanValue ($runs[0] -join ',') '1,4,2,4'
Assert-PlanValue ($runs[1] -join ',') '5,4,5,4'
Assert-PlanValue ([ColonyLink.PlannerMath]::RequiresGenerator(2, $null, 200)) $false
Assert-PlanValue ([ColonyLink.PlannerMath]::RequiresGenerator(0, $null, 200)) $true
Assert-PlanValue ([ColonyLink.PlannerMath]::RequiresGenerator(0, $null, 0)) $false
Assert-PlanValue ([ColonyLink.PlannerMath]::RequiresGenerator(1, 199, 200)) $true
Assert-PlanValue ([ColonyLink.PlannerMath]::RequiresGenerator(1, 200, 200)) $false

# Saturation reduces the current learning rate. Never promise an ETA at zero.
Assert-PlanValue ([ColonyLink.PlannerMath]::WorkHours(1000, 625)) 1.6
Assert-PlanValue ([ColonyLink.PlannerMath]::WorkHours(1000, 125)) 8
Assert-PlanValue ([ColonyLink.PlannerMath]::WorkHours(1000, 0)) $null
Assert-PlanValue ([ColonyLink.PlannerMath]::WorkHours(0, 0)) 0

$gaps = [Collections.Generic.Dictionary[string,int]]::new()
$gaps.Add('WoodLog', 17)
$gaps.Add('ComponentIndustrial', 0)
$gaps.Add('Steel', 12)
Assert-PlanValue ([ColonyLink.PlannerMath]::Gather($gaps) -join ', ') 'source about 12 Steel, source about 17 WoodLog'
'Planner calculations passed'
