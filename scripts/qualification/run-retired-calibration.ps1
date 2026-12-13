[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory,
      [Parameter(Mandatory)][ValidateSet('X64','Arm64')][string]$Architecture)
$ErrorActionPreference='Stop'
$out=(Resolve-Path $OutputDirectory).Path
Push-Location (Join-Path $PSScriptRoot 'ObserverV2/Calibration')
try {
 if((& dotnet --version) -cne '10.0.404'){throw 'Calibration requires SDK 10.0.404'}
 & dotnet publish -c Release -o "$out/work/calibration" -p:UseSharedCompilation=false -p:TargetLatestRuntimePatch=true -p:RollForward=Disable *> "$out/calibration-build.log"
 if($LASTEXITCODE){throw 'Calibration build failed'}
 & dotnet "$out/work/calibration/Calibration.dll" > "$out/calibration.json" 2> "$out/calibration.stderr.log"
 if($LASTEXITCODE){throw 'Calibration must demonstrate a real omitted-heap error and recover independent thread totals'}
 & python "$PSScriptRoot/retired_heaps.py" "$out/calibration.json" $Architecture
 if($LASTEXITCODE){throw 'Calibration replay failed'}
} finally { Pop-Location }
