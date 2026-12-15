#!/usr/bin/env pwsh
#Requires -Version 7.0
<#
.SYNOPSIS
    Issue a one-day key in an existing local virtual key group.
.DESCRIPTION
    Uses CONDUIT_API_TO_API_BACKEND_AUTH_KEY from the shell or local Compose
    configuration. Capture the returned value to keep it out of the terminal.
.EXAMPLE
    $env:CONDUIT_API_KEY = ./scripts/dev/create-test-virtual-key.ps1 -GroupId 1
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateRange(1, [int]::MaxValue)]
    [int]$GroupId,

    [ValidateLength(1, 100)]
    [string]$KeyName = 'Local test key'
)

$ErrorActionPreference = 'Stop'
$masterKey = $env:CONDUIT_API_TO_API_BACKEND_AUTH_KEY
if ([string]::IsNullOrWhiteSpace($masterKey)) {
    # Let Compose resolve .env quoting and interpolation. Never log the resolved document.
    Push-Location (Split-Path -Parent (Split-Path -Parent $PSScriptRoot))
    try {
        $config = docker compose -f docker-compose.yml -f docker-compose.dev.yml config --format json
        if ($LASTEXITCODE -ne 0) { throw 'Could not resolve the local Compose configuration.' }
        $masterKey = ($config | ConvertFrom-Json).services.admin.environment.CONDUIT_API_TO_API_BACKEND_AUTH_KEY
    } finally {
        Pop-Location
    }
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
