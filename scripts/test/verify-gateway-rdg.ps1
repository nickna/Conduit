param([switch]$NoRestore)

$ErrorActionPreference = 'Stop'
$routeSource = & (Join-Path $PSScriptRoot 'Get-RdgSource.ps1') -Service Gateway -NoRestore:$NoRestore

$gatewayHandlers = [Regex]::Matches(
    $routeSource,
    "var handler = Cast\(del,[^\r\n]*ConduitLLM\.Gateway\.Endpoints\.")

if ($gatewayHandlers.Count -ne 33) {
    throw "Expected 33 generated Gateway lambda endpoint handlers; found $($gatewayHandlers.Count)."
}

# File handlers inject a service outside the Endpoints namespace. The metadata
# and content GETs have identical signatures and share a generated delegate.
$fileHandlers = [Regex]::Matches(
    $routeSource,
    "var handler = Cast\(del,[^\r\n]*ConduitLLM\.Gateway\.Services\.Batches\.IBatchFileService\b")
if ($fileHandlers.Count -ne 4) {
    throw "Expected 4 generated Gateway file handlers; found $($fileHandlers.Count)."
}

$batchHandlers = [Regex]::Matches(
    $routeSource,
    "var handler = Cast\(del,[^\r\n]*ConduitLLM\.Gateway\.Services\.Batches\.IBatchJobService\b")
if ($batchHandlers.Count -ne 4) {
    throw "Expected 4 generated Gateway batch handlers; found $($batchHandlers.Count)."
}

Write-Host "Gateway RDG guard passed for 33 existing handlers, 4 file handlers, and 4 batch handlers."
