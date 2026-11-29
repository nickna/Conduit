$ErrorActionPreference='Stop'
$repo=(Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
$paths=@('scripts/qualification/run-matched.ps1','scripts/performance/phase3/run-paired-gateway.ps1','scripts/performance/phase3/resource-diagnostic/stage.ps1')
foreach($rel in $paths){
 $errors=$null
 [void][Management.Automation.Language.Parser]::ParseFile((Join-Path $repo $rel),[ref]$null,[ref]$errors)
 if($errors){throw ($errors -join ' ')}
}
$driver=Join-Path $repo $paths[0]
$content=[IO.File]::ReadAllText($driver)
$start=$content.IndexOf('  $historyRun = if ');$end=$content.IndexOf('  foreach($cohort in $order){',$start)
if($start -le 0 -or $end -le $start){throw 'Cold scheduling block missing'}
$schedule=[scriptblock]::Create($content.Substring($start,$end-$start))
$ast=[Management.Automation.Language.Parser]::ParseFile($driver,[ref]$null,[ref]$null)
function Get-Assignment([string]$prefix){
 $match=@($ast.FindAll({param($n) $n -is [Management.Automation.Language.AssignmentStatementAst] -and $n.Extent.Text.StartsWith($prefix)},$true))
 if($match.Count -ne 1){throw "Expected one actual assignment for $prefix"}
 [scriptblock]::Create($match[0].Extent.Text)
}
$chooseCase=Get-Assignment '$case=$cases[($index+'
$chooseStorage=Get-Assignment '$resource=if($resourceMode'
$increment=@($ast.FindAll({param($n)$n -is [Management.Automation.Language.UnaryExpressionAst] -and $n.Extent.Text -ceq '$resourceSlot++'},$true))
if($increment.Count -ne 1){throw 'Physical slot progression missing'}
$next=[scriptblock]::Create($increment[0].Extent.Text)
$ref=Get-Content (Join-Path $PSScriptRoot 'reference.json') -Raw | ConvertFrom-Json
$cases=(Get-Content (Join-Path $repo 'scripts/qualification/pressure-native-catalog.json') -Raw | ConvertFrom-Json).cases.id
$cohorts=@('fixed','legacy','candidate');$crossPressure=$true;$threeArms=$true;$extendedIsolated=$false
foreach($resourceMode in 'slot','role'){
 $configuration=@{runs=if($resourceMode -ceq 'slot'){72}else{24}}
 for($run=1;$run -le $configuration.runs;$run++){
  . $schedule
  $expected=$ref.originalSchedule[$run-1]
  if($historyRun -ne $expected.history -or ($order -join ',') -cne ($expected.arms -join ',')){throw 'Binary order or payload history changed'}
  foreach($cohort in $order){
   . $next
   . $chooseStorage
   $wanted=if($resourceMode -ceq 'slot'){$cohorts[$resourceSlot-1]}else{$cohort}
   if($resource -cne $wanted -or $resourceSlot -notin @(1,2,3)){throw 'Wrong actual storage binding'}
  }
  if($resourceSlot -ne 3){throw 'Missing execution slot'}
  $sequence=foreach($index in 0..3){. $chooseCase; $case}
  if(($sequence -join ',') -cne ($expected.cases -join ',')){throw 'Case order changed'}
 }
}
Write-Output 'Verified the actual PowerShell 72/24 schedules, resource assignments and all 12 original logical histories.'
