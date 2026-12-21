[CmdletBinding()]
param([string]$Repository = 'nickna/Conduit', [switch]$Apply)
$ErrorActionPreference = 'Stop'
$endpoint = "repos/$Repository/branches/master/protection"
if ($Apply) {
    $policy = Join-Path $PSScriptRoot 'branch-protection.json'
    gh api --method PUT $endpoint --input $policy
    if ($LASTEXITCODE -ne 0) { throw "Cannot enforce protection on master" }
}
gh api $endpoint
if ($LASTEXITCODE -ne 0) { throw "Cannot read protection on master" }
