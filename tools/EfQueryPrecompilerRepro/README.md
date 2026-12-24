# Reproduce EF query precompilation failures

This [standalone project](EfQueryPrecompilerRepro.csproj) isolates one query
at a time. It builds the original C#, asks EF to generate interceptors, then
builds again with the generated files. [No query runs](Program.cs). You need
neither a database nor a native compiler. `--nativeaot` selects EF's generation
mode. A successful rebuild only establishes that the generated C# compiles.

Use the [query inventory](../../docs/operations/ef-semantic-query-inventory.md)
to find queries in Conduit and the [startup probe](../EfTasksStartupContract/README.md)
for EF Tasks property validation.

## Repeat a generated compilation failure

Start in a fresh PowerShell 7.2+ session at the repository root. Check
`dotnet --list-sdks` first. The [runner](Repeat-GeneratedCompilation.ps1)
pins the exact SDK with roll-forward disabled. It defaults to `10.0.401`.
These examples use `10.0.404`. The classifier matches English build errors.

```powershell
$env:DOTNET_CLI_UI_LANGUAGE = 'en-US'
pwsh -NoProfile -File tools/EfQueryPrecompilerRepro/test-GeneratedCompilation.ps1
pwsh -NoProfile -File tools/EfQueryPrecompilerRepro/Repeat-GeneratedCompilation.ps1 -Issue 1695 -SdkVersion 10.0.404
pwsh -NoProfile -File tools/EfQueryPrecompilerRepro/Repeat-GeneratedCompilation.ps1 -Issue 1696 -SdkVersion 10.0.404
```

The [classifier tests](test-GeneratedCompilation.ps1) run without EF.
Each `-Issue` run restores its own tools and uses a fresh
copy of the selected variant. **Exit 0 with the default `-Expect KnownFailure`
means the last build failed as expected.** The initial build and generation
must both succeed.

