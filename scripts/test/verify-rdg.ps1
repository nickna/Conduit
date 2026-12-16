#Requires -Version 7.0
<#
.SYNOPSIS
    Rebuild the selected services in Release and check their generated request delegates.
.EXAMPLE
    ./scripts/test/verify-rdg.ps1 -Service All
.EXAMPLE
    ./scripts/test/verify-rdg.ps1 -Service Gateway -NoRestore
#>
[CmdletBinding()]
param(
    [ValidateSet('Admin', 'Gateway', 'All')]
    [string]$Service = 'All',
    [switch]$NoRestore
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '../..')
$artifactRoot = Join-Path $root 'artifacts'

function Get-RdgSource([string]$Name) {
    $project = Join-Path $root "Services/ConduitLLM.$Name/ConduitLLM.$Name.csproj"
    $directoryName = "conduit-$($Name.ToLowerInvariant())-rdg-$PID-$([guid]::NewGuid().ToString('N'))"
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
            throw "$Name Release build failed with exit code $LASTEXITCODE."
        }

        $sources = Get-ChildItem -LiteralPath $generatedRoot -Recurse -File -Filter 'GeneratedRouteBuilderExtensions.g.cs'
        if (-not $sources) {
            throw "$Name RequestDelegateGenerator did not emit GeneratedRouteBuilderExtensions.g.cs."
        }
        (Get-Content -LiteralPath $sources.FullName -Raw) -join [Environment]::NewLine
    } finally {
        if (Test-Path -LiteralPath $generatedRoot) {
            $ownedPath = [IO.Path]::GetFullPath($generatedRoot)
            if ([IO.Path]::GetDirectoryName($ownedPath) -cne [IO.Path]::GetFullPath($artifactRoot) -or
                [IO.Path]::GetFileName($ownedPath) -cne $directoryName -or
                ((Get-Item -LiteralPath $ownedPath -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "$Name RDG generated-directory cleanup ownership was rejected."
            }
            Remove-Item -LiteralPath $ownedPath -Recurse -Force
        }
    }
}

function Assert-HandlerCount([string]$Source, [string]$Pattern, [int]$Expected, [string]$Description) {
    $count = [Regex]::Matches($Source, 'var handler = Cast\(del,[^\r\n]*' + $Pattern).Count
    if ($count -ne $Expected) {
        throw "Expected $Expected generated $Description; found $count."
    }
}

if ($Service -in 'Admin', 'All') {
    $source = Get-RdgSource Admin
    Assert-HandlerCount $source 'MediaEndpoints\.MediaEndpointLog' 9 'media handlers using MediaEndpointLog'
    Write-Host 'Admin RDG guard passed for 9 media handlers.'
}

if ($Service -in 'Gateway', 'All') {
    $source = Get-RdgSource Gateway
    Assert-HandlerCount $source 'ConduitLLM\.Gateway\.Endpoints\.' 33 'Gateway lambda endpoint handlers'
    # File handlers inject a service outside the Endpoints namespace. The metadata
    # and content GETs have identical signatures and share a generated delegate.
    Assert-HandlerCount $source 'ConduitLLM\.Gateway\.Services\.Batches\.IBatchFileService\b' 4 'Gateway file handlers'
    Assert-HandlerCount $source 'ConduitLLM\.Gateway\.Services\.Batches\.IBatchJobService\b' 4 'Gateway batch handlers'
    Write-Host 'Gateway RDG guard passed for 33 existing handlers, 4 file handlers, and 4 batch handlers.'
}
