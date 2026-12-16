#Requires -Version 7.0
# Build one service in isolation and return its RequestDelegateGenerator source.
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('Admin', 'Gateway')]
    [string]$Service,
    [switch]$NoRestore
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '../..')
$project = Join-Path $root "Services/ConduitLLM.$Service/ConduitLLM.$Service.csproj"
$artifactRoot = Join-Path $root 'artifacts'
$directoryName = "conduit-$($Service.ToLowerInvariant())-rdg-$PID-$([guid]::NewGuid().ToString('N'))"
$generatedRoot = Join-Path $artifactRoot $directoryName

try {
    $arguments = @(
        'build', $project, '--configuration', 'Release'
        '--maxcpucount:1', '--disable-build-servers', '-nr:false', '-t:Rebuild'
        '-p:EmitCompilerGeneratedFiles=true'
        "-p:CompilerGeneratedFilesOutputPath=$generatedRoot"
        '-p:UseSharedCompilation=false'
    )
    if ($NoRestore) { $arguments += '--no-restore' }
    & dotnet @arguments | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw "$Service Release build failed with exit code $LASTEXITCODE."
    }

    $sources = Get-ChildItem -LiteralPath $generatedRoot -Recurse -File -Filter 'GeneratedRouteBuilderExtensions.g.cs'
    if (-not $sources) {
        throw 'RequestDelegateGenerator did not emit GeneratedRouteBuilderExtensions.g.cs.'
    }
    (Get-Content -LiteralPath $sources.FullName -Raw) -join [Environment]::NewLine
} finally {
    if (Test-Path -LiteralPath $generatedRoot) {
        $ownedPath = [IO.Path]::GetFullPath($generatedRoot)
        if ([IO.Path]::GetDirectoryName($ownedPath) -cne [IO.Path]::GetFullPath($artifactRoot) -or
            [IO.Path]::GetFileName($ownedPath) -cne $directoryName -or
            ((Get-Item -LiteralPath $ownedPath -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw "$Service RDG generated-directory cleanup ownership was rejected."
        }
        Remove-Item -LiteralPath $ownedPath -Recurse -Force
    }
}
