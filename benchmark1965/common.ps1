$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$work = $env:BENCH_OUT
$homeBench = "$env:RUNNER_TEMP/b1965"
$jid = (Get-Content "$homeBench/jit.ref").Trim()
$nid = (Get-Content "$homeBench/native.ref").Trim()
$jitLocalId = docker image inspect --format '{{.Id}}' $jid
$img = 'mcr.microsoft.com/dotnet/sdk:11.0.101'
$probe = "$homeBench/probe/ConduitLLM.GatewayNativeAotTests.dll"
$env:CONDUIT_CORE_RATE_LIMIT_MAX_REQUESTS = '1000000'
$env:CONDUIT_CORE_RATE_LIMIT_WINDOW_SECONDS = '60'
$env:CONDUIT_NATIVE_BENCHMARK_API_KEY = 'condt_' + [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(30)).ToLowerInvariant()
$pg = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
Write-Host "::add-mask::$pg"
Write-Host "::add-mask::$env:CONDUIT_NATIVE_BENCHMARK_API_KEY"
$env:DATABASE_URL="postgresql://postgres:$pg@benchdb:5432/bench"
$env:REDIS_URL='redis://benchredis:6379'
$env:CONDUIT_MIGRATION_MODE='Wait'
$env:ConduitLLM__Messaging__Wolverine__AutoProvision='false'
$env:ASPNETCORE_URLS='http://+:8080'
$env:ASPNETCORE_HTTP_PORTS='8080'
$env:CONDUIT_API_TO_API_BACKEND_AUTH_KEY=$pg
$env:CONDUIT_MASTER_KEY=$pg
$env:Logging__LogLevel__Default='Warning'
$env:CONDUIT_ENABLE_HTTPS_REDIRECTION='false'
$env:OTEL_SDK_DISABLED='true'
$env:BatchSpending__FlushIntervalSeconds='1'
$env:ConduitLLM__Messaging__Backend='Wolverine'
$env:CONDUIT_CUSTOMER_MODE='External'
$extra=@('Logging__LogLevel__Default','CONDUIT_ENABLE_HTTPS_REDIRECTION','OTEL_SDK_DISABLED','BatchSpending__FlushIntervalSeconds','ConduitLLM__Messaging__Backend','CONDUIT_CUSTOMER_MODE','CONDUIT_MASTER_KEY','CONDUIT_API_TO_API_BACKEND_AUTH_KEY')
$extra | ForEach-Object { "$_=$([Environment]::GetEnvironmentVariable($_))" } | Set-Content "$homeBench/private.env"
$envargs=@('DATABASE_URL','REDIS_URL','CONDUIT_MIGRATION_MODE','ConduitLLM__Messaging__Wolverine__AutoProvision','ASPNETCORE_URLS','ASPNETCORE_HTTP_PORTS','CONDUIT_CORE_RATE_LIMIT_MAX_REQUESTS','CONDUIT_CORE_RATE_LIMIT_WINDOW_SECONDS')
$eFlags=foreach($k in $envargs){'--env';$k}
$tag=$Trial
if($tag -notin @('check','warm1','warm2','warm3')){throw 'Unexpected follow-up id'}
$net="b1965net$tag"
$probeDir="$homeBench/$tag-inputs"
if(Test-Path $probeDir){throw 'Keep existing fixture intact'}
docker network create --label conduit.bench=1965 --driver bridge $net | Out-Null
mkdir -m 700 $probeDir
foreach($name in 'nonstream','sse'){
    $cfg=Get-Content -Raw "$PSScriptRoot/provider/gateway-chat-$name.json"|ConvertFrom-Json
    if($name -eq 'nonstream'){$cfg.warmupRequests=3000;$cfg.requests=10000}
    else{$cfg.warmupRequests=600;$cfg.requests=2400}
    $cfg | ConvertTo-Json | Set-Content "$probeDir/gateway-chat-$name.json"
}
$env:POSTGRES_PASSWORD=$pg
function Stop-IsolatedFixture {
    $names = @("b1965relay$tag","b1965provider$tag","b1965redis$tag","b1965db$tag")
    docker stop -t 15 @names | Out-Null
}
docker run -d --cpuset-cpus $env:FIXTURE_CPU --label conduit.bench=1965 --name b1965db$tag --network $net --network-alias benchdb --env POSTGRES_PASSWORD --env POSTGRES_DB=bench --shm-size=256m postgres:16.15
docker run -d --cpuset-cpus $env:FIXTURE_CPU --label conduit.bench=1965 --name b1965redis$tag --network $net --network-alias benchredis redis:7.4.11 redis-server --save '' --appendonly no
docker run -d --cpuset-cpus $env:FIXTURE_CPU --label conduit.bench=1965 --name b1965provider$tag --network $net --network-alias provider -e CONDUIT_NATIVE_PROVIDER_URL=http://127.0.0.1:8081 --mount "type=bind,src=$homeBench/probe,dst=/probe,readonly" $img dotnet /probe/ConduitLLM.GatewayNativeAotTests.dll --mock-provider
docker run -d --cpuset-cpus $env:FIXTURE_CPU --label conduit.bench=1965 --name b1965relay$tag --network container:b1965provider$tag --mount "type=bind,src=$PSScriptRoot/provider/relay.mjs,dst=/relay.mjs,readonly" node:22-alpine node /relay.mjs
Start-Sleep 5
foreach ($fixture in "b1965provider$tag","b1965relay$tag","b1965db$tag","b1965redis$tag") {
    $p = docker inspect -f '{{.State.Pid}}' $fixture
    $allowed = ((Get-Content "/proc/$p/status" | Where-Object { $_ -match '^Cpus_allowed_list:' }) -split '\s+')[1]
    if ($allowed -ne $env:FIXTURE_CPU) { throw 'Fixture CPU affinity mismatch' }
    "$fixture $allowed" | Add-Content "$work/fixture-cpu.txt"
}
docker exec b1965relay$tag node -e "fetch('http://127.0.0.1:8080/probe/state').then(x=>x.text()).then(console.log)"
docker exec b1965db$tag psql -U postgres -d bench -At -c 'show server_version'
docker exec b1965redis$tag redis-cli info server | Select-String 'redis_version:'
docker run --rm --name b1965migrator$tag --label conduit.bench=1965 --network $net --env DATABASE_URL --env REDIS_URL --mount "type=bind,src=$homeBench/migrator,dst=/tool,readonly" $img dotnet /tool/ConduitLLM.Migrator.dll *> "$homeBench/migrate-$tag.log"
$keyHash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($env:CONDUIT_NATIVE_BENCHMARK_API_KEY))).ToLowerInvariant()
$seed=Get-Content "$PSScriptRoot/fixture/seed.sql" -Raw | docker exec -i b1965db$tag psql -U postgres -d bench -X -qAt -v ON_ERROR_STOP=1 -v key_hash=$keyHash | ConvertFrom-Json
if ($seed.group_id -le 0){throw 'Missing fixture group'}
Get-Content "$PSScriptRoot/fixture/reconcile.sql" -Raw | docker exec -i b1965db$tag psql -U postgres -d bench -X -qAt -v ON_ERROR_STOP=1 -v expected=0
$fixtureId=(docker network inspect $net --format '{{.Id}}')

