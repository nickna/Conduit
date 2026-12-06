# Run only via run.ps1 in a clean lab shell. Uses loopback ports and disposable containers.
param([Parameter(Mandatory)][string]$Work, [Parameter(Mandatory)][string]$Out,
      [ValidateSet(1,8)][int]$Associations, [int]$Runs=3, [int]$Requests=300, [int]$Warmup=80)
$ErrorActionPreference = 'Stop'
foreach ($port in 28068,28069) {
    $socket = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, $port)
    try { $socket.Start() } finally { $socket.Stop() }
}
$pgImage = 'postgres:16.15@sha256:f9a7b9ebf6f56201f949db745e47bc423c0f0f8294bafe991cc10bf74b029657'
$redisImage = 'redis:7.4.2-alpine@sha256:02419de7eddf55aa5bcf49efb74e88fa8d931b4d77c07eff8a6b2144472b6952'
$env:ASPNETCORE_ENVIRONMENT = 'Production'
$env:ASPNETCORE_URLS = 'http://127.0.0.1:28068'
$env:CONDUIT_NATIVE_PROVIDER_URL = 'http://127.0.0.1:28069'
$env:CONDUIT_MASTER_KEY = 'phase2-fixture-master-key-32-bytes-only'
$env:CONDUIT_API_TO_API_BACKEND_AUTH_KEY = 'phase2-fixture-backend-key-32-bytes-only'
$env:CONDUIT_MIGRATION_MODE = 'Wait'
$env:ConduitLLM__Messaging__Backend = 'Wolverine'
$env:ConduitLLM__Messaging__Wolverine__AutoProvision = 'false'
$env:CONDUIT_MEDIA_STORAGE_TYPE = 'InMemory'
$env:MediaLifecycle__Enabled = 'false'
$env:CONDUIT_CORE_RATE_LIMIT_MAX_REQUESTS = '1000000'
$env:CONDUIT_CORE_RATE_LIMIT_WINDOW_SECONDS = '60'
$env:Logging__LogLevel__Default = $env:Logging__LogLevel__Microsoft = $env:Logging__LogLevel__ConduitLLM = 'Warning'
$env:OTEL_SDK_DISABLED = 'true'
$env:CONDUIT_EXT_BENCHMARK_API_KEY = 'condt_native_aot_parity'
$env:CONDUIT_ENVIRONMENT = 'pricing-lab'
$env:DATABASE_URL = 'postgresql://phase2:pricing-lab-only@127.0.0.1:25468/phase2_pricing'
$env:REDIS_URL = 'redis://127.0.0.1:26468/0'
if ($env:CONDUIT_NATIVE_DIRECT_DATABASE_CONNECTION_STRING -or $env:CONDUIT_NATIVE_DIRECT_REDIS_CONNECTION_STRING -or
    $env:CONDUIT_REDIS_CONNECTION_STRING -or $env:CONDUIT_NATIVE_FUNCTION_FIXTURE_OWNER) { throw 'Remove environment overrides first' }

