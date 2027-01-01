param([ValidateSet(1,2)][int] $sessionNumber)
$Trial="warm$sessionNumber"
. "$PSScriptRoot/common.ps1"
if(Test-Path "$work/$Trial"){throw 'Use fresh output'}
$dest=New-Item -ItemType Directory "$work/$Trial"
$before=Get-FixtureCounts
$before | ConvertTo-Json -Depth 6 | Set-Content "$dest/before.json"
if(!$before.pass){throw 'Pre-run checks did not reconcile'}
$expected=$before.observed
foreach($s in @($sessionNumber)) {
  $rows=@()
  foreach ($pair in 1..4) {
    $order=if(($s+$pair)%2 -eq 0){'AB'}else{'BA'}
    foreach($pos in 0,1){
      $arm=$order[$pos]
      $id="$Trial-$s-$pair-$arm"
      $row=Invoke-BenchInstance $id $jid -port (18080+$pos)
      if ($row.image -cne $jitLocalId){throw 'Mismatched A/A image'}
      $row.arm=[string]$arm
      $row.pair=$pair
      $row.position=$pos+1
      $rows+=$row
      $row | ConvertTo-Json -Depth 6 -Compress | Add-Content "$dest/s$s.jsonl"
      $expected+=16000
      "$id JSON={0:N1}rps/{1:N2}ms SSE={2:N1}rps/{3:N2}ms" -f $row.nonstream.throughputPerSecond,$row.nonstream.p99Milliseconds,$row.sse.throughputPerSecond,$row.sse.p99Milliseconds
    }
  }
  Start-Sleep 2
  $counts=Get-FixtureCounts $expected
  $counts | ConvertTo-Json -Depth 6 | Set-Content "$dest/after$s.json"
  if(!$counts.pass -or $counts.provider.non_stream_requests -ne 104000 -or $counts.provider.stream_requests -ne 24000){$counts|ConvertTo-Json -Depth 6;throw 'Settlement mismatch'}
  $summary=foreach($kind in 'sse','nonstream'){
    foreach($metric in 'p99Milliseconds','throughputPerSecond') {
      $med=@{}
      foreach ($arm in 'A','B'){
        $sorted=@($rows | Where-Object { $_.arm -eq $arm } | ForEach-Object { $_[$kind].$metric } | Sort-Object)
        if ($sorted.Count -ne 4){throw "Wrong sample count"}
        $med[$arm]=($sorted[1]+$sorted[2])/2
      }
      $ratio=[Math]::Max($med.A/$med.B,$med.B/$med.A)
      [pscustomobject]@{workload=$kind;metric=$metric;A=$med.A;B=$med.B;maxDeltaPercent=100*($ratio-1);pass=$ratio -le 1.05}
    }
  }
  $summary | ConvertTo-Json | Set-Content "$dest/summary$s.json"
  $summary | Format-Table
  Start-Sleep 3
}
Stop-IsolatedFixture
