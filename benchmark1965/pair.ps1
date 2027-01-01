param([string]$Trial='warm3')
. "$PSScriptRoot/common.ps1"
$dst=Join-Path $homeBench $Trial
if(Test-Path $dst){throw 'Keep previous attempts'}
mkdir -m 700 $dst
$cpu = ((Get-Content /proc/cpuinfo | Where-Object { $_ -match '^model name' } | Select-Object -First 1) -split ':',2)[1].Trim()
$hostData = [ordered]@{os='linux';architecture='x64';cpu=$cpu;logicalProcessors=[int](docker info --format '{{.NCPU}}');memoryBytes=[long](docker info --format '{{.MemTotal}}');dockerVersion=(docker version --format '{{.Server.Version}}');kernelVersion=(uname -r)}
$services = [ordered]@{postgresqlVersion='16.15';redisVersion='7.4.11';wolverineVersion='7.4.3';configurationId='isolated-76f83877f-1M-60s-1s-otel-off';providerFixtureId='NativeProviderStub-76f83877f-Node22-localTCP'}
$envJson = [ordered]@{schemaVersion=1;environmentId="linux-$env:GITHUB_RUN_ID";host=$hostData;backingServices=$services}
$envJson | ConvertTo-Json | Set-Content "$dst/env.json"
$before=Get-FixtureCounts
$before | ConvertTo-Json -Depth 5 | Set-Content "$dst/before.json"
if(!$before.pass){throw 'Resolve pre-run counts'}
$pkg="$homeBench/verify/packaging"
if(!(Test-Path "$pkg/packaging-evidence.json")){
 ./scripts/aot/verify-native-image.ps1 -Service gateway -Image $nid -ArtifactDirectory "$homeBench/verify"
}
. ./scripts/aot/native-benchmark-image-evidence.ps1
$ev=Read-NativeBenchmarkImageEvidence -Directory $pkg -Service gateway -NativeImage $nid
if ($ev.binding.sourceRevision -ne '76f83877f681778be18322f2a898cd522895c1ad'){throw 'Native source mismatch'}
$ev.nativePublish | ConvertTo-Json -Depth 6 | Set-Content "$dst/publish.json"
$par=@{
 DockerCommandPath="$PSScriptRoot/pin-docker.sh"; DotnetCommandPath="$PSScriptRoot/client.sh";
 Service='gateway'; DockerNetwork=$net; DatabaseUrl=$env:DATABASE_URL; RedisUrl=$env:REDIS_URL;
 WorkloadProbePath=$probe; NativePackagingDirectory=$pkg; JitImage=$jid; NativeImage=$nid;
 WorkloadConfigurationPaths=@("$probeDir/gateway-chat-nonstream.json","$probeDir/gateway-chat-sse.json");
 EnvironmentEvidencePath="$dst/env.json"; ContainerEnvironmentPath="$homeBench/private.env";
 OutputPath="$dst/gateway.json"; PairedRuns=5
}
try {
 ./scripts/aot/measure-native-container.ps1 @par
} finally {
  Start-Sleep -Seconds 3
  $receipt=Get-FixtureCounts
  $receipt | ConvertTo-Json -Depth 6 | Set-Content "$dst/after.json"
  Copy-Item -Recurse $dst "$work/$Trial"
  $receipt|ConvertTo-Json -Depth 5
}
if (!$receipt.pass -or ($receipt.observed-$before.observed) -ne 192000 -or $receipt.provider.non_stream_requests -ne 156000 -or $receipt.provider.stream_requests -ne 36000){throw 'Investigate call totals'}
$report=Get-Content "$dst/gateway.json" -Raw | ConvertFrom-Json
$report.comparison|ConvertTo-Json -Depth 4
Stop-IsolatedFixture