| Issue | Variant and context | Expected compiler error in the generated interceptor |
| --- | --- | --- |
| [#1695](https://github.com/nickna/Conduit/issues/1695) · [EF #37957](https://github.com/dotnet/efcore/issues/37957) | `ReadPredicate` in `ReproContext` | `CS0030` on a cast from sealed `VirtualKey` to `IInjectableService`. |
| [#1696](https://github.com/nickna/Conduit/issues/1696) · [EF #37972](https://github.com/dotnet/efcore/issues/37972) | `DiscoveryIncludeOnly` in `DiscoveryContext` | `CS1002` and `CS1003` because the generated local name `efQueryPrecompilerRepro.DiscoveryMappingPrimaryKeyProperties` contains a dot. |

Open `result.json` in the printed evidence directory under
`artifacts/ef-query-repro/issue-<number>/`. Check the stage exit codes,
logs, package assets hash and before/after hashes of inputs and generated
sources. Supply `-OutputDirectory` only with a path that does not exist.

To test a candidate, keep the baseline report and repeat with
`-Expect CompilationSuccess`. Use `-EfVersion` for the CLI and EF packages
together, `-ProviderVersion` for Npgsql and its provider, and `-SdkVersion`
for the SDK. The runner changes only the copy. A passing candidate must
produce generated sources and compile them. An earlier failure, a different
diagnostic or changed inputs invalidate the comparison.

## Compare query shapes

All 30 [variants](Variants/) passed the initial build with SDK `10.0.404`
and the [local package versions](Directory.Packages.props) of EF `10.0.12`
and Npgsql `10.0.3`. Of those, 17 failed **during generation** and 11
compiled successfully. Only the two cases above failed during the final
build.

| Context | Generation fails | Compiling control | What changes |
| --- | --- | --- | --- |
| `ReproContext` | `ExpiredKeys`, `BoolOnly`, `TimestampOnly`, `BoolLiteral` | `ExpiredKeysValueLambdas`, `BoolExpression` | A value setter triggers a null reference in `EvaluateOperand`. Supply a lambda for each value. [EF #39271](https://github.com/dotnet/efcore/issues/39271) |
| `SyncContext` | `ProviderSyncIncludes`, `ProviderSyncCaptured`, `ProviderSyncObjectLocal` | `ProviderSyncScalarControl` | Capturing an object's property fails even without includes. Copy the mapping ID to a scalar first. [EF #39272](https://github.com/dotnet/efcore/issues/39272) |
| `ToolsContext` | `ProviderToolsForeachField`, `ProviderToolsForeachLocal` | `ProviderToolsForeachScalars` | Capturing properties of the loop variable fails whether the context is a field or a local. Copy the properties to scalar locals. [EF #39272](https://github.com/dotnet/efcore/issues/39272) |
| `DiscoveryContext` | `DiscoveryChain`, `DiscoveryOneThenInclude` | See `DiscoveryIncludeOnly` above | One `ThenInclude` triggers the first-parameter check for `IQueryable`. Removing it exposes the separate compiler error. [EF #39274](https://github.com/dotnet/efcore/issues/39274) |
| `BillingContext` | `BillingCheckpoint` | `BillingLocalNoToken`, `BillingLiteralNoToken` | EF cannot resolve the unqualified constant `CheckpointId`. Both controls omit the optional token and use a local or literal. [EF #39273](https://github.com/dotnet/efcore/issues/39273) |
| `RequiredProjectionContext` | `RequiredProjection` | `RequiredProjectionAfterMaterialization` | `VisitMemberInit` fails on required init-only members. Construct the DTO after materializing its four fields. [EF #39302](https://github.com/dotnet/efcore/issues/39302) |
| `DecimalLiteralContext` | `DecimalImplicitZero` | `DecimalExplicitZero` | Use `0m` for both zero literals in the decimal conditional to match the expression type. [EF #39303](https://github.com/dotnet/efcore/issues/39303) |
| `NullableConditionalContext` | `NullableConditionalImplicit` | `NullableConditionalExplicit` | Cast to `double?` so the conditional branches have matching types. [EF #39304](https://github.com/dotnet/efcore/issues/39304) |
| `GuardedNullableIdContext` | `GuardedNullableIdValue` | `GuardedNullableIdScalar` | Design-time evaluation reads an empty nullable's `.Value` despite the guard. Capture a nonnullable scalar. [EF #39308](https://github.com/dotnet/efcore/issues/39308) |
| `MediaLongContext` | `NullableLongCoalesce` | `NullableLongCoalesceExplicit` | Convert the coalesced result explicitly to match the anonymous member's nonnullable `long` type. [EF #39309](https://github.com/dotnet/efcore/issues/39309) |

## Run any variant in isolation

Set `$variant` to a file stem and `$context` to its short context name from
the tables. Start with the passing pair below. Run the whole block again
for each pair so old interceptors cannot affect the next build.

The [repository tool manifest](../../.config/dotnet-tools.json) selects EF 11
for [migrations](../../scripts/migrations/README.md). Install the matching EF
10 tool in the scratch copy instead. Set `ReproVariant` in the environment
so both the build and EF's MSBuild workspace see the same source file.

```powershell
$sdk = '10.0.404'
$variant = 'BoolExpression'
$context = 'ReproContext'
$source = Join-Path $PWD 'tools/EfQueryPrecompilerRepro'
$work = Join-Path $PWD "artifacts/ef-query-repro/$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path "$work/Variants" -Force | Out-Null
$project = 'EfQueryPrecompilerRepro.csproj'
foreach ($file in $project, 'Directory.Packages.props', 'Program.cs', 'ReproContext.cs') {
    Copy-Item -LiteralPath "$source/$file" -Destination $work
}
Copy-Item -LiteralPath "$source/Variants/$variant.cs" -Destination "$work/Variants"
Copy-Item -LiteralPath NuGet.Config -Destination $work
'<Project />' | Set-Content "$work/Directory.Build.props"
'<Project />' | Set-Content "$work/Directory.Build.targets"
@{sdk=@{version=$sdk; rollForward='disable'}} | ConvertTo-Json | Set-Content "$work/global.json"

$previous = $env:ReproVariant
Push-Location $work
try {
    $env:ReproVariant = $variant
    dotnet tool install dotnet-ef --version 10.0.12 --tool-path ./.ef
    if ($LASTEXITCODE) { throw 'EF tool installation failed.' }
    dotnet build $project -c Release -m:1 --tl:off
    if ($LASTEXITCODE) { throw 'Initial build failed.' }
    ./.ef/dotnet-ef dbcontext optimize --project $project --startup-project $project `
      --context "EfQueryPrecompilerRepro.$context" --configuration Release --no-build `
      --output-dir Generated --namespace EfQueryPrecompilerRepro.Generated `
      --no-scaffold --precompile-queries --nativeaot
    if ($LASTEXITCODE) { throw 'Query generation failed.' }
    if (!(Get-ChildItem Generated -Recurse -Filter '*.cs' -File)) { throw 'No generated C#.' }
    dotnet build $project -c Release --no-restore -m:1 --tl:off
    if ($LASTEXITCODE) { throw 'Generated code did not compile.' }
} finally {
    Pop-Location
    $env:ReproVariant = $previous
}
```

Inspect `$work/Generated` after successful generation. The manual block
throws on any failed stage, including the expected failures in the tables.
Keep investigation notes with the originating Conduit issues
[#1660](https://github.com/nickna/Conduit/issues/1660),
[#1662](https://github.com/nickna/Conduit/issues/1662),
[#1667](https://github.com/nickna/Conduit/issues/1667),
[#1672](https://github.com/nickna/Conduit/issues/1672) and
[#1678](https://github.com/nickna/Conduit/issues/1678).
