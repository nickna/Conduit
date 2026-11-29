param(
    [Parameter(Mandatory)][ValidateSet('original','settled','candidate')][string]$Stage,
    [Parameter(Mandatory)][ValidateSet('X64','Arm64')][string]$Arch
)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$false
$env:PR1778_SETTLE_INPUTS=Join-Path $env:RUNNER_TEMP 'retained'
$env:PR1778_SETTLE_TIERED_JIT=if ($Stage -ceq 'original') {'0'} else {'1'}
$env:PR1778_TRACE_GATEWAY_THREADS='0'
$stageDir=Join-Path $env:RUNNER_TEMP $Stage
$out=Join-Path $stageDir 'phase3-gateway'
$base='96ffd94da1286becc60404858c948824235bea93'
$pr='10d9190d52d764a547841c696e4daa8edaca4b61'
$revision=if ($Stage -ceq 'candidate') {$pr} else {$base}
$modeArgs=@()
if ($Stage -cne 'candidate') { $modeArgs=@('-SameRevisionControl') }
New-Item -ItemType Directory -Path $stageDir | Out-Null
& ./scripts/qualification/verify-frozen-inputs.ps1 -OutputPath "$stageDir/phase3-input-integrity.json"
& pwsh -NoProfile -File "$PSScriptRoot/run-paired-gateway.ps1" -Profile pressure -Architecture $Arch -BaselineRevision $base -CandidateRevision $revision @modeArgs -InterleavedControl -CalibrateControl -CrossPressureArmOrders -Runs 24 -OutputDirectory $out
if ($LASTEXITCODE -ne 0) { throw "Pressure collection failed during $Stage" }
& python3 "$PSScriptRoot/check-pressure-arm-orders.py" $out
$orderCode=$LASTEXITCODE
$orders=Get-Content -LiteralPath "$out/pressure-arm-order-results.json" -Raw | ConvertFrom-Json -AsHashtable
$outside=@($orders.comparisons | Where-Object { $_.breaches.Count -gt 0 })
$combined=@($outside | Where-Object group -CEQ 'combined')
if ($orders.validatedStreams -ne 288 -or ($orderCode -ne 0) -ne ($outside.Count -gt 0)) { throw 'Incomplete arm-order comparisons' }
& pwsh -NoProfile -File "$PSScriptRoot/check-gateway-budgets.ps1" -Profile pressure -CalibrateControl -InterleavedControl -CrossPressureArmOrders -EvidenceDirectory $out
$budgetCode=$LASTEXITCODE
if (($budgetCode -ne 0) -ne ($combined.Count -gt 0)) { throw 'Official budget checker disagrees with raw comparisons' }
& python3 "$PSScriptRoot/extended-cpu.py" $out $Stage
$cpuCode=$LASTEXITCODE
$inclusive=Get-Content -LiteralPath "$out/continuous-cpu-budgets.json" -Raw | ConvertFrom-Json -AsHashtable
if ($cpuCode -notin 0,3 -or ($cpuCode -eq 3) -ne ($inclusive.failed.Count -gt 0)) { throw 'Incomplete inclusive CPU evidence' }
$passed=$budgetCode -eq 0 -and $orderCode -eq 0 -and $cpuCode -eq 0
[ordered]@{stage=$Stage;architecture=$Arch;allBudgetsPassed=$passed;originalBudgetExit=$budgetCode;orderExit=$orderCode;continuousCpuExit=$cpuCode} | ConvertTo-Json | Set-Content "$out/settling-result.json"
if ($Stage -cne 'original' -and !$passed) { throw "Existing or additional CPU budgets exceeded during $Stage" }
Write-Host "$Arch $Stage recorded. All budgets passed = $passed"
exit 0
