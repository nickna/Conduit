#!/usr/bin/env pwsh
#Requires -Version 7.0
<#
.SYNOPSIS
    Manage the local Conduit stack with both Compose files.
.DESCRIPTION
    Build changed sources, run migrations, wait for service health and watch WebAdmin.
    Use -NoWatch to leave services running in the background.
.PARAMETER Build
    Invalidate the .NET build layers while keeping cached dependencies.
.PARAMETER Rebuild
    Build all images without the Docker cache.
.PARAMETER Clean
    Delete the selected Compose project's containers and volumes before startup.
.PARAMETER WebAdmin
    Rebuild just the WebAdmin image and start its dependencies and proxy.
.EXAMPLE
    ./scripts/dev.ps1 -NoWatch
.EXAMPLE
    ./scripts/dev.ps1 -Logs -LogService migrate
.EXAMPLE
    ./scripts/dev.ps1 -Down
#>
[CmdletBinding(DefaultParameterSetName = 'Start')]
param(
    [Parameter(ParameterSetName = 'Start')]
    [switch]$Clean,

    [Parameter(ParameterSetName = 'Start')]
    [switch]$Build,

    [Parameter(ParameterSetName = 'Start')]
    [Alias('NoCache')]
    [switch]$Rebuild,

    [Parameter(Mandatory, ParameterSetName = 'WebAdmin')]
    [switch]$WebAdmin,

    [Parameter(ParameterSetName = 'Start')]
    [Parameter(ParameterSetName = 'WebAdmin')]
    [switch]$NoWatch,

    [Parameter(Mandatory, ParameterSetName = 'Logs')]
    [switch]$Logs,

    [Parameter(ParameterSetName = 'Logs')]
    [ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9_.-]*$')]
    [string]$LogService,

    [Parameter(Mandatory, ParameterSetName = 'Status')]
    [switch]$Status,

    [Parameter(Mandatory, ParameterSetName = 'Down')]
    [switch]$Down
)

$ErrorActionPreference = 'Stop'

function Invoke-DevCompose {
    param([string[]]$Arguments)
    docker compose -f docker-compose.yml -f docker-compose.dev.yml @Arguments
    if ($LASTEXITCODE -ne 0 -and
        !($Arguments[0] -in 'watch', 'logs' -and $LASTEXITCODE -eq 130)) {
        throw "Docker Compose $($Arguments[0]) failed (exit $LASTEXITCODE)."
    }
}

Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    if ($Status) {
        Invoke-DevCompose @('ps', '--all')
        return
    }
    if ($Down) {
        Invoke-DevCompose @('down', '--remove-orphans')
        return
    }
    if ($Logs) {
        $logArgs = @('logs', '--follow')
        if ($LogService) {
            $logArgs += if ($LogService -eq 'core') { 'api' } else { $LogService }
        }
        Invoke-DevCompose $logArgs
        return
    }

    # Validate before doing anything destructive. Compose resolves .env itself.
    Invoke-DevCompose @('config', '--quiet')
    if (!$NoWatch) {
        Invoke-DevCompose @('watch', '--help') | Out-Null
    }

    $buildArgs = @('build')
    if ($WebAdmin) {
        $buildArgs += 'webadmin'
    } elseif ($Rebuild) {
        $buildArgs += '--no-cache'
    } elseif ($Build) {
        $buildArgs += @('--build-arg', "CACHEBUST=$([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds())")
    }
    Invoke-DevCompose $buildArgs

    if ($Clean) {
        Invoke-DevCompose @('down', '--volumes', '--remove-orphans')
    }

    # Compose reconciles changed services, including the one-shot migrate dependency.
    $upArgs = @('up', '-d', '--wait', '--wait-timeout', '600')
    if ($WebAdmin) {
        $upArgs += @('webadmin', 'grafana', 'webadmin-proxy')
    }
    Invoke-DevCompose $upArgs
    Write-Host 'WebAdmin http://localhost:3000   Gateway http://localhost:5000   Admin http://localhost:5002'

    if (!$NoWatch) {
        Write-Host 'Watching WebAdmin. Ctrl+C stops the watcher and leaves services running.'
        Invoke-DevCompose @('watch', '--no-up', 'webadmin')
    }
} finally {
    Pop-Location
}
