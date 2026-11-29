param([Parameter(Mandatory)][ValidateSet('slot','role')][string]$Mode)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$false
$phase=Split-Path $PSScriptRoot
$runs=if($Mode -ceq 'slot'){72}else{24}
$env:PR1778_SETTLE_INPUTS=Join-Path $env:RUNNER_TEMP 'retained'
$env:PR1778_SETTLE_TIERED_JIT='0'
$env:PR1778_TRACE_GATEWAY_THREADS='0'
$env:PR1778_PRESSURE_RESOURCE_MODE=$Mode
$base='96ffd94da1286becc60404858c948824235bea93'
$root=Join-Path $env:RUNNER_TEMP "resource-$Mode"
$out=Join-Path $root 'phase3-gateway'
New-Item -ItemType Directory -Path $root | Out-Null
& ./scripts/qualification/verify-frozen-inputs.ps1 -OutputPath "$root/phase3-input-integrity.json"
& pwsh -NoProfile -File "$phase/run-paired-gateway.ps1" -Profile pressure -Architecture X64 -BaselineRevision $base -CandidateRevision $base -SameRevisionControl -InterleavedControl -CalibrateControl -CrossPressureArmOrders -Runs $runs -OutputDirectory $out
if($LASTEXITCODE -ne 0){throw 'Cold collection or frozen financial validation failed'}
& python3 -B "$phase/settle-inputs.py" verify $env:PR1778_SETTLE_INPUTS $out same
if($LASTEXITCODE -ne 0){throw 'Registered publication binding failed'}
& python3 -B "$PSScriptRoot/evidence.py" $out $env:PR1778_SETTLE_INPUTS "$root/resource-accounting.json"
if($LASTEXITCODE -ne 0){throw 'Physical resource and provenance accounting failed'}
& python3 -B "$phase/check-pressure-arm-orders.py" $out
$order=$LASTEXITCODE
$working=Get-Content -LiteralPath "$out/pressure-arm-order-results.json" -Raw|ConvertFrom-Json -AsHashtable
$outside=@($working.comparisons|Where-Object {$_.breaches.Count -gt 0})
if($working.validatedStreams -ne 12*$runs -or $working.comparisons.Count -ne 72 -or ($order -ne 0) -ne ($outside.Count -gt 0)){throw 'Incomplete original/reversed/combined working results'}
& pwsh -NoProfile -File "$phase/check-gateway-budgets.ps1" -Profile pressure -CalibrateControl -InterleavedControl -CrossPressureArmOrders -CrossPressureRuns $runs -EvidenceDirectory $out
$combined=$LASTEXITCODE
if(($combined -ne 0) -ne (@($outside|Where-Object group -ceq 'combined').Count -gt 0)){throw 'Official combined scorer differs'}
& python3 -B "$phase/extended-cpu.py" $out original
$continuous=$LASTEXITCODE
$cpu=Get-Content -LiteralPath "$out/continuous-cpu-budgets.json" -Raw|ConvertFrom-Json -AsHashtable
if($cpu.windows -ne 12*$runs -or $cpu.validatedProcesses -ne 3*$runs -or $cpu.waits -ne 0 -or $cpu.comparisons.Count -ne 72 -or $continuous -notin 0,3 -or ($continuous -ne 0) -ne ($cpu.failed.Count -gt 0)){throw 'Incomplete unchanged contiguous CPU results'}
$passed=($order -eq 0 -and $continuous -eq 0 -and $combined -eq 0)
[ordered]@{stage='calibration';mode=$Mode;architecture='X64';repetitions=$runs;logicalHistories=12;validatedStreams=12*$runs;
    fullyVerified=$true;allBudgetsPassed=$passed;outsideWorkingGroups=$outside.Count;outsideInclusiveCpuGroups=$cpu.failed.Count;
    scheduleReference='15306749011';financialAttribution='Per-process exact SQL ledger changes and logged rows, globally unique per-request wire IDs settled on the assigned Redis database'}|
    ConvertTo-Json |Set-Content "$out/logical-history-result.json" -Encoding utf8NoBOM
"verified=true"|Out-File -FilePath $env:GITHUB_OUTPUT -Encoding utf8 -Append
if(!$passed){throw 'An original working or contiguous CPU budget was exceeded'}