function Checked($program, $arguments) {
    & $program @arguments
    if ($LASTEXITCODE) { throw "$program failed ($LASTEXITCODE)" }
}
function Start-HostProcess($dll, $extra, $label, $ready) {
    $options = @{ FilePath='dotnet'; ArgumentList=@("`"$dll`"") + $extra; PassThru=$true
        WorkingDirectory=(Split-Path $dll); RedirectStandardOutput="$dir/$label.log"; RedirectStandardError="$dir/$label.err" }
    if ($IsWindows) { $options.WindowStyle = 'Hidden' }
    $p = Start-Process @options
    $processes.Add($p)
    foreach ($i in 1..240) {
        if ($p.HasExited) { throw "See $dir/$label.log and .err" }
        try { Invoke-WebRequest $ready -TimeoutSec 2 -NoProxy | Out-Null; return $p } catch { Start-Sleep -Milliseconds 500 }
    }
    throw "$label readiness timeout"
}
function Control($command) {
    [IO.File]::WriteAllText("$dir/stage", $command)
    [IO.File]::Move("$dir/stage", "$dir/command")
    if ($command -eq 'stop') { return }
    foreach ($i in 1..2400) {
        if (Test-Path "$dir/reply") {
            $value = Get-Content "$dir/reply" -Raw | ConvertFrom-Json
            Remove-Item -LiteralPath "$dir/reply"
            if ($value.error) { throw $value.error }
            return $value
        }
        if ($gateway.HasExited) { throw 'Gateway exited' }
        Start-Sleep -Milliseconds 50
    }
    throw "Timeout waiting for $command"
}
function Send-Load($endpoint, $phase, $count, $concurrency) {
    $id = "p$Associations-r$run-$endpoint-$phase"
    @{ caseId=$id; baseUrl=$env:ASPNETCORE_URLS; providerUrl=$env:CONDUIT_NATIVE_PROVIDER_URL
       endpoint=$endpoint; requests=$count; concurrency=$concurrency; warmupRequests=0
       chunks=10; chunkCharacters=32; gapMilliseconds=2 } | ConvertTo-Json | Set-Content "$dir/$id.json"
    Checked dotnet @("$Work/Workload/Conduit.Phase0.Workload.dll",'--run',"$dir/$id.json") > "$dir/$id.log"
    $report = Get-Content "$dir/$id.log" -Raw | ConvertFrom-Json
    if (!$report.passed -or $report.measured.requests.Count -ne $count) { throw "Invalid traffic for $id" }
    return $report
}
$processes = [Collections.Generic.List[Diagnostics.Process]]::new()
$containers = [Collections.Generic.List[string]]::new()
$expected = 0
$cases = @('chat-json','standard-sse','responses-json')
New-Item -ItemType Directory $Out | Out-Null
try {
    $pg = Checked docker @('run','-d','--rm','-p','127.0.0.1:25468:5432','-e','POSTGRES_USER=phase2',
        '-e','POSTGRES_PASSWORD=pricing-lab-only','-e','POSTGRES_DB=phase2_pricing',$pgImage)
    $containers.Add($pg)
    $containers.Add((Checked docker @('run','-d','--rm','-p','127.0.0.1:26468:6379',$redisImage)))
    foreach ($i in 1..120) {
        docker exec $pg pg_isready -h 127.0.0.1 -U phase2 -d phase2_pricing *> $null
        if (!$LASTEXITCODE) { break }
        Start-Sleep -Milliseconds 500
    }
    if ($LASTEXITCODE) { throw 'PostgreSQL unavailable' }
    Checked dotnet @("$Work/ConduitLLM.Migrator/ConduitLLM.Migrator.dll") > "$Out/migrate.log"
    Checked dotnet @("$Work/ConduitLLM.GatewayNativeAotTests/ConduitLLM.GatewayNativeAotTests.dll",'--seed') > "$Out/seed.log"
    $sql = Get-Content "$Work/src/scripts/qualification/fixture-controls.sql" -Raw
    if ($Associations -eq 8) {
        $sql += @'
INSERT INTO "Models"
SELECT (jsonb_populate_record(m, jsonb_build_object('Id', -9100-i, 'Name', 'related-'||i))).*
FROM "Models" m CROSS JOIN generate_series(1,7) i WHERE m."Id"=-9004;
INSERT INTO "ModelIdentifiers"
SELECT (jsonb_populate_record(a, jsonb_build_object('Id', -9200-i, 'ModelId', -9100-i, 'Identifier', 'related-'||i))).*
FROM "ModelIdentifiers" a CROSS JOIN generate_series(1,7) i WHERE a."Id"=-9006;
'@
    }
    $sql | docker exec -i $pg psql -X -v ON_ERROR_STOP=1 -U phase2 -d phase2_pricing > "$Out/fixture.log"
    if ($LASTEXITCODE) { throw 'Fixture setup failed' }
    foreach ($run in 1..$Runs) {
        $dir = "$Out/r$run"
        New-Item -ItemType Directory $dir | Out-Null
        $env:PRICING_PROBE_DIRECTORY = $dir
        $provider = Start-HostProcess "$Work/ProviderV2/Conduit.Qualification.ProviderV2.dll" @('--provider','28069') provider "$env:CONDUIT_NATIVE_PROVIDER_URL/health"
        $gateway = Start-HostProcess "$Work/ConduitLLM.Gateway/ConduitLLM.Gateway.dll" @() gateway "$env:ASPNETCORE_URLS/health/ready"
        $identity = Control begin
        $null = Send-Load chat-json first 1 1
        $first = Control end
        $expected++
        $rows = foreach ($i in 0..2) {
            $endpoint = $cases[($i+$run-1)%3]
            $null = Send-Load $endpoint warm $Warmup 4
            $null = Control begin
            $traffic = Send-Load $endpoint measure $Requests 4
            $window = Control end
            $expected += $Warmup + $Requests
            if (($window.groups | Measure-Object -Property count -Sum).Sum -ne 2*$Requests -or
                @($window.groups | Where-Object associations -ne $Associations).Count) {
                throw "Unexpected graph: $($window | ConvertTo-Json -Depth 6)"
            }
            Write-Host "PASS graph $Associations run $run $endpoint"
            [ordered]@{ endpoint=$endpoint; requests=$Requests; concurrency=4; warmup=$Warmup
                clientRuntime=$traffic.runtime.runtime; errors=$traffic.summary.failures
                validatedPerSecond=$traffic.measured.validatedPerSecond
                meanMs=($traffic.measured.requests.fullyValidatedMilliseconds | Measure-Object -Average).Average
                firstContentMs=($traffic.measured.requests.timeToFirstContentMilliseconds | Measure-Object -Average).Average
                p95Ms=$traffic.summary.fullyValidatedMilliseconds.p95
                firstContentP95Ms=$traffic.summary.firstContentMilliseconds.p95
                window=$window }
        }
        Checked dotnet @("$Work/Drain/DrainProbe.dll",'--expected-logs',"$expected",'--output',"$dir/drain.json") > "$dir/drain.log"
        $drain = Get-Content "$dir/drain.json" -Raw | ConvertFrom-Json
        $replay = Control replay
        if ($replay.associations -ne $Associations -or @($replay.redis.groups | Where-Object source -ne redis).Count -or
            $replay.redis.groups[0].redisReadUs -le 0) {
            throw 'Replay did not use the intended graph and distributed path'
        }
        Control stop
        if (!$gateway.WaitForExit(60000) -or $gateway.ExitCode) { throw 'Gateway shutdown failed' }
        $provider.Kill()
        $provider.WaitForExit()
        [ordered]@{ run=$run; identity=$identity; pg=$pgImage; redis=$redisImage; first=$first; traffic=$rows; replay=$replay
            cumulativeDrain=($drain.finalState | Select-Object logCount,logCost,ledgerDebit,spent,credits,balance,failures)
        } | ConvertTo-Json -Depth 12 | Set-Content "$dir/result.json"
    }
} finally {
    foreach ($p in $processes) { if (!$p.HasExited) { $p.Kill(); $p.WaitForExit() }; $p.Dispose() }
    foreach ($id in $containers) { Checked docker @('stop',$id) | Out-Null }
}
