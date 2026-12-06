# Why the first Chat requests slowed after a metrics scrape

On .NET 11 the first scrape enabled runtime async profiling as a side effect.
Excluding one trace source, with dynamic PGO still off, reduced median
completion of the first four requests from 99.9 to 58.1 ms in the local subscription test.
With the filter and normal tiering, the first four took 57.0 ms against
61.8 ms on corrected .NET 10 in a separate test.

The [qualification runner](https://github.com/nickna/Conduit/blob/e6f0ba205750b620195840225b13a104eae9316a/scripts/qualification/run-matched.ps1#L138-L171)
warms the route, scrapes metrics, then starts a fresh client.
prometheus-net 8.2.1 [matches the System.Runtime prefix](https://github.com/prometheus-net/prometheus-net/blob/v8.2.1/Prometheus/EventCounterAdapter.cs#L230-L237)
and [enables matching sources](https://github.com/prometheus-net/prometheus-net/blob/v8.2.1/Prometheus/EventCounterAdapter.cs#L206) to collect
[EventCounters](https://github.com/prometheus-net/prometheus-net/blob/v8.2.1/Prometheus/EventCounterAdapter.cs#L85). That prefix also matches the .NET 11
[AsyncProfilerEventSource](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Private.CoreLib/src/System/Runtime/CompilerServices/AsyncProfilerEventSource.cs#L105-L125).
It publishes tracing events without counters. Enabling it with no keyword
restriction activates profiling, which [changes the state machines](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Private.CoreLib/src/System/Runtime/CompilerServices/AsyncTaskMethodBuilderT.cs#L225-L269)
used by subsequent async calls. The [shared fix](https://github.com/nickna/Conduit/commit/a56a48b4791345b059dd6b633bcd3e1fdd3738c0)
excludes only that name in both hosts. Other subscriptions retain their
predicate and independent profilers can still subscribe.

## Trace immediately after the scrape

Each row is one instrumented process. The first two times run from the start
of the first measured client request to its first header write event and the first
Gateway request start, respectively. The third runs from Gateway entry to
the first outbound HTTP request start. Counts cover compilations starting
anywhere in the Gateway process during that third interval.

| Build | Client headers ms | Gateway entry ms | Entry to outbound ms | JIT starts | Profiler boxes | Async diagnostics |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| .NET 10 | 29.8 | 32.2 | 23.8 | 25 | 0 | 0 |
| Original, PGO off | 55.1 | 57.0 | 85.2 | 903 | 355 | 385 |
| Original, threshold 300 | 36.1 | 38.0 | 71.2 | 1,024 | 392 | 450 |
| Filtered, PGO off | 36.0 | 37.7 | 18.8 | 26 | 0 | 0 |

With the original subscription and PGO off, the first profiler box compilation
began 5.8 ms after the adapter's `StartListening` compilation began, before the
measured client started. Requesting threshold 300 with default PGO left hundreds of these
compilations in the first route. Filtering removed them from that interval.
Client startup also varied. No Gateway GC suspension started between the first
measured call and the earliest response headers in any trace. These single
traces add overhead, and overlapping JIT events cannot be summed as CPU time.

## Repeated runs without the trace listener

Compare rows within each experiment. Each value uses six fresh processes per
build, covering all three-build launch orders once. First four gives the
median completion time of the first four by start order. To provider measures
the same calls through synthetic provider acceptance. Other columns cover all
100 measured calls per process. Take the median of process values. For the
p95 ratio divide within each order by its .NET 10 result before taking the
median.

| Experiment | Build | First four ms | To provider ms | p50 ms | p95 ms | p95 ratio | Gateway CPU ms/call |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Threshold | .NET 10 | 66.6 | 56.8 | 23.1 | 61.0 | 1.000 | 19.4 |
| Threshold | Original, PGO off | 112.6 | 87.0 | 18.0 | 89.8 | 1.422 | 17.3 |
| Threshold | Original, threshold 300 | 126.5 | 101.3 | 20.9 | 60.4 | 0.922 | 18.6 |
| Subscription | .NET 10 | 58.4 | 45.9 | 22.8 | 61.7 | 1.000 | 18.0 |
| Subscription | Original, PGO off | 99.9 | 79.2 | 19.4 | 58.9 | 1.000 | 16.3 |
| Subscription | Filtered, PGO off | 58.1 | 47.9 | 16.7 | 55.7 | 0.922 | 14.4 |
| Tiering | .NET 10 | 61.8 | 50.5 | 21.3 | 60.9 | 1.000 | 17.6 |
| Tiering | Filtered, PGO off | 62.5 | 51.7 | 16.3 | 55.4 | 0.895 | 14.0 |
| Tiering | Filtered, defaults | 57.0 | 48.1 | 17.5 | 54.5 | 0.872 | 16.3 |

The sixth slowest call determines p95 here. In all six unfiltered processes
requesting threshold 300, the first four calls were the four slowest. Calls near
request 100 including warmups can also be slow, so removing the initial
work need not move p95 by the same amount. The [per-order results](dotnet11-scrape-local.json)
retain the 255 ms p95 in threshold experiment order four with PGO off,
all first-four times and the six slowest positions. WSL2 shared the host
with other work. There was no identical-copy control. These observations
diagnose the slowdown and cannot qualify a release.

## A separate pause near request 100

Three additional disposable processes on the original provider trial used the
same 20 warmups and 100 measured calls. Stopwatch samples immediately around
the [batch threshold await](https://github.com/nickna/Conduit/blob/aa77c9b3d0bf3834a0657e046908819582873b91/Shared/ConduitLLM.Configuration/Services/BatchAuditServiceBase.cs#L131-L144)
were aligned with the client stopwatch. On call 100 overall, the wait for
RequestLog persistence began after response headers and ended before validation.
It lasted 73.8, 84.7 and 72.9 ms respectively. The first four measured calls
had already finished. An earlier observer port conflict produced no timings.
These separate observations locate a later delay. The scrape fix leaves
queue size and acknowledgment behavior intact.

## Reproduction

1. Start with the [Linux fixture](jit-diagnostics/run.sh), fresh PostgreSQL
   16.15 and Redis 7.4.2 for each process, and managed Release builds of
   [corrected .NET 10](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097) and
   [the provider trial](https://github.com/nickna/Conduit/commit/aa77c9b3d0bf3834a0657e046908819582873b91). Use runtimes 10.0.15 and
   11.0.0 respectively. Keep the .NET 10 client and provider fixed.
   The original .NET 11 build disables dynamic PGO. For the threshold
   experiment remove `System.Runtime.TieredPGO` and set
   `System.Runtime.TieredCompilation.CallCountThreshold` to the number 300
   in the published Gateway runtime configuration. Labels describe the
   requested settings. See the [threshold study](dotnet11-tier-count.md)
   for the runtime sources and limits of checking configuration alone.
2. Build the local prototype from the provider trial by applying the
   same one-name exclusion as the shared fix via
   `Prometheus.Metrics.ConfigureEventCounterAdapter` immediately before
   `ConfigureMeterAdapter` in the Gateway. Use this build as published
   for filtered PGO off. Remove only `System.Runtime.TieredPGO` for filtered
   defaults. This prototype tests Gateway behavior only. The
   [shipping candidate](https://github.com/nickna/Conduit/commit/e6f0ba205750b620195840225b13a104eae9316a) configures the filter at
   shared endpoint registration and restores defaults in the project.
3. On Ubuntu 26.04 x64, pin Gateway, provider and client to four logical CPUs.
   Use [ObserverV2](../../scripts/qualification/ObserverV2), collect after
   readiness and record three seconds idle. Run only `chat-json` from the
   [phase 0 catalog](../../scripts/qualification/phase0-catalog.json) with four
   concurrent callers. Send 20 warmups, scrape authenticated `/metrics`,
   then measure 100 calls from a separate client. Use case IDs
   `phase0-rN-chat-json` for orders 1 through 6 and append `-warm` for
   warmups. Record Gateway process CPU around the client including adjacent
   per-thread snapshots. Scrape again 250 ms after the window. Use the
   difference of cumulative compiled method counts for the JSON diagnostic.
   Sort completion times and take ranks 50 and 95. Drain before shutdown.
   All 58 main processes including the traced runs validated 120 requests each
   with 120 logs and exactly 0.009 USD logged and debited.
4. For the separate trace runs, add a startup-hook `EventListener` to Gateway
   and client. Collect `Microsoft-Windows-DotNETRuntime` at verbose level
   with mask `0x14011` plus informational HTTP, sockets, ASP.NET Core hosting
   and Kestrel events. Buffer until exit. Align each process's event timestamps
   with the shared monotonic clock using the median offset from simultaneous
   callback stopwatch samples on non-runtime events. Match
   `MethodJittingStarted` to `MethodLoadVerbose` by OS thread and method ID.
   Count loaded names containing `AsyncProfilerAsyncStateMachineBox` or
   `AsyncStateMachineDiagnostics` separately. The JSON also records the first
   EF Core SaveChanges diagnostic events as timing landmarks. The raw event
   streams are local.
