$ErrorActionPreference='Stop'
$root=(& git rev-parse --show-toplevel).Trim()
$driver=Join-Path $root 'scripts/qualification/run-matched.ps1'
foreach($path in $driver,(Join-Path $root 'scripts/performance/phase3/run-paired-gateway.ps1')){
 $errors=$null
 [void][Management.Automation.Language.Parser]::ParseFile($path,[ref]$null,[ref]$errors)
 if($errors){throw ($errors -join ' ')}
}
$text=Get-Content -Raw -LiteralPath $driver
$start=$text.IndexOf('  $historyRun = if ')
$stop=$text.IndexOf('  foreach($cohort in $order){',$start)
if($start -lt 0 -or $stop -le $start){throw 'Absent scheduler'}
$choose=[scriptblock]::Create($text.Substring($start,$stop-$start))
$tierPlan=Get-Content -Raw (Join-Path $PSScriptRoot 'schedule.json')|ConvertFrom-Json
$tierExperiment=$true; $methodExperiment=$false; $crossPressure=$true; $threeArms=$true; $extendedIsolated=$false
$configuration=@{runs=48}
$cohorts=@('fixed','legacy','candidate'|ForEach-Object{[pscustomobject]@{id=$_}})
$cases=@((Get-Content -Raw (Join-Path $root 'scripts/qualification/pressure-native-catalog.json')|ConvertFrom-Json).cases.id)
for($run=1;$run -le 48;$run++){
 . $choose
 $actual=@(0..3|ForEach-Object{$cases[($_+$historyRun-1)%4]})
 if(($actual -join ',') -cne ($tierVisit.cases -join ',') -or $historyRun -ne $tierVisit.history){throw "Divergent request history: $run"}
}
Write-Output 'Verified 48 production-driver arm orders and all 192 case visits per cohort.'
$tierPlan=Get-Content -Raw (Join-Path $PSScriptRoot 'named-schedule.json')|ConvertFrom-Json
$methodExperiment=$true; $configuration=@{runs=4}
for($run=1;$run -le 4;$run++){
 . $choose
 $actual=@(0..3|ForEach-Object{$cases[($_+$historyRun-1)%4]})
 if($tierVisit.mode -cne 'named' -or ($actual -join ',') -cne ($tierVisit.cases -join ',') -or $historyRun -ne $tierVisit.history){throw "Divergent named history: $run"}
}
Write-Output 'Verified all four independent default-mode named visits.'
