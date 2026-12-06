# Replay the ratios from the retained counters. Each row is one HTTP window.
param([Parameter(Mandatory)][string]$Evidence, [switch]$PassThru)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$data = Get-Content $Evidence -Raw | ConvertFrom-Json
if ($data.source -notmatch '^[a-f0-9]{40}$' -or $data.runs.Count -ne 6) { throw 'Invalid source or incomplete matrix' }
function Sum($rows, $name) {
    if (!$rows) { return 0 }
    ($rows | Measure-Object -Property $name -Sum).Sum
}
function Hits($rows, $source) {
    Sum @($rows | Where-Object source -eq $source) count
}
function Median($values) { ($values | Sort-Object)[1] }
$rows = foreach ($n in 1,8) {
    $runs = @($data.runs | Where-Object { $_.replay.associations -eq $n })
    if ((($runs.run | Sort-Object) -join ',') -ne '1,2,3') { throw "Incomplete graph $n" }
    foreach ($run in $runs) {
        $d = $run.cumulativeDrain
        $count = (1 + 3 * (80 + 300)) * $run.run
        $expected = $count * 0.000075d
        if ($d.failures.Count -or $d.logCount -ne $count -or [decimal]$d.ledgerDebit -ne $expected -or
            [decimal]$d.logCost -ne $expected -or [decimal]$d.spent -ne $expected -or
            [decimal]$d.balance -ne ([decimal]$d.credits - $expected)) { throw 'Incomplete settlement' }
        if ((($run.traffic.endpoint | Sort-Object) -join ',') -ne 'chat-json,responses-json,standard-sse') {
            throw 'Missing endpoint'
        }
        if ((Sum $run.first.groups count) -ne 2 -or
            ($run.run -eq 1 -and (Hits $run.first.groups loader) -ne 1)) { throw 'Missing startup control' }
        foreach ($stage in 'warm','redis','adapter','generation','loader','copy','snapshot','encode','decode') {
            $per = $run.replay.$stage.per
            if ($per.count -le 0 -or $per.wallUs -le 0 -or $per.cpuUs -le 0 -or $per.bytes -le 0) {
                throw "Invalid replay stage $stage"
            }
        }
        if ((Hits $run.replay.redis.groups redis) -ne 1500 -or $run.replay.adapter.per.count -ne 1500 -or
            $run.replay.redis.groups[0].redisReadUs -le 0) { throw 'Invalid calibration' }
        foreach ($case in $run.traffic) {
            $g = $case.window.groups
            $t = $case.window.totals
            $calls = Sum $g count
            if ($case.errors -ne 0 -or $case.requests -ne 300 -or $case.concurrency -ne 4 -or $case.warmup -ne 80 -or
                $calls -ne 600 -or @($g | Where-Object { $_.associations -ne $n -or $_.count -le 0 -or
                    $_.lookupUs -lt $_.copyUs -or ($_.source -eq 'redis' -and ($_.decodeUs -le 0 -or $_.redisReadUs -le 0)) -or
                    $_.source -notin 'local','redis','loader','joined' -or $_.copyBytes -le 0 -or $_.copyUs -le 0 }).Count -or
                $case.meanMs -le 0 -or $t.cpuUs -le 0 -or $t.bytes -le 0) { throw 'Invalid HTTP window' }
            [pscustomobject]@{
                models=$n; run=$run.run; endpoint=$case.endpoint
                callsPerRequest=$calls/$case.requests
                local=Hits $g local; redis=Hits $g redis; joined=Hits $g joined; loader=Hits $g loader
                meanMs=$case.meanMs; cpuUs=$t.cpuUs/$case.requests; bytes=$t.bytes/$case.requests
                lookupUs=(Sum $g lookupUs)/$calls; copyUs=(Sum $g copyUs)/$calls; copyBytes=(Sum $g copyBytes)/$calls
                copyTimePct=100*(Sum $g copyUs)/($case.meanMs*1000*$case.requests)
                copyBytesPct=100*(Sum $g copyBytes)/$t.bytes
                estimatedCopyCpuPct=100*$run.replay.copy.per.cpuUs*$calls/$t.cpuUs
            }
        }
    }
}
if ($PassThru) { return $rows }
$rows | Format-Table models,run,endpoint,callsPerRequest,local,redis,joined,loader,meanMs,cpuUs,bytes -AutoSize |
    Out-String -Width 200 | Write-Host
$rows | Format-Table models,run,endpoint,lookupUs,copyUs,copyBytes,
    @{n='time %';e={$_.copyTimePct.ToString('F4')}},
    @{n='bytes %';e={$_.copyBytesPct.ToString('F4')}},
    @{n='estimated CPU %';e={$_.estimatedCopyCpuPct.ToString('F4')}} -AutoSize |
    Out-String -Width 200 | Write-Host
foreach ($n in 1,8) {
    $runs = @($data.runs | Where-Object { $_.replay.associations -eq $n })
    Write-Host "Associated model count $n, median of three sequential batch means"
    $stages = foreach ($stage in 'warm','redis','adapter','generation','loader','copy','snapshot','encode','decode') {
        $per = @($runs | ForEach-Object { $_.replay.$stage.per })
        [pscustomobject]@{ stage=$stage; wallUs=Median $per.wallUs; cpuUs=Median $per.cpuUs; bytes=Median $per.bytes }
    }
    $stages | Format-Table -AutoSize | Out-String | Write-Host
}
