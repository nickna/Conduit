# Earlier managed assessment for bd5ae502a

This records the CPU increases before the tiering and provider changes.
No exception was granted for this build. See the [current decision](managed-release.md).

The candidate is [bd5ae502a](https://github.com/nickna/Conduit/commit/bd5ae502ac47358e69bb68513de308d18553b084).
Use the [full candidate and fallback identities](dotnet11-projection-images.json)
for this build. [PR #1806](https://github.com/nickna/Conduit/pull/1806) contains
the product fixes, regression tests and evidence. Track the owner decision in
[#1766](https://github.com/nickna/Conduit/issues/1766). Production rollout,
merging and Native AOT promotion are separate decisions.

## Decision by target

Both native targets remain on hold. The [original limits](https://github.com/nickna/Conduit/issues/1766#issuecomment-7433863929)
still apply. Responses JSON no longer needs an exception. The remaining
controlled CPU findings need separate decisions.

| Target | Observed cost relative to corrected .NET 10 |
| --- | --- |
| Linux x64 | On Xeon 6975P-C, two slow readers used 13.21–17.12% more CPU. Paced streams used up to 8.03% more CPU after eight warmups and 6.29% more after 32. EPYC 9V45 improved in both paced windows. |
| Linux ARM64 | With slow readers, CPU rose 9.06–14.94% at concurrency two and 7.06–12.89% at concurrency eight. For large paced transfers it rose 9.03–10.34%. All three findings repeated across N2 and V3. |

The [two-client follow-up](slow-pair.md) reproduced the CPU increase against
both identical copies in both comparisons on each target. Each fresh process
served one warmup and ten measured streams. The additional CPU cost per stream
was 64–82 ms on Xeon and 49–52 ms on ARM64. Throughput, median completion,
readiness and sampled peak memory met their limits. No EPYC comparison ran
for this case. Keep the extra CPU in the capacity estimate even when client
pacing hides the cost in elapsed time.

The x64 paced result remains mixed across CPUs. Earlier Xeon comparisons also
exceeded the 5% limit. On this build the extra cost on Xeon was 32–35 CPU ms
per stream early and about 13 ms after the longer warmup. Do not generalize
either model's result to all x64 hosts. On ARM64 the eight-reader case added
9.53–10.83 CPU ms per stream while rate and median completion stayed within
limits. The larger slow transfer is a separate workload.

Any exception needs explicit owner approval for the named target, workload,
window and metric on this candidate. Use the worst observed paired median
in the linked evidence as the bound. The table rounds for readability.
All other limits and correctness requirements remain in force. Do not pool
hosts or infer production p99 from short streams.

The [broader matrix](dotnet11-billing-trial.md) has no independent identical-copy
controls with the same traffic history. Its two-client slow streams used 55% more CPU
on x64 and 27% more on ARM64. The early x64 10,000-chunk test lost 15% of
throughput with only two measured streams per process. Audio, pricing-cache
latency and memory under pressure also need deployment-specific checks.
The expanded cases flagged x64 Responses p99 (+2.96 ms) and ARM64 short
standard p95 (+2.70 ms). Treat these and mixed or failed-control results as
unresolved. Recheck the applicable cases in staging before any production
promotion. An accepted CPU cost cannot waive these separate checks.

The [two subsequent review runs](https://github.com/nickna/Conduit/issues/1766#issuecomment-7437870031)
used unchanged application sources. Mixed two-client CPU increases reached
93% on x64 and 78% on ARM64. One run also missed x64 Responses and ARM64 tool
throughput limits. Retest those mixes, memory under pressure and latency
on deployment hardware. The isolated results cannot clear the mixed cases.
One additional 8 KiB diagnostic timed out on the historical ARM64 control.
The corrected fallback and candidate completed that probe on both targets.

## Why the candidate changed

The [previous assessment](managed-release-e430f455b.md) records the initial
failures, parser fix, managed Admin context pool, custom factory corrections,
allocation calibration, WebAdmin image refresh and the earlier immutable
receipts. Its image sets and performance decisions belong to those builds.
The SDK, runtime, EF Core, Npgsql and WebAdmin inputs stayed fixed for this
follow-up. Compare the product sources with
`git diff e430f455b bd5ae502a -- Services Shared WebAdmin tools/ConduitLLM.Migrator`.

The earlier build missed Responses JSON throughput on both targets. Most of
the extra time preceded provider acceptance. The [spend investigation](spend-projection.md)
identified a full virtual-key and group read on the billing path. The EF adapter
now implements the existing two-column projection. Each call queries the current
group and exact balance. Key authentication, write paths, retries, cancellation,
locks and the typed Npgsql adapter retain their existing behavior. The
[database review](../../docs/operations/dotnet11-database-compatibility.md)
covers both PostgreSQL majors and the additional projection tests.

Keep caller-owned pricing graphs under [ADR 0010](../../docs/decisions/0010-gateway-pricing-ownership.md).
Copying those graphs made up less than 0.86% of measured local request allocations.
The isolated cache still needs attention on pricing-heavy deployments. Keep
the existing worker count and receive batch. Queue capacity remains separate
in [#1784](https://github.com/nickna/Conduit/issues/1784).

## Performance evidence

* [Native request matrix, pressure and controlled Responses and tool comparisons](dotnet11-billing-trial.md)
* [Native stream CPU and calibrated allocations](dotnet11-projection-streaming.md)
* [Two slow readers on fresh processes](slow-pair.md)
* [Earlier Admin, cache, pressure and mixed workloads](dotnet11-runtime-matrix.md)
* [Earlier stream controls, failed methods and user/system CPU breakdown](dotnet11-streaming-results.md)

The narrow read brought all seven controlled Responses JSON metrics within
their limits on both targets. The table gives the range of candidate/control
throughput ratios against both copies on two comparison hosts. The floor is
0.95. The earlier results prompted the change.

| Workload | Target | Earlier build | Two-column read |
| --- | --- | --- | --- |
| Responses JSON | x64 | 0.9315–0.9417 | 1.0053–1.0278 |
| Responses JSON | ARM64 | 0.9144–0.9389 | 0.9704–0.9774 |
| Standard tool stream | x64 | 0.9440–0.9623 | 0.9924–1.0043 |
| Standard tool stream | ARM64 | 0.9231–0.9383 | 0.9494–0.9658 |

The ARM64 tool rate and median completion each missed once in four comparisons.
Keep those results mixed. The p95 checks passed on ARM64. Failed controls
leave x64 tool p95 and ARM64 tool p99 undecided. The x64 tool p99 was mixed.
The ARM64 core comparisons used Neoverse-N2. Verify other host models before
deployment.

The sustained 10,000-chunk comparison met every measured limit with valid
controls. After 320 warmups, the next 96 streams used 27.8–29.9% less CPU
on x64 and 18.1–33.9% less on ARM64. Throughput rose 15.6–19.5% on x64
and 12.1–23.8% on ARM64. Keep this result separate from short bursts and
newly started replicas.

The large paced ARM64 case exceeded the CPU limit on both Neoverse-N2 and V3.
With a requested 64 KiB receive buffer, a 12,219,689-byte response took about
27 seconds. Median completion rose just 47–61 ms, while CPU rose 399–848 ms
per transfer. Client pacing can mask the capacity cost. Preserve the limit
on completion time independently of any CPU decision.

All sixteen calibrated Gateway allocation jobs passed. Across the four
comparisons per workload and target, paced managed bytes were 0.862–0.867
of the corrected control on both architectures, and burst bytes were
0.712–0.715. See the [calibration method](../../scripts/qualification/Allocation/README.md).
Keep the original uncorrected Server GC counters out of comparisons. These
results do not establish allocation parity outside the measured workloads.

Admin settings use the same read path as the earlier controlled Admin checks.
The new spend projection is only used in billing. Both current short Admin
checks also met their measurable limits. The earlier longer comparisons
cover authenticated settings reads and their calibrated allocations. Keep
those results tied to their original binaries.

The Gateway and Admin binaries in performance comparisons were published for
the host. They have separate identities from the packaged images. Repeat
relevant tests on the intended hardware and mix, including new replicas,
sustained traffic and peak load. A CPU increase can consume headroom even
when client pacing masks it in completion times. Both earlier hosted runners
denied unprivileged native sampling. No method-level attribution follows
from the CPU counters alone.

### Why the writer stayed unchanged

A separate WSL2 x64 experiment changed only content framing on this candidate.
It serialized with the same generated metadata directly to UTF-8, copied the
payload into a private frame and retained one write and flush. For 32-character
deltas the in-memory cost fell from 1,328 to 736 allocated bytes per write.
The whole Gateway showed no repeatable CPU gain. After eight warmups, each
fresh process served twelve measured streams using the `paced1000` case on
cores 8–11. Four adjacent variant/control CPU ratios were 0.8916, 1.1607,
0.7366 and 1.2341. Median throughput and completion p50 ratios were 0.9993
and 1.0001. All 160 requests passed protocol and settled exactly 0.01200000
in total. This exploratory check had no independent identical-copy controls
or ARM64 data. Retain the [writer deferral](https://github.com/nickna/Conduit/issues/1781).

## Supported lab environment and immutable images

Both reference targets are native Ubuntu 24.04 Linux with managed Resolute
API containers, SDK 11.0.100, runtime 11.0.0, EF Core 11.0.0 and Npgsql
provider and driver 11.0.0. See the [host feature requirements](../../docs/operations/dotnet11-managed-qualification.md#recommended-reference-deployment).
The tested kernels were `7.0.0-1018-aws` on x64 and `7.0.0-1020-azure` on ARM64.
Keep PostgreSQL on its exercised major during the swap. The fallback uses
the Responses-corrected [911d7b6b](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097)
APIs on SDK 10.0.404 and runtime 10.0.15. Restart the same pinned WebAdmin
on every leg. Exclude the historical control with the missing Responses charge.

All 21 [exact candidate CI jobs](https://github.com/nickna/Conduit/actions/runs/47506513656)
passed. The [receipts](dotnet11-projection-images.json) contain full SHA-256
values. The table gives registry manifest prefixes for identification only.

| Image | x64 | ARM64 |
| --- | --- | --- |
| Gateway 11 | `c11d067c1a441d1f` | `a940097346d10d33` |
| Admin 11 | `3a9a72d542add446` | `08365c665df0f7bb` |
| WebAdmin on all legs | `2056c1f205e210e9` | `667f3213bcf2da4d` |
| Gateway 10 fallback | `01feea474a37e169` | `7e9e9e92fe32bfdd` |
| Admin 10 fallback | `85e7ede9c760ff8d` | `42565247cf096515` |

Run the [archive verifier](../../scripts/ci/managed-qualification/README.md)
with run ID `47506513656`. It independently checked the six GitHub ZIPs,
Docker archives, manifests, configs, layers, scan identities, Alpine packages,
boot records and four rehearsal reports. Save the archives and metadata
before expiry begins **January 4, 2027 at 10:06 UTC**. The runner registries
were temporary. A later rebuild needs its own identities and validation.

The [review rebuild](https://github.com/nickna/Conduit/actions/runs/47514040994)
at `69019e6ba` also passed all 21 jobs and four swaps. Its image digests are
separate. The updated verifier checked eight calls with the original provider
credential and five with the rotated credential in every swap on both builds.
It reproduced the frozen candidate receipts byte for byte.

No image had HIGH or CRITICAL findings. Each API image retained 128 MEDIUM
and five LOW findings. WebAdmin had none. The [earlier report](managed-release-e430f455b.md#earlier-packaged-attempts)
covers the original seven HIGH findings, Alpine end-of-life metadata warning,
package checks and two unexplained browser failures. Rescan before promotion.

## Rollback and host evidence

Each target passed a .NET 10 → 11 → 10 rehearsal on both PostgreSQL 16.16
and 17.12. The standalone migrator preserved all 54 migrations. Each swap
kept the key ring, protected provider credentials, cache invalidation and
durable delivery working. A signed offline session exercised the packaged
verifier. Across the four rehearsals, all 36 browser navigations rendered
the key and completed both Admin reads. Chromium completed real preflights
and one-use credential replay returned 401. Test live identity-provider
login, expiry and revocation separately.

In each isolated store, twelve normal calls debited 0.00480000 USD exactly,
leaving 99.99520000. A separate cancelled stream settled its known 0.00040000
once and preserved its unresolved 0.01601 hold byte-for-byte with its owner.
Another group settled a replayed 0.00000100 once in the original billing hour.
Known pending amounts drained. Separately, in each broad matrix database the
corrected reference and candidate each recorded 3.76443750 in matching cost
and ledger debit and retained 2.2768000 in holds. **Full reconciliation remains
false** for indeterminate usage. Keep these records and earlier holds intact.
Never force a balance or hold adjustment to make reconciliation appear complete.

Both services rejected invalid environment settings and honored valid ones
over conflicting JSON and CLI values. A mounted test worker threw deliberately.
Logs showed failure and shutdown. The supervisor observed a nonzero exit,
restarted once and restored readiness. Prometheus process start time advanced.
The observed injected fault exits were 139 on x64 and 133 on ARM64. Investigate
any such production exit. Explicit SIGTERM exited zero for the APIs and 143
for WebAdmin. Every rehearsal cleaned up its fixtures.

## Before deployment

These are lab results. There are no staging or production observations, live
inventory checks, deployed digests or release tags from this qualification.
Follow the [staging checks](../../docs/operations/dotnet11-managed-qualification.md#staging-checks-for-the-managed-candidate)
and [rollback procedure](../../docs/operations/dotnet11-managed-qualification.md#managed-rollout-and-rollback-procedure).
Verify the actual protected master revision, release policy, immutable fallback,
backups, credentials, queue state and CPU features. Recheck material differences.
Stop admission on correctness failures. Stop promotion for insufficient evidence
or costs beyond approved limits. Preserve the ledger, queue and unresolved holds
through recovery. The lab decision cannot authorize a production rollout.