function Get-FixtureCounts([int]$expected=-1) {
    $provider=docker exec b1965relay$tag node -e "fetch('http://127.0.0.1:8080/probe/state').then(x=>x.text()).then(console.log)" | ConvertFrom-Json
    $observed=[int]$provider.non_stream_requests+[int]$provider.stream_requests
    if ($expected -lt 0){$expected=$observed}
    $db=Get-Content "$PSScriptRoot/fixture/reconcile.sql" -Raw | docker exec -i b1965db$tag psql -U postgres -d bench -X -qAt -v ON_ERROR_STOP=1 -v expected=$expected | ConvertFrom-Json
    $r=docker exec b1965redis$tag redis-cli --raw EVAL_RO (Get-Content -Raw "$PSScriptRoot/fixture/holds.lua") 0 "$($seed.group_id)" "$expected" | ConvertFrom-Json
    if ($db.group_id -ne $seed.group_id -or $r.group_id -ne $seed.group_id) {throw 'Settlement group mismatch'}
    [ordered]@{observed=$observed; provider=$provider; db=$db;redis=$r;pass=($observed -eq $expected -and $provider.error_requests -eq 0 -and $provider.authorization_failures -eq 0 -and $db.passed -and $r.passed)}
}
function Invoke-BenchInstance([string]$id,[string]$image,[switch]$preflight,[int]$port=18080){
   $name="b1965-$id"
   $local=(docker image inspect --format '{{.Id}}' $image)
   $timer=[Diagnostics.Stopwatch]::StartNew()
   $cid=& "$PSScriptRoot/pin-docker.sh" run -d --platform linux/amd64 --name $name --label conduit.bench=1965 --add-host host.docker.internal:host-gateway --publish "127.0.0.1:${port}:8080" --env-file "$homeBench/private.env" @eFlags --network $fixtureId $local
   try {
     $ready=$false
     for($i=0;$i -lt 70;$i++){
        try { $ready=((Invoke-WebRequest "http://127.0.0.1:$port/health/ready" -SkipHttpErrorCheck -NoProxy -TimeoutSec 2).StatusCode -eq 200) } catch{}
        if($ready){break}
        if ($i % 10 -eq 9 -and (docker inspect $cid --format '{{.State.Running}}') -ne 'true'){break}
        Start-Sleep -Milliseconds 200
     }
     if(!$ready){throw 'readiness failed'}
     $timer.Stop()
     $measured=[ordered]@{containerId=$cid;run=$id;time=[DateTime]::UtcNow.ToString('o'); image=$local; readyMs=$timer.Elapsed.TotalMilliseconds}
     $mode=(Invoke-RestMethod "http://127.0.0.1:$port/health/runtime-capabilities" -NoProxy).runtime_mode
     if($mode -ne $(if ($image -eq $jid){'jit'}else{'native-aot'})){throw "Wrong profile $mode"}
     foreach($kind in 'nonstream','sse'){
        $inputFile="$probeDir/gateway-chat-$kind.json"
        $cfg=Get-Content -Raw $inputFile | ConvertFrom-Json
        $cfg.baseUrl="http://127.0.0.1:$port"
        if($preflight){$cfg.requests=1;$cfg.concurrency=1;$cfg.warmupRequests=0}
        $cfg | ConvertTo-Json | Set-Content "$homeBench/test.json"
        $raw=& "$PSScriptRoot/client.sh" $probe --benchmark-workload "$homeBench/test.json"
        $row=$raw | ConvertFrom-Json
        $raw | Set-Content "$work/$id-$kind.json"
        $measured[$kind]=$row.workloads[0]
        if ($row.workloads[0].completed -ne $cfg.requests -or $row.workloads[0].failures -ne 0){throw 'incomplete workload'}
     }
     return $measured
   } finally {
      $PSNativeCommandUseErrorActionPreference=$false
      docker stop -t 30 $cid | Out-Null
      $exit=docker inspect $cid --format '{{.State.ExitCode}}'
      docker logs --tail 80 $cid *> "$homeBench/$id.log"
      docker rm $cid | Out-Null
      if($exit -ne 0){Write-Host "Container exit $exit";throw 'Gateway process failed'}
   }
}
