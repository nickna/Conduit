# Managed allocation diagnostics

For [managed qualification](../README.md), collect allocations on native
Linux separately from timing runs. Use `metric=precise` for calibrated
process totals or `metric=allocation` to reproduce the callback diagnostic.
Both the [Gateway](../run-runtime-matrix.ps1) and [Admin](../AdminCache/run-admin-cache-matrix.ps1)
runners support separate focused measurements. Compare only the service
and workload you measured. Preserve ordinary raw samples and exclude
affected allocations from comparisons. Neither method can recover a
missing historical heap inventory.

## Precise process samples

On .NET 10.0.15, the [Server GC total](https://github.com/dotnet/runtime/blob/a3788b71495457354b64ca8040b6ded5ff6ca4f9/src/coreclr/gc/gc.cpp#L51859)
omits inactive heaps. Dynamic adaptation can retire or reactivate a heap between endpoints.
Even a positive raw delta can therefore be wrong. The [upstream fix](https://github.com/dotnet/runtime/pull/131069)
includes those heaps. The .NET 11.0.0 arm uses the public precise process counter unchanged.

The runners build the isolated observer with `-p:AccountRetiredHeaps=true`.
On .NET 10, [RetiredHeapCounter](../ObserverV2/RetiredHeapCounter.cs) reads
private CoreCLR fields in its own process without changing GC policy.
**Keep this unsupported diagnostic out of product builds.** It checks the
architecture and module hash before reading the layout. Review every new
runtime binary even if its version string matches.

### Validate a run

1. Check `calibration.json` from the [calibration script](../run-retired-calibration.ps1).
   Its [separate process](../ObserverV2/Calibration/Program.cs) sums thread
   allocations during busy and quiet periods on the same host and forces
   a collection between them. Retain every attempt. The service runners
   also force collections outside active measurement windows. The
   [Gateway runner](../run-matched.ps1) does so before its idle window and
   after each case. The [Admin runner](../AdminCache/run-admin-cache.ps1)
   does so after its steady window.
2. Require agreement within **1%** of the thread total on every corrected
   attempt. Within 12 attempts, a heap transition must restore a nonzero
   amount and the raw error must exceed 1%. Otherwise the calibration failed.
3. Check the two heap inventories around each
   `GC.GetTotalAllocatedBytes(precise: true)` read. Active and maximum heap
   counts, transition count and inactive bytes must match. Reject inconsistent
   live totals. These checks cannot guarantee an atomic read.
4. Add the cumulative inactive heap bytes to each endpoint, preserving the
   runtime's adjustment for unused allocation contexts. Subtract corrected
   endpoints. Reactivation can make the inactive contribution negative.

To replay a retained calibration, run from the repository root and supply
the path to the job's file and its exact architecture (`X64` or `Arm64`).

```powershell
python scripts/qualification/retired_heaps.py /path/to/calibration.json X64
```

A successful [replay](../retired_heaps.py) exits silently with code zero.
The [Gateway](../stream_control.py) and [Admin](../admin_control.py)
analyzers also recompute measured windows. Keep calibration tolerance
separate from the [paired comparison limit](../../../docs/operations/dotnet11-streaming-qualification.md#decision-rule).

### Reviewed Linux images and symbols

Use [dotnet-symbol](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/dotnet-symbol)
against the actual shared framework module. The ARM64 image can also be obtained from
`Microsoft.NETCore.App.Runtime.linux-arm64` version 10.0.15. Verify matching GNU build IDs
on module and debug image, then check both SHA-256 values. Symbol downloads are for layout
review only. Measurement jobs use the pinned module hash and require no debugger.
Use a fresh Linux working directory and substitute the actual module path.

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

With `metric=allocation` the [build script](build.sh) uses Git to fetch the
pinned runtime sources and `clang++` to compile [counter.cpp](counter.cpp).
Use the same `allocation/counter.so` on every arm of one block. Verify its
SHA-256 against the recorded configuration.

The profiler sums aligned object sizes synchronously. Each process must
[match a known sequence](../ObserverV2/AllocationCounter.cs) exactly against
the allocating thread. Reject missing callbacks, size lookup errors and
nonpositive deltas. In every candidate window, require agreement within 1%
of the .NET 11 precise process delta even if the identical controls agree.
Callback overhead changes execution. Exclude these runs from comparisons
of CPU, latency, throughput and memory.
