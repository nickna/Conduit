[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('main', 'pressure', 'isolated-standard')][string]$Profile,
    [Parameter(Mandatory)][string]$EvidenceDirectory,
    [switch]$InterleavedControl,
    [switch]$CalibrateControl,
    [switch]$AllIdenticalMixed,
    [ValidateSet(0,100,1000,10000)][int]$IsolatedStandardChunks = 0
)

$ErrorActionPreference = 'Stop'
$hasControl = $Profile -ne 'pressure' -or $InterleavedControl
$pairCount = if ($Profile -in @('pressure', 'isolated-standard') -and $CalibrateControl) { 12 } elseif ($hasControl) { 6 } else { 5 }
if ($CalibrateControl -and !$hasControl) { throw 'Calibration requires a byte-identical control' }
$expectedPairs = @('fixed->candidate')
if ($hasControl) {
    $expectedPairs += 'fixed->legacy', 'legacy->fixed', 'legacy->candidate'
}

$requiredMetrics = @('serverWindowCpuMillisecondsPerValidated')
if ($Profile -eq 'isolated-standard' -and $CalibrateControl) {
    # Every calibrated isolated case scores enough requests per window for p95.
    $requiredMetrics += 'p95Milliseconds'
}

$focusedCase = if ($IsolatedStandardChunks) { "standard-$IsolatedStandardChunks" }
$allIdentical = $false
if ($focusedCase) {
    if ($Profile -ne 'isolated-standard') { throw 'A focused standard SSE check requires the isolated profile' }
    $state = Get-Content -Raw -LiteralPath (Join-Path $EvidenceDirectory 'qualification-state.json') | ConvertFrom-Json
    if ($state.isolatedStandardChunks -ne $IsolatedStandardChunks) { throw 'The focused workload differs from its qualification receipt' }
    $allIdentical = $state.sameRevisionControl -eq $true
    if ($allIdentical -ne ($state.baselineRevision -ceq $state.candidateRevision)) { throw 'Inconsistent source identity in the qualification receipt' }
    if ($allIdentical) { $expectedPairs += 'candidate->fixed', 'candidate->legacy' }
}

if ($AllIdenticalMixed) {
    if ($Profile -ne 'main' -or !$InterleavedControl -or !$CalibrateControl) { throw 'Three identical mixed arms require the calibrated full profile' }
    $state = Get-Content -Raw -LiteralPath (Join-Path $EvidenceDirectory 'qualification-state.json') | ConvertFrom-Json
    if ($state.sameRevisionControl -ne $true -or !$state.baselineRevision -or $state.baselineRevision -cne $state.candidateRevision) {
        throw 'Mixed control requires one source revision for all three arms'
    }
    $allIdentical = $true
    $expectedPairs += 'candidate->fixed', 'candidate->legacy'
}

$reports = switch ($Profile) {
    'main' { 'summary.json'; 'core-summary.json' }
    'pressure' { 'summary.json' }
    'isolated-standard' {
        if ($focusedCase) { 'summary.json' } else {
            'standard-100/summary.json'
            'standard-1000/summary.json'
            'standard-10000/summary.json'
        }
    }
}

$controlBreaches = [Collections.Generic.List[string]]::new()
$candidateBreaches = [Collections.Generic.List[string]]::new()
foreach ($name in $reports) {
    $report = Get-Content -Raw -LiteralPath (Join-Path $EvidenceDirectory $name) | ConvertFrom-Json
    if (!$report.collectionValidated -or !$report.allWorkloadsPassed -or !$report.comparisons.Count) {
        throw "Incomplete performance evidence in $name"
    }

    if ($CalibrateControl -and (!$report.bindings.cpuPlacement.gateway -or !$report.bindings.cpuPlacement.fixture)) {
        throw "Missing CPU placement evidence in $name"
    }

    $byCase = @($report.comparisons | Group-Object case)
    if ($Profile -eq 'isolated-standard') {
        $expectedCase = if ($focusedCase) { $focusedCase } else { Split-Path -Parent $name }
        if ($byCase.Count -ne 1 -or $byCase[0].Name -cne $expectedCase) { throw "Unexpected isolated workload inventory in $name" }
    }

    foreach ($workload in $byCase) {
        $pairs = @($workload.Group | ForEach-Object { "$($_.baseline)->$($_.candidate)" })
        if ($pairs.Count -ne $expectedPairs.Count -or (Compare-Object $pairs $expectedPairs -CaseSensitive)) {
            throw "Incomplete comparison inventory for $($workload.Name) in $name"
        }

        foreach ($comparison in $workload.Group) {
            foreach ($metricName in $requiredMetrics) {
                $value = $comparison.metrics.$metricName
                if ($value.pairs -ne $pairCount -or $value.medianPairedRatio -le 0 -or
                    $value.status -notin @('within-working-threshold', 'outside-working-threshold')) {
                    throw "Incomplete paired $metricName evidence for $($workload.Name) in $name"
                }
            }

            foreach ($metric in $comparison.metrics.PSObject.Properties) {
                if ($metric.Value.status -eq 'outside-working-threshold') {
                    $detail = "$($report.profile) / $($workload.Name) / $($comparison.baseline)->$($comparison.candidate) / $($metric.Name): $($metric.Value.medianPairedRatio)"
                    if (!$allIdentical -and $comparison.candidate -ceq 'candidate') {
                        $candidateBreaches.Add($detail)
                    } else {
                        $controlBreaches.Add($detail)
                    }
                }
            }
        }
    }
}

if ($controlBreaches.Count) {
    $controlBreaches | ForEach-Object { Write-Host "Control: $_" }
    $candidateBreaches | ForEach-Object { Write-Host "Candidate: $_" }
    throw 'Inconclusive performance evidence: an identical-binary control exceeded a working budget.'
}
if ($candidateBreaches.Count) {
    throw ("Candidate exceeded a working budget:" + [Environment]::NewLine + ($candidateBreaches -join [Environment]::NewLine))
}
Write-Output 'Gateway performance comparisons satisfy the working budgets.'
