# Batch qualification record

Local release checks on December 4, 2026 cover the Phase 8 working tree based on `13e364c7e`. The provider transport fixtures use synthetic inputs and cannot attest to a vendor account's rate card, queue or invoice. Record a separate live result per provider before enabling production. See the [rollout, canary and drain procedure](batch-rollout.md).

## Results

| Check | Local evidence |
| --- | --- |
| Official SDK and admission drain | OpenAI, Groq and DeepInfra each passed the same Python SDK workflow on a local Gateway with the production adapter, worker, PostgreSQL and Redis. Each adapter produced a completed mixed-outcome job and a partially completed cancelled job. Six manifest rows reconciled to two ledger debits per provider. The next create failed after disabling admission while the original job remained readable, cancellable and billable. No synchronous inference call occurred. |
| Recovery and accounting | 26 PostgreSQL, billing, private storage and Admin integration cases passed, including competing claims, lost create responses, throttling, redelivery, expiry and cancellation. Fourteen Redis spend and shutdown fault cases passed. |
| NativeAOT | The published Windows x64 persistence executable passed against PostgreSQL. Two published Gateway processes shared private file bytes, enforced deletion and disabled admission, and exported fresh jobs and held-funds samples. Linux execution is wired into the existing native CI workflow. |
| SDK regression and contracts | The official Node and Python synchronous SDK regression passed. Both OpenAPI specs and both generated WebAdmin clients matched the repository byte-for-byte across two isolated generations. Both contracts passed validation. |
| Release build and contracts in .NET | The full Release solution built. All 587 batch and OpenAPI unit cases and all 292 serialization cases passed. |
| WebAdmin | All 504 Jest tests passed. A production Next server with ephemeral signed test sessions and a loopback Admin fixture served both batch pages, forwarded the operator identity and filters, streamed private files, rejected unauthorized access and cross-origin cancellation, and reflected an accepted cancellation on the next read. Browser hydration and sign-in to a hosted Clerk tenant were outside this check. |
| Observability | Grafana 13.1 loaded all seven alerts in a disposable container. Their expressions passed all 16 promtool checks across healthy, firing and missing-data scenarios. The SQL and Redis source tests distinguish an empty queue from missing or stale evidence. |

## Capacity

The Release integration test used a fresh Windows x64 test process, PostgreSQL 17 and private S3-compatible storage on localhost. Its input contained 50,000 rows and exactly 200,000,000 bytes. The rewritten provider file was 193,550,000 bytes.

| Operation | Elapsed time |
| --- | ---: |
| Parse multipart, validate rows and upload privately | 3.733 s |
| Select route, tokenize and persist the 50,000-row manifest | 6.329 s |
| Stream the worker's rewritten provider file | 3.241 s |

The process started at 271.48 MiB RSS and peaked at 344.95 MiB. These are process measurements from one local run. They exclude the database, object storage process, live provider latency and concurrent uploads. The downloaded file retained its checksum. A second virtual key could not open it. The test rejected one excess byte and one excess row without publishing an extra object, rejected the projected file at Groq's 100 MB limit, and reclaimed eligible expired/orphan objects while preserving an active input.

## Reproduce the checks

Use a Release build, Docker, .NET from `global.json`, and the locked dependencies under `WebAdmin` and `tools/openapi`. Install the Python SDK from `tools/openapi/sdk-smoke/requirements.txt`. Use `CONDUIT_SMOKE_PYTHON` if the interpreter is outside PATH. No vendor key is needed for these checks.

```sh
dotnet test Tests/ConduitLLM.IntegrationTests -c Release --filter Component=BatchFileCapacity --logger "console;verbosity=detailed"
dotnet test Tests/ConduitLLM.IntegrationTests -c Release --filter "Component=BatchProviderSdkSmoke|Component=OpenAiSdkSmoke"
dotnet test Tests/ConduitLLM.IntegrationTests -c Release --filter "FullyQualifiedName~BatchWorkerRecoveryTests|FullyQualifiedName~BatchBillingLifecycleTests|FullyQualifiedName~BatchRuntimePersistenceParityTests|FullyQualifiedName~AdminBatch|FullyQualifiedName~BatchOperationsMetrics|FullyQualifiedName~BatchObjectStorageTests"
dotnet test Tests/ConduitLLM.FaultInjectionTests -c Release --filter "FullyQualifiedName~BatchJobSpendTests|FullyQualifiedName~BatchSpendShutdownFaultTests"
dotnet test Tests/ConduitLLM.Tests -c Release --filter "FullyQualifiedName~Batch|FullyQualifiedName~ConduitLLM.Tests.OpenApi."
dotnet test Tests/ConduitLLM.SerializationTests -c Release
python -m unittest discover -s tools/batch -v
npm --prefix tools/openapi run verify:offline
npm --prefix tools/openapi run validate:openapi
npm --prefix WebAdmin test -- --runInBand
npm --prefix WebAdmin run build
node WebAdmin/scripts/smoke-batch-standalone.mjs
```

The NativeAOT workflow publishes and runs the PostgreSQL persistence probe and the [two-Gateway probe](../../Tests/ConduitLLM.GatewayNativeAotTests/README.md). Workflow artifacts retain the CI test results for each candidate revision. Run the published probes against disposable infrastructure only.

## Deployment evidence

| Provider | Dedicated test deployment, observed usage and approved vs. settled charge | Production admission |
| --- | --- | --- |
| OpenAI | Pending | No rollout performed |
| Groq | Pending | No rollout performed |
| DeepInfra | Pending | No rollout performed |

The [release issue records the local results and tested drain](https://github.com/nickna/Conduit/issues/1803#issuecomment-7432933911). For live results attach only the local job ID, tested revision, instance, approved model/rates, usage, charges and operator verdict. Keep provider credentials, account secrets, customer payloads and file contents out of the record.
