# Measure SSE receive-buffer pressure

Use the [qualification runner](../README.md) for current measurements.
The [original README](README.md) and [catalog](catalog.json) are
[frozen inputs](../frozen-inputs.json). Preserve their bytes, including
historical build paths and commands. The [matrix script](../run-runtime-matrix.ps1)
builds the client with SDK 10.0.404 and runs it against a separate
[loopback provider](../ProviderV2/README.md). Each source on the same native
Linux host uses the same client and provider binaries.

## Choose a profile

| `-Profile` | What runs | What to inspect |
| --- | --- | --- |
| `pressure` | All four [64 KiB cases](../pressure-native-catalog.json) with standard and enhanced SSE, each with fast and paced reads | `summary.json`, per-request reports and accounting receipts |
| `pressure-diagnostic` | Only the original 8 KiB `pressure-standard-fast` case, once per source | TCP observations from `ss -tinm`, host settings and `qualification-state.json` |

Run each profile with its own fresh output and accounting state. The
[workflow](../../../.github/workflows/runtime-qualification.yml) runs them
as separate jobs. The 8 KiB diagnostic requires `ss`. A recognized
[deadline failure](../diagnostic-policy.ps1) can complete diagnostic
collection while the request still fails protocol validation. Unexpected
errors fail collection. This profile grants no performance or financial
approval. A successful 64 KiB run cannot clear an 8 KiB failure.

To check frozen inputs and deadline handling locally without starting any
services, run from the repository root in PowerShell 7.

```powershell
$results = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString('N'))
./scripts/qualification/verify-frozen-inputs.ps1 -OutputPath "$results/inputs.json"
./scripts/qualification/test-pressure-diagnostic-policy.ps1 -OutputPath "$results/deadlines.json"
```

## Interpret the 64 KiB comparison

Each case sends one request with 10,000 content chunks and no warmup. After
the [initial marker](../ProviderV2/Models.cs), each chunk has 1,024 characters
plus a separator. The [paced client](Client.cs) limits reads to 4,096 bytes
and waits 2 ms before each read. Both readers request the same receive buffer.
Check the actual OS value in `sockets[]`.

1. Confirm that [validation](../qualification.py) passed for each response,
   including content, usage, `[DONE]`, EOF and timing evidence. At the default
   five repetitions, expect 20 requests and USD 0.0015 in synthetic charges
   per source. The historical Responses exception never applies to these SSE cases.
2. Compare fast and paced reads within each runtime and dialect using
   [`pressureContrasts`](../summarize.py). Keep client duration, Gateway
   CPU, allocations and sampled peak working set separate.
3. Check whether the provider's span from first content write to last awaited
   application flush also increased. A slower client alone cannot establish
   upstream pressure. Retain unchanged and adverse results. These spans do
   not measure wire completion, and one request per case and run cannot
   establish p99 latency or production capacity.
