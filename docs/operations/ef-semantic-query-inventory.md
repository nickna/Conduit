# Compare EF query call sites across build profiles

Use the [collector](../../scripts/aot/collect-ef-query-inventory.ps1) to find
which methods the compiler binds in Admin and Gateway. One record represents
a compiler call site. To verify which queries actually run, use the
[PostgreSQL parity tests](../architecture/persistence.md) and
[native process gate](gateway-native-aot-feature-matrix.md#native-process-gate).

## Collecting evidence

Run from the repository root with PowerShell 7, Git and the SDK selected by
[global.json](../../global.json). Choose a fresh directory on a host that
allows private directory permissions. Collection needs no database.

```powershell
pwsh -NoProfile -File scripts/aot/collect-ef-query-inventory.ps1 `
  -SourceRevision HEAD `
  -ArtifactDirectory artifacts/ef-query-inventory/my-fresh-capture `
  -CommandTimeoutSeconds 300
```

The default run extracts a separate copy of one `git archive` for each
service and profile. Local service edits are excluded. Both profiles use
Release builds. The `normal` profile sets `PublishAot=false`. The `native`
profile sets `PublishAot=true` and compiles with `CONDUIT_NATIVE_AOT`.
Select `win-x64` or `linux-x64` with `-NativeRuntime`. This pass stops before
linking and leaves experimental EF tooling disabled.

The collector builds the [analyzer](../../tools/ConduitLLM.EfQueryInventory/)
from a separate copy of the local tool source. To supply a built DLL instead,
use `-AnalyzerAssemblyPath`. The collector copies and hashes it but records
its source identity as `UNKNOWN`.

For a narrower comparison, select the service and profile explicitly.

```powershell
pwsh -NoProfile -File scripts/aot/collect-ef-query-inventory.ps1 `
  -Profiles normal -Services admin `
  -ArtifactDirectory artifacts/ef-query-inventory/admin-release
```

## Records and integrity checks

Start with `inventory.json` and the [inventory schema](../../scripts/aot/ef-query-inventory.schema.json).
Each `graphs/<profile>-<service>/inventory.json` links to per-project
`compiler-inputs.b64` and `diagnostics.sarif`. The collector injects the
analyzer through an isolated `CustomAfterMicrosoftCommonTargets` import.

| Diagnostic | What it establishes |
| --- | --- |
| `CEQ0000` | One compilation sentinel with syntax-tree checksums, defines and reference identities |
| `CEQ0001` | A resolved call with target and original symbols, caller, assembly, span, source checksum, root and expression dependencies |
| `CEQ0002` | A query-shaped name in inactive preprocessor text, without a bound symbol |

On failure, inspect the stage in `inventory.json` and the arguments, logs,
exit code and process receipts in `commands/<stage>/`. Keep the original
capture private. The collector checks project completeness, analyzer errors,
sentinels, compiler inputs and tracked source checksums against the archive.
Generated trees can exist only in memory. The collector also pins the
[bounded process and private path helpers](../../scripts/aot/measure-native-container.ps1).
Review helper changes before updating the pin.

If the compiler succeeded but reconciliation failed, retry with `-Resume`
and the original `-ArtifactDirectory`, profiles, services and runtime.
Resume rechecks the sealed inputs, references, SARIF and command output.
A failed build, missing seal or changed arguments require a fresh capture.
See [analyzer tests](../../Tests/ConduitLLM.EfQueryInventoryTests/README.md)
and [resume checks](../../Tests/ConduitLLM.EfQueryInventoryTests/ResumeContracts.ps1).

## Reading the result

- `status=captured` and graph `complete=true` mean the requested compiler
  inputs reconciled. Runtime reachability remains `UNKNOWN`. Collection
  cannot establish full runtime coverage, native publication or repository parity.
- Check the root and expression dependencies even for `ef.sync-enumeration`.
  An `unknown` root might refer to an in-memory helper. The analyzer records
  execution calls on `DbCommand`, `DbBatch` and their subclasses as `ado`.
  A batch contributes one call site regardless of how many statements it
  contains. Simple `GetDbConnection` access does not count as execution.
- Treat inactive text and the conditional exclusion ledger as search hints.
  Files outside the compilation can match on comments or strings. Implicit
  enumeration, unlisted APIs such as `Enumerable.ToLookup`, generated
  expressions and callbacks can escape detection.
- Compare by source-relative project and file, span, exact symbol and
  classification. Shared projects appear under both hosts. Deduplicate
  their call sites before totaling counts and preserve the original receipts.
