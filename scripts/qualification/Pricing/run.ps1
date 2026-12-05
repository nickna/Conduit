# Run in a fresh PowerShell 7 process. The output includes an instrumented binary
# and synthetic credentials. Keep it outside the checkout and never deploy it.
param([Parameter(Mandatory)][string]$Work, [string]$Revision='HEAD')
$ErrorActionPreference = 'Stop'
if (Test-Path $Work) { throw 'Use a new work directory' }
$Work = (New-Item -ItemType Directory $Work).FullName
$src = (New-Item -ItemType Directory "$Work/src").FullName
$repo = (Resolve-Path "$PSScriptRoot/../../..").Path
$sha = git -C $repo rev-parse --verify "$Revision^{commit}"
if ($LASTEXITCODE) { throw 'Unknown revision' }
git -C $repo archive --format=tar "--output=$Work/src.tar" $sha
if ($LASTEXITCODE) { throw 'Archive failed' }
tar -xf "$Work/src.tar" -C $src
if ($LASTEXITCODE) { throw 'Extract failed' }
foreach ($project in @('tools/ConduitLLM.Migrator','Tests/ConduitLLM.GatewayNativeAotTests',
    'scripts/qualification/Workload','scripts/qualification/ProviderV2','scripts/qualification/Drain','Services/ConduitLLM.Gateway')) {
    if ($project -eq 'Services/ConduitLLM.Gateway') { & "$PSScriptRoot/instrument.ps1" $src }
    Push-Location "$src/$project"
    try {
        $name = Split-Path $project -Leaf
        dotnet --version > "$Work/$name.sdk"
        dotnet publish -c Release -o "$Work/$name" -m:1 -nr:false -p:UseSharedCompilation=false > "$Work/$name.log"
        if ($LASTEXITCODE) { throw "Publish failed for $name" }
    } finally { Pop-Location }
}
foreach ($n in 1,8) { & "$PSScriptRoot/measure.ps1" -Work $Work -Out "$Work/g$n" -Associations $n }
$files = @('src.tar','ConduitLLM.Gateway/ConduitLLM.Gateway.dll','ConduitLLM.Gateway/ConduitLLM.Core.dll',
    'ConduitLLM.Migrator/ConduitLLM.Migrator.dll','ConduitLLM.GatewayNativeAotTests/ConduitLLM.GatewayNativeAotTests.dll',
    'Workload/Conduit.Phase0.Workload.dll','ProviderV2/Conduit.Qualification.ProviderV2.dll','Drain/DrainProbe.dll')
[ordered]@{
    source = $sha
    gatewaySdk = Get-Content "$Work/ConduitLLM.Gateway.sdk"
    clientSdk = Get-Content "$Work/Workload.sdk"
    sha256 = @(foreach ($file in $files) { @{ file=$file; hash=(Get-FileHash "$Work/$file").Hash.ToLowerInvariant() } })
    runs = @(foreach ($n in 1,8) { foreach ($r in 1..3) {
        Get-Content "$Work/g$n/r$r/result.json" -Raw | ConvertFrom-Json
    } })
} | ConvertTo-Json -Depth 15 | Set-Content "$Work/pricing.json"
& "$PSScriptRoot/summarize.ps1" "$Work/pricing.json"
