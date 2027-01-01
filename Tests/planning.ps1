$ErrorActionPreference = 'Stop'
Add-Type -Path "$PSScriptRoot/../Source/Core/Planning.cs"
function Assert-PlanningValue($Actual, $Expected) {
    if ($Actual -ne $Expected) { throw "Expected $Expected, got $Actual" }
}
Assert-PlanningValue ([ColonyLink.Planning]::Score('material', 500, 2, 5, 10, 800)) 50
Assert-PlanningValue ([ColonyLink.Planning]::Score('silver', 500, 2, 5, 10, 800)) 100
Assert-PlanningValue ([ColonyLink.Planning]::Score('hour', 500, 2, 5, 10, 800)) 250
Assert-PlanningValue ([ColonyLink.Planning]::Score('least', 500, 2, 5, 10, 800)) -20
Assert-PlanningValue ([ColonyLink.Planning]::Score('fastest', 500, 2, 5, 10, 800)) -4
Assert-PlanningValue ([ColonyLink.Planning]::Cycles(0, 500)) 0
Assert-PlanningValue ([ColonyLink.Planning]::Shortfall(200, 0, 200)) 400
Assert-PlanningValue ([ColonyLink.Planning]::Shortfall(200, 1500, 500)) 0
'Planning checks passed'
