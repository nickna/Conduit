# NativeAOT build and image verification

Use the [NativeAOT workflow](../../.github/workflows/native-aot.yml) to
verify a canary. Production releases use the [managed runtime](dotnet11-managed-qualification.md).

| Check | What a pass establishes |
| --- | --- |
| [Analyzer and native linker](#compiler-and-linker-checks) | Both hosts meet separate warning baselines. The OpenAPI smoke test starts the published executables. |
| [Process gate](gateway-native-aot-feature-matrix.md#native-process-gate) | The tested workflows run against disposable backing services. |
| [Packaged image](#packaged-image-verification) | The local image contains the recorded payload and runs its packaged entrypoint. |
| [Canary qualification](native-aot-canary.md) | The evaluator checks the exact registry digest, workload comparisons, monitoring and rollback evidence against the promotion policy. |

## Compiler and linker checks

Run the [analyzer build](../../scripts/aot/aot-audit.ps1) from the repository
root. It rebuilds Admin and Gateway with `ConduitAotAudit=true`. It checks
trimming, source generation and native feature selection without running the
native linker.

```powershell
./scripts/aot/aot-audit.ps1
```

Review `artifacts/aot-audit/diagnostics.json`, `summary.md` and the two build
logs. New groups or increased counts relative to the [analyzer baseline](../../scripts/aot/warning-baseline.json)
fail the check. Use `-UpdateBaseline` only after reviewing the changed warnings.
For a package rejection, check [dependency boundaries](aot-dependency-boundaries.md).

Run the [native publisher](../../scripts/aot/publish-native.ps1) on Linux x64.
Use a fresh artifact directory for every attempt. The publisher claims its
output and keeps logs and partial files even on failure.

```powershell
./scripts/aot/publish-native.ps1 -ArtifactDirectory artifacts/native-aot
./scripts/aot/native-smoke.ps1 -ArtifactDirectory artifacts/native-aot
```

The native linker can discover additional warnings in closed generic types and
EF expressions. The publisher checks both host logs against a
[separate baseline](../../scripts/aot/linker-warning-baseline.json).
To replay the check against existing logs, run

```powershell
./scripts/aot/evaluate-native-linker-warnings.ps1 `
  -ReportDirectory artifacts/native-aot/reports `
  -BaselinePath scripts/aot/linker-warning-baseline.json
```

Inspect `linker-diagnostics.json` and `linker-summary.md` in the report
directory. An update to the linker baseline requires both service logs.
The [native CI workflow](../../.github/workflows/native-aot.yml) also runs
the [PostgreSQL store](../../scripts/aot/persistence-native-smoke.ps1) and
[converter](../../scripts/aot/persistence-converter-native-smoke.ps1) probes
against disposable infrastructure before the two-host and Gateway checks.

## Compiled model

When the EF model changes, regenerate the
[checked-in model](../../Shared/ConduitLLM.Configuration/Data/CompiledModels/).
Use a dedicated PowerShell session and a disposable development database.
The generator flag omits query filters from the [EF model](../../Shared/ConduitLLM.Configuration/Data/ConfigurationDbContext.cs).
Close the session before running services, tests or migrations.

```powershell
dotnet tool restore
$env:ConduitEfTooling = 'true'
$env:CONDUIT_EF_COMPILED_MODEL = 'true'
$env:DATABASE_URL = 'postgresql://user:password@localhost:5432/conduitdb'
dotnet ef dbcontext optimize --project Shared/ConduitLLM.Configuration --startup-project Shared/ConduitLLM.Configuration --context ConduitDbContext --output-dir Data/CompiledModels --namespace ConduitLLM.Configuration.Data.CompiledModels --nativeaot --configuration Release
./scripts/aot/normalize-compiled-model.ps1
./scripts/aot/normalize-compiled-model.ps1 -Check
```

Preserve the `using Model = ConduitLLM.Configuration.Entities.Model;` alias
in `ModelEntityType.cs`, `ModelProviderTypeAssociationEntityType.cs` and
`ModelSeriesEntityType.cs` to avoid an EF type name collision.
[Normalization](../../scripts/aot/normalize-compiled-model.ps1) reapplies the
reviewed `IL3050` exceptions only to the selected generated `Create` methods.
CI checks that exact set. Follow the [migration guide](../../scripts/migrations/README.md)
for schema changes. The [compiler inventory](ef-semantic-query-inventory.md)
helps locate EF calls in each build profile.

## What a publish records

The loose Admin, Gateway and protocol-probe publishes share one build ID.
`reports/publish/<buildId>/` contains immutable `conduit-native-publish`
manifests. Each records the service, runtime identifier, Git revision and
dirty state when available, publish interval, properties, resolved SDK,
compiler, linker and executable identity. `reports/native-baselines.json`
links to these manifests by relative path and SHA-256. The OpenAPI smoke test
can update timing metrics without modifying the manifests.

The [build checks](../../scripts/aot/native-publish-build.ps1) verify the
captured toolchain, fresh object and binary paths and exact executable bytes.
The [manifest checks](../../scripts/aot/native-publish-evidence.ps1) cover
every runtime file, including hidden and nested files after symbol separation.
Paths retain case and use forward slashes. The inventory includes byte lengths
and SHA-256 hashes. Links and special files fail verification. If Unix file
inspection fails, run the [file-type tests](../../scripts/aot/test-native-evidence-file-types.ps1)
to check both native metadata inspection and the bounded `stat` fallback.

## Image build and source

Build local [Admin](../../Services/ConduitLLM.Admin/Dockerfile.native) and
[Gateway](../../Services/ConduitLLM.Gateway/Dockerfile.native) images from the
repository root on Linux x64. Both run the native executable as a non-root
user. The image health check probes `/health/live`. Check `/health/ready`
separately before routing traffic. The `symbols` target retains debug symbols.

```powershell
docker build --file Services/ConduitLLM.Admin/Dockerfile.native --tag conduit-admin-native:local --build-arg TARGETARCH=amd64 .
./scripts/aot/verify-native-image.ps1 -Image conduit-admin-native:local -Service admin

docker build --file Services/ConduitLLM.Gateway/Dockerfile.native --tag conduit-http-native:local --build-arg TARGETARCH=amd64 .
./scripts/aot/verify-native-image.ps1 -Image conduit-http-native:local -Service http
```

Each Dockerfile uses the [image publisher](../../scripts/aot/publish-native-image.ps1).
To inspect the payload before packaging, select `admin` or `gateway` with
an empty output directory.

```powershell
./scripts/aot/publish-native-image.ps1 -Service admin -ArtifactDirectory artifacts/admin-image-review
```

The publisher builds the application and `conduit-health-probe` separately,
checks both linker logs and assembles the payload under `/app`. The image
holds three records in `/conduit-evidence`.

| Record | Verification |
| --- | --- |
| `application.json` | Application executable, toolchain and entire assembled payload |
| `health-probe.json` | Health executable, toolchain and the same assembled payload |
| `image-publish.json` | Both manifest hashes, one build ID, service, runtime identifier, build metadata, durations and sizes |

For CI and release builds, the Git context's `ref` and `checksum` must both
match the full declared commit. The jobs retain `.git` with
`BUILDKIT_CONTEXT_KEEP_GIT_DIR=1` and set `NATIVE_SOURCE_POLICY=require-clean-git`.
The publisher checks the actual Git state before and after compilation.
A filtered local build can record an unavailable revision. Supplying a commit
argument or an OCI label cannot restore missing source provenance.

## Packaged image verification

For qualification, pull the [candidate images](native-aot-canary.md#image-contract)
by digest and set the variables below to those exact references. Give the
[verifier](../../scripts/aot/verify-native-image.ps1) a new output directory
per attempt. The Gateway image is published as `http`. The verifier accepts
`http` or `gateway` and records `gateway`.

```powershell
./scripts/aot/verify-native-image.ps1 -Service admin -Image $adminImageByDigest -ArtifactDirectory artifacts/native-image/admin
./scripts/aot/verify-native-image.ps1 -Service http -Image $gatewayImageByDigest -ArtifactDirectory artifacts/native-image/gateway
```

Retain both `packaging` and `runtime`. When `-ArtifactDirectory` is omitted,
look in `artifacts/native-containers/<service>/<run-id>/`.

1. The [entrypoint driver](../../scripts/aot/native-image-entrypoint.ps1)
   resolves the image once and inspects a stopped container from that local
   image ID. It checks configuration, labels, ownership, modes, exported files
   and embedded manifests. The [archive reader](../../scripts/aot/native-image-runtime-archive.ps1)
   extracts only `/app` and `/conduit-evidence` into a fresh directory.
2. The verifier confirms removal of its inspection container before saving
   `packaging/packaging-evidence.json`. Its `ociAssociation` records
   `image-observations.json`, `oci-association.json` and `image-save.tar` by hash.
3. A second isolated container runs the packaged OpenAPI exporter without an
   external network. The driver validates the exit status and JSON, checks
   container ownership, stops any running process, confirms removal and
   rechecks the package and OpenAPI bytes. Only then can `runtime/evidence.json`
   record success. Preserve failed attempts in place and retry with fresh output.

## Troubleshoot an OCI association hold

Use Docker's containerd image store. Classic image stores can run a local
smoke test while missing the descriptors required for qualification.
The [OCI verifier](../../scripts/aot/native-image-oci-association.ps1)
distinguishes the requested index or image manifest, the container's selected
Linux/amd64 manifest, its config and layers, and the local image ID.

For offline verification, save the observed immutable image ID without a
`--platform` filter. Call `Get-NativeImageOciArchiveAssociation` with
`-ArchivePath`, `-RequestedImage`, `-ImageObservation` (`id`, `descriptor`)
and `-ContainerObservation` (`id`, `image`, `imageManifestDescriptor`).
Require `associationStatus=verified` and `descriptorChainVerified=true`.

The [hosted check](../../.github/workflows/native-aot.yml) requires exactly one
schema-2 package matching the service, requested image and clean `GITHUB_SHA`.
It verifies the selected manifest and requires no hold reasons. The local
verification leaves `registryDigestQualification=false`. To measure an image,
pass the retained `packaging` directory to the
[benchmark collector](native-aot-canary.md#reproducible-comparison). It replays
the package against the exact registry digest. Rebuilding from the same source
creates a different build ID and requires a new measurement.
