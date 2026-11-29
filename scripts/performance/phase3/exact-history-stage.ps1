param([Parameter(Mandatory)][ValidateSet('calibration','candidate')][string]$Stage,
      [Parameter(Mandatory)][ValidateSet('X64','Arm64')][string]$Arch)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$env:PR1778_SETTLE_INPUTS = Join-Path $env:RUNNER_TEMP 'retained'
$env:PR1778_SETTLE_TIERED_JIT = '0'
$env:PR1778_TRACE_GATEWAY_THREADS = '0'
$root = Join-Path $env:RUNNER_TEMP 'logical-history'
$out = Join-Path $root 'phase3-gateway'
$baseline = '96ffd94da1286becc60404858c948824235bea93'
$candidate = '10d9190d52d764a547841c696e4daa8edaca4b61'
$flags = @()
if ($Stage -ceq 'calibration') {
    $candidate = $baseline
    $flags = @('-SameRevisionControl')
}
New-Item -ItemType Directory -Path $root | Out-Null
& ./scripts/qualification/verify-frozen-inputs.ps1 -OutputPath "$root/phase3-input-integrity.json"
& pwsh -NoProfile -File "$PSScriptRoot/run-paired-gateway.ps1" -Profile pressure -Architecture $Arch -BaselineRevision $baseline -CandidateRevision $candidate @flags -InterleavedControl -CalibrateControl -CrossPressureArmOrders -Runs 72 -OutputDirectory $out
if ($LASTEXITCODE -ne 0) { throw 'Pressure workload collection failed' }
& python3 "$PSScriptRoot/check-pressure-arm-orders.py" $out
$orderCode=$LASTEXITCODE
$groups=Get-Content -LiteralPath "$out/pressure-arm-order-results.json" -Raw | ConvertFrom-Json -AsHashtable
$outside=@($groups.comparisons | Where-Object {$_.breaches.Count -gt 0})
$combined=@($outside | Where-Object group -CEQ 'combined')
if ($groups.validatedStreams -ne 864 -or ($orderCode -ne 0) -ne ($outside.Count -gt 0)) { throw 'Incomplete matched order results' }
& pwsh -NoProfile -File "$PSScriptRoot/check-gateway-budgets.ps1" -Profile pressure -CalibrateControl -InterleavedControl -CrossPressureArmOrders -CrossPressureRuns 72 -EvidenceDirectory $out
$workingCode=$LASTEXITCODE
if (($workingCode -ne 0) -ne ($combined.Count -gt 0)) { throw 'Raw and official combined budgets disagree' }
# "original" means the original observation timing with no JIT delay.
& python3 "$PSScriptRoot/extended-cpu.py" $out original
$cpuCode=$LASTEXITCODE
$cpu=Get-Content -LiteralPath "$out/continuous-cpu-budgets.json" -Raw | ConvertFrom-Json -AsHashtable
if ($cpu.windows -ne 864 -or $cpu.validatedProcesses -ne 216 -or $cpu.waits -ne 0 -or $cpuCode -notin 0,3 -or ($cpuCode -eq 3) -ne ($cpu.failed.Count -gt 0)) { throw 'Incomplete contiguous CPU evidence' }
$prior=Get-Content -LiteralPath "$env:PR1778_SETTLE_INPUTS/summary.json" -Raw | ConvertFrom-Json -AsHashtable
$current=Get-Content -LiteralPath "$out/summary.json" -Raw | ConvertFrom-Json -AsHashtable
$models=@($prior,$current | ForEach-Object { @($_.bindings.cpuTopology | Where-Object { $_ -match '^\s*Model name:' })[0].Trim() })
$passed=$workingCode -eq 0 -and $orderCode -eq 0 -and $cpuCode -eq 0
[ordered]@{stage=$Stage;architecture=$Arch;originalCpuModel=$models[0];currentCpuModel=$models[1];validatedStreams=864;logicalHistories=12;
 orderedGroups=@('combined','original','reversed');outsideWorkingGroups=$outside.Count;outsideInclusiveCpuGroups=$cpu.failed.Count;allBudgetsPassed=$passed} | ConvertTo-Json | Set-Content "$out/logical-history-result.json"
if (!$passed) { throw 'At least one original working or additional inclusive CPU budget was exceeded' }
