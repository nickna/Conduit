[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Image,
    [Parameter(Mandatory)][ValidateSet('admin', 'http', 'gateway', IgnoreCase = $false)][string] $Service,
    [string] $ArtifactDirectory
)

$ErrorActionPreference = 'Stop'
# Reject malformed release inputs before the driver claims an evidence directory.
if ([string]::IsNullOrWhiteSpace($Image) -or $Image.Length -gt 4096 -or
    $Image.StartsWith('-', [StringComparison]::Ordinal) -or $Image -match '[\x00-\x1f\x7f]') {
    throw 'Invalid native image reference.'
}
if ($PSBoundParameters.ContainsKey('ArtifactDirectory') -and [string]::IsNullOrWhiteSpace($ArtifactDirectory)) {
    throw 'An explicit native image artifact directory cannot be blank.'
}
& (Join-Path $PSScriptRoot 'native-image-entrypoint.ps1') -Image $Image -Service $Service -ArtifactDirectory $ArtifactDirectory
$driverSucceeded = $?
if (-not $driverSucceeded) { throw 'Native image entrypoint verification failed.' }
