param([Parameter(Mandatory)][ValidateSet('score','trace')][string]$Stage)
$ErrorActionPreference='Stop'
$env:PR1778_RETAINED_ARM=Join-Path $env:RUNNER_TEMP 'retained'
$env:PR1778_TRACE_GATEWAY_THREADS=if ($Stage -ceq 'trace') {'1'} else {'0'}
$stageDir=Join-Path $env:RUNNER_TEMP $Stage
$out=Join-Path $stageDir 'phase3-gateway'
New-Item -ItemType Directory -Path $stageDir | Out-Null
& ./scripts/qualification/verify-frozen-inputs.ps1 -OutputPath "$stageDir/phase3-input-integrity.json"
& ./scripts/performance/phase3/run-paired-gateway.ps1 -Profile pressure -Architecture Arm64 -BaselineRevision '96ffd94da1286becc60404858c948824235bea93' -CandidateRevision '10d9190d52d764a547841c696e4daa8edaca4b61' -Runs 12 -InterleavedControl -CalibrateControl -OutputDirectory $out
& python3 "$PSScriptRoot/arm-replay-inputs.py" complete $env:PR1778_RETAINED_ARM $out
if ($LASTEXITCODE -ne 0) { throw 'Exact input, workload or financial verification failed' }
if ($Stage -ceq 'trace') {
    foreach ($case in 'pressure-standard-fast','pressure-standard-paced') {
        & python3 "$PSScriptRoot/arm-replay-costs.py" $out $case
        if ($LASTEXITCODE -ne 0) { throw "Failed to verify kernel CPU coverage for $case" }
    }
}
