[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputPath)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'gateway-cpu-placement.ps1')
Add-Type -Path (Join-Path $PSScriptRoot 'NativeSlotSnapshot.cs')
$placement=Get-GatewayCpuPlacement
if ($placement.siblingGroups.Count -ne 2) { throw 'Need two physical core groups' }
$procs=@()
$containers=@()
$owner="slot-smoke-$([guid]::NewGuid().ToString('N'))"
try {
 foreach($mask in @($placement.gateway,$placement.fixture)) {
  $p=Start-Process -FilePath taskset -ArgumentList '--cpu-list',$mask,'/bin/sleep','120' -PassThru
  $procs+=@($p)
 }
 foreach($image in @('postgres:16.15@sha256:f9a7b9ebf6f56201f949db745e47bc423c0f0f8294bafe991cc10bf74b029657','redis:7.4.2-alpine@sha256:02419de7eddf55aa5bcf49efb74e88fa8d931b4d77c07eff8a6b2144472b6952')) {
  $id=(& docker run --detach --label "conduit.slot-preflight=$owner" --network none --cpuset-cpus $placement.fixture --entrypoint /bin/sleep $image 120 | Select-Object -Last 1)
  if($LASTEXITCODE -ne 0 -or $id -cnotmatch '^[a-f0-9]{64}$'){throw 'Could not start owned, pinned smoke fixture'}
  $details=(& docker inspect $id | ConvertFrom-Json)[0]
  if($LASTEXITCODE -ne 0 -or $details.Id -cne $id -or $details.Config.Labels.'conduit.slot-preflight' -cne $owner){throw 'Smoke fixture identity changed'}
  $containers+=@($details)
 }
 $samples = foreach($i in 1..2) {
   $x=[NativeSlotSnapshot]::Capture($procs[0].Id,$procs[1].Id,$PID,$containers[0].State.Pid,$containers[0].Id,$containers[1].State.Pid,$containers[1].Id)
   foreach($key in 'gateway','provider','postgres','redis'){
     $role=$x.roles[$key];$want=if($key -ceq 'gateway'){$placement.gateway}else{$placement.fixture}
     if(((ConvertFrom-LinuxCpuList $role.main.mask) -join ',') -cne $want -or $role.main.start -le 0){throw "Invalid real $key affinity or identity"}
   }
   if($x.roles.gateway.threads.Count -lt 1 -or $x.roles.postgres.group.leaders.Count -lt 1 -or $x.roles.redis.group.leaders.Count -lt 1 -or $x.cpu.Count -lt 4 -or $x.global.ctxt -le 0){throw 'Incomplete scheduling receipt'}
   $x
   Start-Sleep -Milliseconds 50
 }
 $output=[ordered]@{placement=$placement;snapshots=@($samples);githubRun=$env:GITHUB_RUN_ID;runner=$env:RUNNER_NAME}
 $output|ConvertTo-Json -Depth 14|Set-Content -LiteralPath $OutputPath -Encoding utf8NoBOM
 $roundTrip=Get-Content -Raw -LiteralPath $OutputPath|ConvertFrom-Json
 if($roundTrip.snapshots.Count -ne 2 -or $roundTrip.snapshots[0].roles.postgres.pid -ne $containers[0].State.Pid -or $roundTrip.snapshots[0].end -ge $roundTrip.snapshots[1].before){throw 'Scheduling receipt failed serialization or chronology'}
}finally{
 foreach($c in $containers){
  $check=(& docker inspect $c.Id | ConvertFrom-Json)[0]
  if($LASTEXITCODE -ne 0 -or $check.Id -cne $c.Id -or $check.Config.Labels.'conduit.slot-preflight' -cne $owner){throw 'Could not confirm ownership for cleanup'}
  & docker rm --force $c.Id
  if($LASTEXITCODE -ne 0){throw 'Smoke fixture cleanup failed'}
 }
 foreach($p in $procs){ if(!$p.HasExited){$p.Kill();$p.WaitForExit()} }
}
