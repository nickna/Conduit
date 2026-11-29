$ErrorActionPreference='Stop'
$root=(& git rev-parse --show-toplevel).Trim()
$driver=Join-Path $root 'scripts/qualification/run-matched.ps1'
foreach($file in $driver,(Join-Path $root 'scripts/performance/phase3/run-paired-gateway.ps1')){
 $parseErrors=$null
 [void][Management.Automation.Language.Parser]::ParseFile($file,[ref]$null,[ref]$parseErrors)
 if($parseErrors){throw ($parseErrors -join ' ')}
}
$t=Get-Content -Raw -LiteralPath $driver
$start=$t.IndexOf('  $historyRun = if ')
$stop=$t.IndexOf('  foreach($cohort in $order){',$start)
if($start -lt 0 -or $stop -le $start){throw 'Actual scheduler missing'}
$choose=[scriptblock]::Create($t.Substring($start,$stop-$start))
$tierPlan=Get-Content -Raw (Join-Path $PSScriptRoot 'schedule.json')|ConvertFrom-Json
$registeredOrder=$true
$armBoundary=$true
$crossPressure=$true
$threeArms=$true
$extendedIsolated=$false
$configuration=@{runs=12}
$cohorts=@('fixed','legacy','candidate'|ForEach-Object{[pscustomobject]@{id=$_}})
$cases=@((Get-Content -Raw (Join-Path $root 'scripts/qualification/pressure-native-catalog.json')|ConvertFrom-Json).cases.id)
foreach($mode in 'plain','trace'){
 $tierExperiment=$methodExperiment=$mode -ceq 'trace'
 foreach($visit in $tierPlan){$visit.mode=if($methodExperiment){'named'}else{'default'}}
 for($run=1;$run -le 12;$run++){
  . $choose
  $actual=@(0..3|ForEach-Object{$cases[($_+$historyRun-1)%4]})
  if(($actual -join ',') -cne ($tierVisit.cases -join ',')){throw "Divergent cold workloads in $mode run $run"}
 }
}
$tierPlan[0].arms=@('fixed','legacy','candidate')
$run=1
$rejected=$false
try{. $choose}catch{if($_ -match 'Arm order differs'){$rejected=$true}else{throw}}
if(!$rejected){throw 'Driver accepted a false source order'}
# The legacy tier regression reads the same actual scheduler with its original 48 and 4 visits.
& (Join-Path $PSScriptRoot '../tier-diagnostic/test-driver.ps1')
Write-Output 'Verified all 24 ARM triplets and rejected a mismatched role order.'
