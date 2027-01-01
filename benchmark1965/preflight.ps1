$Trial='check'
. "$PSScriptRoot/common.ps1"
$zero=Get-FixtureCounts 0
if(!$zero.pass){throw 'Unexpected initial settlement'}
foreach($kind in 'jit','native'){
    $image = if ($kind -eq 'jit') {$jid} else {$nid}
    Invoke-BenchInstance "preflight-$kind" $image -preflight | ConvertTo-Json -Depth 8 | Set-Content "$work/preflight-$kind.json"
}
Start-Sleep 4
$final=Get-FixtureCounts 4
$final | ConvertTo-Json -Depth 6 | Set-Content "$work/preflight.json"
if (!$final.pass -or $final.provider.non_stream_requests -ne 2 -or $final.provider.stream_requests -ne 2){throw 'Reconcile preflights'}
Stop-IsolatedFixture
