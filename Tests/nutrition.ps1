$ErrorActionPreference = 'Stop'
Add-Type -Path "$PSScriptRoot/../Source/Colony/NutritionBudget.cs"
function Assert-NutritionValue($Actual, $Expected) {
    if ($Actual -ne $Expected) { throw "Expected $Expected, got $Actual" }
}
# Pooled days include eligible, reachable food outside of storage.
$b = [ColonyLink.NutritionBudget]::new(3, 1, 12, 9, 6)
Assert-NutritionValue $b.Days 4
Assert-NutritionValue $b.StoredDays 3
Assert-NutritionValue $b.SharedDays 3
Assert-NutritionValue $b.AfterSpoilageDays 2
Assert-NutritionValue ($b.Gap(1)) 0
Assert-NutritionValue ($b.Gap(15)) 33
Assert-NutritionValue ($b.GapAfterSpoilage(15)) 39
# No human consumers means no estimate. Never invent a number of days.
$empty = [ColonyLink.NutritionBudget]::new(0, 4, 12, 10, 0)
Assert-NutritionValue $empty.Days $null
Assert-NutritionValue $empty.SharedDays $null
Assert-NutritionValue ($empty.Gap(15)) 0
# Empty supply with human consumers is an actual zero.
$urgent = [ColonyLink.NutritionBudget]::new(3, 2, 0, 0, 0)
Assert-NutritionValue $urgent.Days 0
Assert-NutritionValue ($urgent.Gap(3)) 9
'Nutrition checks passed'
