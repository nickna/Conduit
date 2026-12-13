# Called only on a freshly extracted archive by run.ps1.
param([Parameter(Mandatory)][string]$Source)
$ErrorActionPreference = 'Stop'
if (Test-Path (Join-Path $Source '.git')) { throw 'Instrument an archive, never a checkout' }
function Replace-Once($path, $old, $new) {
    $file = Join-Path $Source $path
    $text = [IO.File]::ReadAllText($file)
    if ([regex]::Matches($text, [regex]::Escape($old)).Count -ne 1) { throw "Unexpected source in $path at $old" }
    [IO.File]::WriteAllText($file, $text.Replace($old, $new))
}
$core = 'Shared/ConduitLLM.Core'
Copy-Item "$PSScriptRoot/PricingProbe.cs.txt" "$Source/$core/Caching/PricingProbe.cs"
$cost = "$core/Services/FusionModelCostReader.cs"
$loader = 'IModelCostReader'
if (-not (Test-Path (Join-Path $Source $cost))) {
    # The ADR 0010 baseline predates the split between billing reads and management.
    $cost = "$core/Services/FusionModelCostService.cs"
    $loader = 'IModelCostService'
    Replace-Once "$core/Caching/PricingProbe.cs" 'FusionModelCostReader' 'FusionModelCostService'
    Replace-Once "$core/Caching/PricingProbe.cs" 'IModelCostReader' 'IModelCostService'
}
Replace-Once $cost 'private DateTime Now =>' @"
internal $loader ProbeLoader => _inner;
    internal void ProbeSkipLocal() => _localEntry.SkipMemoryCacheRead = _positiveEntry.SkipMemoryCacheRead = true;
    private DateTime Now =>
"@
Replace-Once $cost 'var key = $"costs:{await _generation.GetAsync(Domain, token)}:{logicalKey}";' @'
var sample = PricingProbe.Begin();
            var key = $"costs:{await _generation.GetAsync(Domain, token)}:{logicalKey}";
            sample.Generation = PricingProbe.Since(sample.Start);
'@
Replace-Once $cost 'loaded = await load(cancellation);' @'
var db = System.Diagnostics.Stopwatch.GetTimestamp();
                        loaded = await load(cancellation);
                        sample.Database = PricingProbe.Since(db);
'@
Replace-Once $cost 'var value = result.Value?.ToDomain();' @'
var bytes = GC.GetAllocatedBytesForCurrentThread();
                var copy = System.Diagnostics.Stopwatch.GetTimestamp();
                var value = result.Value?.ToDomain();
                sample.Copy = PricingProbe.Since(copy);
                sample.Bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
                PricingProbe.Finish(sample, local.HasValue, loadedThisAttempt, result.Value);
'@
Replace-Once "$core/Caching/ApplicationCacheSerializer.cs" 'JsonSerializer.Deserialize(data, Metadata<T>())' 'PricingProbe.Decode(data, Metadata<T>())'
Replace-Once "$core/Caching/ApplicationRedisCache.cs" 'ObserveAsync(() => _inner.GetAsync(key, token).WaitAsync(_readTimeout, token), "redis_read");' @'
ReadTimedAsync(key, token);
    private Task<byte[]?> ReadTimedAsync(string key, CancellationToken token)
    {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        return PricingProbe.ReadAsync(key, ObserveAsync(() => _inner.GetAsync(key, token).WaitAsync(_readTimeout, token), "redis_read"), start);
    }
'@
Replace-Once 'Services/ConduitLLM.Gateway/Program.cs' 'Program.ConfigureEndpoints(app);' @'
Program.ConfigureEndpoints(app);
_ = ConduitLLM.Core.Caching.PricingProbe.WatchAsync(app.Services, app.Lifetime.StopApplication);
'@
