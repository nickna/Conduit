#!/usr/bin/env pwsh
#Requires -Version 7.0
<#
.SYNOPSIS
    Create the local Compose .env from .env.example with fresh backend and Grafana secrets.
.DESCRIPTION
    Existing files are left untouched. No services are started.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$destination = Join-Path $root '.env'
if (Test-Path -LiteralPath $destination) {
    Write-Host 'Keeping the existing .env unchanged.'
    return
}

$template = Get-Content -LiteralPath (Join-Path $root '.env.example') -Raw
$random = [Security.Cryptography.RandomNumberGenerator]::Create()
try {
    foreach ($name in 'CONDUIT_API_TO_API_BACKEND_AUTH_KEY', 'CONDUIT_GRAFANA_ADMIN_PASSWORD') {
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

# CreateNew protects an existing file even if another setup runs concurrently.
$file = [IO.File]::Open($destination, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write)
try {
    try {
        if (!$IsWindows) {
            chmod 600 $destination
            if ($LASTEXITCODE -ne 0) { throw 'Failed to restrict access to .env.' }
        }
        $content = [Text.Encoding]::UTF8.GetBytes($template)
        $file.Write($content, 0, $content.Length)
    } finally {
        $file.Dispose()
    }
} catch {
    # Dispose can fail while flushing buffered writes. Allow a clean retry.
    Remove-Item -LiteralPath $destination -Force
    throw
}
Write-Host 'Created .env for local development. Start the stack with ./scripts/dev.ps1.'
