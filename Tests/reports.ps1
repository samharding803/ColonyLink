$ErrorActionPreference = 'Stop'
Add-Type -Path "$PSScriptRoot/../Source/Reports/ReportMath.cs"
function Assert-ReportValue($Actual, $Expected) {
    if ($Actual -ne $Expected) { throw "Expected [$Expected], got [$Actual]" }
}

# 2.5 years old, next threshold at age 3. Values are estimates under the current rate.
Assert-ReportValue ([ColonyLink.ReportMath]::DaysUntil(9000000, 3, 4, 3600000, 60000)) 7.5
Assert-ReportValue ([ColonyLink.ReportMath]::DaysUntil(9000000, 3, 2, 3600000, 60000)) 15
Assert-ReportValue ([ColonyLink.ReportMath]::DaysUntil(9000000, 3, 0, 3600000, 60000)) $null
Assert-ReportValue ([ColonyLink.ReportMath]::DaysUntil(10800000, 3, 4, 3600000, 60000)) $null
Assert-ReportValue ([ColonyLink.ReportMath]::DaysUntil(9000000, 3, [double]::NaN, 3600000, 60000)) $null

# A 200 W net deficit empties a 100 Wd battery in 12 game hours.
Assert-ReportValue ([ColonyLink.ReportMath]::BatteryHours(100, -200)) 12
Assert-ReportValue ([ColonyLink.ReportMath]::BatteryHours(0, -200)) 0
Assert-ReportValue ([ColonyLink.ReportMath]::BatteryHours(100, 0)) $null
Assert-ReportValue ([ColonyLink.ReportMath]::BatteryHours(100, 20)) $null
Assert-ReportValue ([ColonyLink.ReportMath]::BatteryHours(-1, -200)) $null
'Report calculations passed'
