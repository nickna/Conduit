param([switch]$NoRestore)

$ErrorActionPreference = 'Stop'
$routeSource = & (Join-Path $PSScriptRoot 'Get-RdgSource.ps1') -Service Admin -NoRestore:$NoRestore

$mediaHandlers = [Regex]::Matches(
    $routeSource,
    "var handler = Cast\(del,[^\r\n]*MediaEndpoints\.MediaEndpointLog")

if ($mediaHandlers.Count -ne 9) {
    throw "Expected 9 generated media handlers using MediaEndpointLog; found $($mediaHandlers.Count)."
}

Write-Host "Admin RDG guard passed: all 9 affected media handlers were generated at compile time."
