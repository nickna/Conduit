# Check provider cancellation observations

The [runtime matrix](../README.md) uses this [loopback provider](Provider.cs)
for both the frozen workload client and the [pressure client](../Pressure/PHASE2.md).
It keeps the original wire format and pacing while recording where and when
the provider first observed cancellation. Keep earlier version 1 evidence
separate.

## Run the fixture tests

From the repository root in PowerShell 7, switch to this directory so the
[local SDK pin](global.json) selects exactly 10.0.404. The [test executable](Tests/Program.cs)
needs no running Gateway, database or provider credentials.

```powershell
Push-Location scripts/qualification/ProviderV2
try {
    dotnet run --project Tests/Conduit.ProviderV2.Tests.csproj -c Release -p:UseSharedCompilation=false
} finally {
    Pop-Location
}
```

Check for a zero exit code and `"passed": true` in the JSON output. To save
a copy, append `--` and a fresh absolute file path to the `dotnet run`
command. The parent directory must exist. The tests reproduce callback
removal during cancellation, check concurrent updates and serialize
snapshots taken before and after completion.

## Inspect a matrix run

1. Match the retained `*-provider-identity.json` to the process started by
   [run-matched.ps1](../run-matched.ps1). It checks the PID, architecture,
   runtime 10.0.15, SDK 10.0.404 and assembly SHA-256. Each cohort and run
   gets a fresh provider process. The [matrix](../run-runtime-matrix.ps1)
   also checks for missing, changed or extra published files.
2. Check `/observations?prefix=<logicalCaseId>` in the retained
   `*-provider.json`. The wire `schemaVersion` remains 1. The response
   and each request carry `providerObservationVersion=2`. The
   [validator](../qualification.py) compares these observations with the
   ones embedded in the client report.
3. Read `handlerEndTicks` before interpreting [snapshot fields](Models.cs).
   A zero value marks a request still in progress. Only the ID and accepted
   time describe progress. A final snapshot includes the completed handler's
   results and one consistent copy of its cancellation evidence.

[CancellationEvidence](CancellationEvidence.cs) records the first timestamp
and source together. A later callback can fill `rawCallbackTicks` without
changing that first observation.

| `cancellationEvidence.source` | Interpretation |
| --- | --- |
| `request-aborted-callback` | The callback ran first. Its raw timestamp must equal `cancellationTicks`. |
| `request-aborted-observed-at-catch` | The handler caught an `OperationCanceledException` or `IOException` and confirmed `RequestAborted.IsCancellationRequested`. The timestamp is the observation time at catch. The raw callback time can remain zero if the registration was disposed. |
| `null` | No observed cancellation. Both timestamps must be zero. |

An exception alone cannot establish cancellation. The timestamp does not
tell when the client initiated cancellation. Use the full matrix to verify
protocol results and charges.
