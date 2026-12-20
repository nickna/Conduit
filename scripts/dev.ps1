#!/usr/bin/env pwsh
#Requires -Version 7.0
<#
.SYNOPSIS
    Start and manage Conduit locally with Docker Compose.
.DESCRIPTION
    Create a missing .env, build changed sources, run migrations, wait for service
    health and watch WebAdmin. Keep the stack private because WebAdmin bypasses sign-in.
.PARAMETER InitOnly
    Create .env with fresh backend, Prometheus and Grafana secrets without starting Docker.
    Existing settings are always preserved.
.PARAMETER NewTestKey
    Issue a one-day key in an existing local group. Capture the returned secret.
.PARAMETER NoWatch
    Leave services running in the background once healthy.
.PARAMETER Build
    Invalidate the .NET build layers while keeping cached dependencies.
.PARAMETER Rebuild
    Build all images without the Docker cache.
.PARAMETER Clean
    Delete the selected Compose project's containers and volumes before startup.
.PARAMETER WebAdmin
    Rebuild just the WebAdmin image and start its dependencies and proxy.
.EXAMPLE
    ./scripts/dev.ps1
.EXAMPLE
    ./scripts/dev.ps1 -NoWatch
.EXAMPLE
    $env:CONDUIT_API_KEY = ./scripts/dev.ps1 -NewTestKey -GroupId 1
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
    [switch]$Down,

    [Parameter(Mandatory, ParameterSetName = 'InitOnly')]
    [switch]$InitOnly,

    [Parameter(Mandatory, ParameterSetName = 'NewTestKey')]
    [switch]$NewTestKey,

    [Parameter(Mandatory, ParameterSetName = 'NewTestKey')]
    [ValidateRange(1, [int]::MaxValue)]
    [int]$GroupId,

    [Parameter(ParameterSetName = 'NewTestKey')]
    [ValidateLength(1, 100)]
    [string]$KeyName = 'Local test key'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

function Initialize-DevEnvironment {
    $destination = Join-Path $root '.env'
    if (Test-Path -LiteralPath $destination) {
        if ($InitOnly) { Write-Host 'Keeping the existing .env unchanged.' }
        return
    }

    $template = Get-Content -LiteralPath (Join-Path $root '.env.example') -Raw
    $random = [Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        foreach ($name in 'CONDUIT_API_TO_API_BACKEND_AUTH_KEY', 'CONDUIT_GRAFANA_ADMIN_PASSWORD', 'CONDUIT_ADMIN_METRICS_KEY') {
            $pattern = "(?m)^$name=[^\r\n]*"
            if ([regex]::Matches($template, $pattern).Count -ne 1) {
                throw "Expected one $name assignment in .env.example."
            }
            $bytes = [byte[]]::new(32)
            $random.GetBytes($bytes)
            $template = $template -creplace $pattern, "$name=$([Convert]::ToBase64String($bytes))"
        }
    } finally {
        $random.Dispose()
    }

    # Stage beside .env so an interrupted write cannot publish a partial file.
    $temporary = Join-Path $root ".env.$([IO.Path]::GetRandomFileName())"
    if ($IsWindows) {
        $file = [IO.File]::Open($temporary, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write)
    } else {
        if ([Environment]::Version.Major -lt 7) {
            throw 'Creating .env on Unix requires PowerShell 7.3 or later.'
        }
        # Restrict access at creation so no other user can open the file before we write.
        $options = [IO.FileStreamOptions]::new()
        $options.Mode = [IO.FileMode]::CreateNew
        $options.Access = [IO.FileAccess]::Write
        $options.Share = [IO.FileShare]::None
        $options.UnixCreateMode = [IO.UnixFileMode]::UserRead -bor [IO.UnixFileMode]::UserWrite
        $file = [IO.File]::Open($temporary, $options)
    }
    try {
        try {
            $content = [Text.Encoding]::UTF8.GetBytes($template)
            $file.Write($content, 0, $content.Length)
        } finally {
            $file.Dispose()
        }
        # The two-argument overload never replaces a concurrently created .env.
        [IO.File]::Move($temporary, $destination)
    } catch {
        [IO.File]::Delete($temporary)
        throw
    }
    Write-Host 'Created .env for local development.'
}

function Invoke-DevCompose {
    param([string[]]$Arguments)
    docker compose -f docker-compose.yml -f docker-compose.dev.yml @Arguments
    if ($LASTEXITCODE -ne 0 -and
        !($Arguments[0] -in 'watch', 'logs' -and $LASTEXITCODE -eq 130)) {
        throw "Docker Compose $($Arguments[0]) failed (exit $LASTEXITCODE)."
    }
}

function New-DevTestKey {
    $masterKey = $env:CONDUIT_API_TO_API_BACKEND_AUTH_KEY
    if ([string]::IsNullOrWhiteSpace($masterKey)) {
        # Let Compose resolve .env quoting and interpolation. Never log the resolved document.
        $config = Invoke-DevCompose @('config', '--format', 'json')
        $masterKey = ($config | ConvertFrom-Json).services.admin.environment.CONDUIT_API_TO_API_BACKEND_AUTH_KEY
    }
    if ([string]::IsNullOrWhiteSpace($masterKey)) {
        throw 'Set CONDUIT_API_TO_API_BACKEND_AUTH_KEY for the local Admin API.'
    }

    $request = @{
        Uri = 'http://localhost:5002/v1/admin/virtual-keys'
        Method = 'Post'
        Headers = @{ 'X-Master-Key' = $masterKey }
        MaximumRedirection = 0
        NoProxy = $true
        TimeoutSec = 15
        ContentType = 'application/json'
        Body = @{
            keyName = $KeyName
            virtualKeyGroupId = $GroupId
            expiresAt = [DateTime]::UtcNow.AddDays(1).ToString('o')
        } | ConvertTo-Json
    }
    $response = Invoke-RestMethod @request
    if ([string]::IsNullOrWhiteSpace($response.virtualKey)) {
        throw 'The Admin API did not return a virtual key.'
    }
    $response.virtualKey
}

Push-Location $root
try {
    # Management commands must never fall through to startup, even for -Switch:$false.
    if ($PSCmdlet.ParameterSetName -ne 'Start' -and !$WebAdmin) {
        if ($InitOnly) {
            Initialize-DevEnvironment
        } elseif ($NewTestKey) {
            New-DevTestKey
        } elseif ($Status) {
            Invoke-DevCompose @('ps', '--all')
        } elseif ($Down) {
            Invoke-DevCompose @('down', '--remove-orphans')
        } elseif ($Logs) {
            $logArgs = @('logs', '--follow')
            if ($LogService) {
                $logArgs += if ($LogService -eq 'core') { 'api' } else { $LogService }
            }
            Invoke-DevCompose $logArgs
        }
        return
    }

    Initialize-DevEnvironment

    # Older engines may expose localhost-published ports to other hosts on the LAN.
    $engine = docker version --format '{{.Server.Version}}'
    if ($LASTEXITCODE -ne 0 -or $engine -notmatch '^(\d+)\.\d+\.\d+' -or [int]$Matches[1] -lt 28) {
        throw 'Local development requires Docker Engine 28.0.0 or later. Check that Docker is running and up to date.'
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
