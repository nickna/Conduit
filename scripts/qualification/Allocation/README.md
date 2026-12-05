# Managed allocation diagnostics

Use `metric=precise` in a separate native Linux block. The ordinary matrix continues to
preserve its raw measurements and exclude affected allocation comparisons. Neither method
here can recover a missing historical heap inventory.

## Precise process samples

On .NET 10.0.15, the [Server GC total](https://github.com/dotnet/runtime/blob/a3788b71495457354b64ca8040b6ded5ff6ca4f9/src/coreclr/gc/gc.cpp#L51859)
omits inactive heaps. Dynamic adaptation can retire or reactivate a heap between endpoints.
Even a positive raw delta can therefore be wrong. The [upstream fix](https://github.com/dotnet/runtime/pull/131069)
includes those heaps. The .NET 11.0.0 arm uses the public precise process counter unchanged.

For the .NET 10 arm, build the isolated observer with `-p:AccountRetiredHeaps=true`.
[RetiredHeapCounter.cs](../ObserverV2/RetiredHeapCounter.cs) reads private CoreCLR fields
in its own process. This is an unsupported, version-specific diagnostic. It makes no writes
to runtime state and leaves the service's GC policy unchanged. Keep it out of product builds.
It rejects an unreviewed runtime hash or architecture before reading the layout. A runtime
update requires a new review even if its version string matches.

At each endpoint, bracket `GC.GetTotalAllocatedBytes(precise: true)` with two heap inventories.
Require matching active and maximum counts, transition counts and inactive byte totals.
Reject inconsistent live totals. Add the inactive heaps' cumulative small and other object
allocation totals to the **endpoint**, retaining the runtime's own adjustment for unused
allocation contexts. Subtract corrected endpoints. Reactivation can make the inactive
contribution to a window negative. The bracket checks detect observed changes but provide
no runtime lock or public guarantee of atomicity.

Each job first runs [a separate calibration process](../ObserverV2/Calibration/Program.cs)
on the same native host. It sums independently measured thread allocations during parallel
and quiet phases. A forced collection belongs only to this calibration process. Retain all
attempts. Require agreement within 1% on **every** corrected attempt. Within 12 attempts
the test must exercise a real heap transition with nonzero restoration and a raw discrepancy
greater than 1%. Otherwise the method is unverified on that job. Small residuals include
thread creation, observer and other process work outside the counted thread intervals.
Replay with `python scripts/qualification/retired_heaps.py calibration.json X64` or `Arm64`.
The focused analyzers also validate each measured endpoint and recompute paired deltas.
The calibration tolerance is independent of the 5% comparison threshold.

### Reviewed Linux images and symbols

Use [dotnet-symbol](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/dotnet-symbol)
against the actual shared framework module. The ARM64 image can also be obtained from
`Microsoft.NETCore.App.Runtime.linux-arm64` version 10.0.15. Verify matching GNU build IDs
on module and debug image, then check both SHA-256 values. Symbol downloads are for layout
review only. Measurement jobs use the pinned module hash and require no debugger.

```sh
dotnet tool install dotnet-symbol --version 10.0.750501 --tool-path ./tools
./tools/dotnet-symbol --symbols --output . /path/to/libcoreclr.so
readelf -n /path/to/libcoreclr.so libcoreclr.so.dbg
sha256sum /path/to/libcoreclr.so libcoreclr.so.dbg
nm -C libcoreclr.so.dbg | grep -E 'SVR::gc_heap::(total_change_heap_count|n_max_heaps|n_heaps|g_heaps)$'
llvm-dwarfdump-21 --name=gc_heap --show-children libcoreclr.so.dbg
```

Use the module-relative addresses of those four globals and the DWARF
`DW_AT_data_member_location` of `total_alloc_bytes_soh` and `total_alloc_bytes_uoh`
in the Server GC heap type. Verify the field widths against the pinned runtime sources.

| Identity | x64 | ARM64 |
| --- | --- | --- |
| GNU build ID | `c75d55af618b5f1a0769385ed23079bbe267be0d` | `95c8b37b2fe3bb76eee1b50c478b70475b3a6bb3` |
| Module SHA-256 | `c2a641051bb6c968fa7beacaa396c6f3ff8c0e578f6bc375678464f060c8d9cc` | `4e15e86e5478de62779a7ccd9546665230aaa1d41ce91cfcbd4ab026df1fa754` |
| Debug SHA-256 | `a20b9845b82d29601484ed826f5cf9f6e20bce69f1803185f1ebe364faba068f` | `ffc1afb0e0f96fec99a7b1c81adedd858816cdc2033c343f47ec86a5f524a280` |

## Callback diagnostic

`metric=allocation` builds [counter.cpp](counter.cpp) against pinned official runtime
interfaces. It observes managed object allocations synchronously and sums aligned object
sizes. The same profiler binary runs on every arm of one block. Each process first requires
exact agreement with the allocating thread for a known allocation sequence. The candidate
must additionally agree within 1% with its precise process delta in every measured window.
Reject comparisons that fail this independent check even when identical controls pass.
Use the callback results only as a check on that workload. Callback overhead changes
execution and invalidates comparisons with ordinary timings.
