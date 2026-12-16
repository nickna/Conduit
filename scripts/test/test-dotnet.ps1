#!/usr/bin/env pwsh
#Requires -Version 7.0
<#
.SYNOPSIS
    Run the main .NET correctness suite or select the integration test project.
.DESCRIPTION
    The default filter matches the core CI job. An explicit -Filter replaces it.
    Integration tests may require Docker, PostgreSQL, Redis or other configuration.
    Only the main project includes the coverage collector. Use -Coverage to
    generate HTML and text reports in a new directory under artifacts/tests/local.
.EXAMPLE
    ./scripts/test/test-dotnet.ps1 -Filter 'FullyQualifiedName~BillingDurationCompatibilityTests' -Coverage
.EXAMPLE
    ./scripts/test/test-dotnet.ps1 -Integration -Filter 'Component=SignalR'
#>
[CmdletBinding(DefaultParameterSetName = 'Core')]
param(
    [Parameter(Position = 0)]
    [ValidatePattern('\S')]
    [string]$Filter,

    [Parameter(ParameterSetName = 'Integration')]
    [switch]$Integration,

    [Parameter(ParameterSetName = 'Core')]
    [switch]$Coverage
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '../..')
$project = if ($Integration) { 'ConduitLLM.IntegrationTests' } else { 'ConduitLLM.Tests' }
if (-not $Integration -and -not $Filter) { $Filter = 'Component!=ReleaseMigration' }

Push-Location $root
try {
    $arguments = @('test', "Tests/$project/$project.csproj", '--configuration', 'Debug')
    if ($Filter) { $arguments += @('--filter', $Filter) }
    if ($Coverage) {
        & dotnet tool restore
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        $results = Join-Path $root "artifacts/tests/local/$([guid]::NewGuid().ToString('N'))"
        New-Item -Path $results -ItemType Directory | Out-Null

        # Keep the CI exclusions, but show local edits and avoid downloading source files.
        [xml]$settings = Get-Content -LiteralPath '.runsettings' -Raw
        $collector = $settings.RunSettings.DataCollectionRunSettings.DataCollectors.DataCollector.Configuration
        $collector.UseSourceLink = 'false'
        $collector.Format = 'cobertura'
        $settingsPath = Join-Path $results 'coverage.runsettings'
        $settings.Save($settingsPath)
        $arguments += @('--collect', 'XPlat Code Coverage', '--settings', $settingsPath, '--results-directory', $results)
    }

    & dotnet @arguments '--' 'RunConfiguration.TreatNoTestsAsError=true'
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    if ($Coverage) {
        $reports = Get-ChildItem -LiteralPath $results -Recurse -File -Filter 'coverage.cobertura.xml'
        if (-not $reports) { throw "Coverage collector produced no reports in $results." }
        $target = Join-Path $results 'report'
        & dotnet tool run reportgenerator '--' "-reports:$($reports.FullName -join ';')" `
            "-targetdir:$target" '-reporttypes:Html;TextSummary' '-verbosity:Warning'
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        Get-Content -LiteralPath (Join-Path $target 'Summary.txt') | Where-Object { $_ -match '^\s*(Line|Branch|Method) coverage:' }
        Write-Host "HTML report at $(Join-Path $target 'index.html')"
    }
} finally {
    Pop-Location
}
