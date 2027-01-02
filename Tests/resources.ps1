# Test the exact stock and construction arithmetic used by the game collector.
$ErrorActionPreference = 'Stop'
Add-Type -Path "$PSScriptRoot/../Source/Colony/ResourceBudget.cs"
function Assert-ResourceUnits([int]$Actual, [int]$Expected) {
    if ($Actual -ne $Expected) { throw "Expected $Expected resource units, got $Actual" }
}
# No wood in storage, 22 loose and a 140-wood building.
$initial = [ColonyLink.ResourceBudget]::new()
$initial.Stack(22, $false, $false, $false)
$initial.Construction(140, 140)
Assert-ResourceUnits ($initial.Shortfall(0)) 140
Assert-ResourceUnits ($initial.AfterLoose(0)) 118
Assert-ResourceUnits ($initial.ProjectedGap(0)) 118

# At approval time, no loose wood remains and 20 units are delivered.
# Deliveries are already taken off the cost by ThingCountNeeded.
$now = [ColonyLink.ResourceBudget]::new()
$now.Construction(140, 120)
Assert-ResourceUnits $now.Delivered 20
Assert-ResourceUnits $now.RemainingBuild 120
Assert-ResourceUnits ($now.ProjectedGap(0)) 120
$now.Harvest(125.9)
Assert-ResourceUnits $now.PendingHarvest 125
Assert-ResourceUnits ($now.ProjectedGap(0)) 0
Assert-ResourceUnits ($now.Shortfall(0)) 120
Assert-ResourceUnits ($now.ProjectedGap(12)) 7

# Whole reserved stacks and forbidden stacks do not reduce the gap.
$ore = [ColonyLink.ResourceBudget]::new()
$ore.Stack(100,$true,$false,$false)
$ore.Stack(25,$true,$false,$true)
$ore.Stack(8,$false,$false,$true)
$ore.Stack(12,$false,$false,$false)
$ore.Stack(40,$false,$true,$true)
$ore.Stack(50,$true,$true,$false)
Assert-ResourceUnits $ore.Stored 125
Assert-ResourceUnits $ore.Available 100
Assert-ResourceUnits $ore.Loose 20
Assert-ResourceUnits $ore.AvailableLoose 12
Assert-ResourceUnits $ore.Forbidden 90
$ore.Construction(40,30)
$ore.Construction(20,5)
$ore.Mine(25,0.5)
$ore.Mine(20,1)
$ore.Mine(20,0)
Assert-ResourceUnits $ore.PendingMining 32
Assert-ResourceUnits $ore.Delivered 25
Assert-ResourceUnits ($ore.Shortfall(120)) 55
Assert-ResourceUnits ($ore.AfterLoose(120)) 43
Assert-ResourceUnits ($ore.ProjectedGap(120)) 11
Assert-ResourceUnits ($ore.ProjectedGap(0)) 0
$small = [ColonyLink.ResourceBudget]::new()
$small.Harvest(0.75)
$small.Harvest(0.75)
$small.Mine(1,0.6)
$small.Mine(1,0.6)
Assert-ResourceUnits $small.PendingHarvest 1
Assert-ResourceUnits $small.PendingMining 1
'Resource balance checks passed'
