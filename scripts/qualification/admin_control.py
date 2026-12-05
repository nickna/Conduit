"""Evaluate one independent, balanced block of authenticated Admin reads."""
import argparse
from pathlib import Path
from statistics import median

from AdminCache.summarize import admin_run, number, read
from qualification import require, sha256, write
from retired_heaps import precise_delta, validate_calibration
from stream_control import FIXED, allocation_delta, check_order, verify_copies

RATE = "validatedRatePerSecond"
BYTES = "profiledManagedBytesPerValidated"
PRECISE = "correctedManagedBytesPerValidated"
CPU = "serverWindowCpuMillisecondsPerValidated"
PEAK = "serverWindowSampledPeakWorkingSetBytes"
READY = "readyMilliseconds"
LATENCY = ("p50Milliseconds", "p95Milliseconds", "p99Milliseconds")


def compare(metric, values):
    """Controls must agree both ways even where the service budget has absolute slack."""
    pairs = [("copy", "fixed"), ("fixed", "copy")]
    if "candidate" in values:
        pairs += [("candidate", "fixed"), ("candidate", "copy")]
    ratios, budget = {}, {}
    for after, before in pairs:
        left, right = values[before], values[after]
        require(len(left) == len(right) == 6 and all(number(x) > 0 for x in left + right),
                "Need six complete positive pairs")
        key = after + "/" + before
        ratios[key] = median(y / x for x, y in zip(left, right))
        if after == "candidate":
            if metric == RATE:
                budget[key] = ratios[key] >= .95
            else:
                limit = 1.10 if metric in (READY, PEAK) else 1.05
                slack = 50 if metric == READY else 2 if metric in LATENCY else 0
                budget[key] = median(y / max(x * limit, x + slack) for x, y in zip(left, right)) <= 1
    controls = max(ratios["copy/fixed"], ratios["fixed/copy"]) <= 1.05
    return {"valuesInRunOrder": values, "medianPairedRatios": ratios, "controlsPassed": controls,
            "candidateWithinBudgetInThisBlock": budget if controls and budget else None}


def evaluate(root, bindings):
    directory = root / "measure"
    config = read(root / "configuration.json")
    require(config == read(directory / "configuration.source.json"), "Execution configuration changed")
    require(config["profile"] == "admin-control" and config["block"] in ("control", "comparison") and
            config["metric"] in ("throughput", "allocation", "precise") and config["runs"] == 6 and
            config["adminRequests"] == 20000 and config["adminWarmups"] == 5000 and
            config["infrastructurePrepared"] and not config["functionalSmoke"], "Unexpected Admin workload")
    require(read(root / "published-input-integrity.json")["passed"] and
            read(directory / "process-cleanup.json")["allJoined"] and read(directory / "result.json")["passed"],
            "Input integrity or cleanup failed")
    primary = {"throughput": RATE, "allocation": BYTES, "precise": PRECISE}[config["metric"]]
    if primary == BYTES:
        require(sha256(root / "allocation/counter.so") == config["allocationProfilerSha256"], "Profiler changed")
    elif primary == PRECISE:
        require("allocationProfiler" not in config, "Keep precise and profiler runs separate")
        validate_calibration(root / "calibration.json", config["architecture"])
    arms = {"fixed", "copy"}
    if config["block"] == "comparison":
        arms.add("candidate")
    cohorts = {c["id"]: c for c in config["cohorts"]}
    require(set(cohorts) == arms == {b["id"] for b in bindings}, "Unexpected cohorts")
    files = {f["path"]: f["sha256"] for b in bindings for f in b["files"]}
    fixed = {f["path"]: f["sha256"] for f in read(root / "fixed-harness-bindings.json")["files"]}
    manifest = read(directory / "manifest.json")
    check_order(manifest, arms)
    fingerprints, processes = set(), set()
    keys = [RATE, CPU, PEAK, READY, *LATENCY] if primary == RATE else [primary]
    values = {k: {arm: [] for arm in sorted(arms)} for k in keys}
    for entry in manifest:
        arm = entry["cohort"]
        cohort = cohorts[arm]
        source = config["candidateRevision"] if arm == "candidate" else FIXED
        binding = next(b for b in bindings if b["id"] == arm)
        require(entry["kind"] == "admin" and entry["sourceSha"] == cohort["sourceSha"] == binding["sourceSha"] == source
                and cohort["expectedRuntime"] == ("11.0.0" if arm == "candidate" else "10.0.15"), "Wrong source or runtime")
        metadata = read(directory / entry["runtimeMetadata"])
        require(metadata["serverGC"] and metadata["processId"] not in processes and
                metadata["harnessAssemblySha256"] == files[arm + "-admin/ConduitLLM.Admin.dll"],
                "Expected fresh Admin process with bound assembly and Server GC")
        processes.add(metadata["processId"])
        row = admin_run(directory, config, entry, cohort, fixed, fingerprints, {})
        window = read(directory / entry["steadyWindow"])["window"]
        if primary == BYTES:
            row["metrics"][BYTES] = allocation_delta(window, arm == "candidate") / row["normalizer"]
        elif primary == PRECISE:
            row["metrics"][PRECISE] = precise_delta(window, config["architecture"], arm == "candidate") / row["normalizer"]
        else:
            require(not window["start"].get("profiledAllocation"), "Instrumented throughput window")
            row["metrics"][READY] = row["readyMilliseconds"]
        for k in keys:
            values[k][arm].append(row["metrics"][k])
    require(len(fingerprints) == 1, "Authenticated read inputs differ")
    metrics = {k: compare(k, v) for k, v in values.items()}
    return {"architecture": config["architecture"], "block": config["block"], "primaryMetric": primary,
            "calibrationSha256": sha256(root / "calibration.json") if primary == PRECISE else None,
            "controlsPassed": metrics[primary]["controlsPassed"], "metrics": metrics, "controlRevision": FIXED,
            "candidateRevision": config["candidateRevision"] if "candidate" in arms else None,
            "qualificationCheckout": config["qualificationCheckout"], "manifestSha256": sha256(directory / "manifest.json"),
            "scope": "Separate native block. Server windows include 5000 warmups and 20000 reads. "
                     "Review controls independently for every metric in both control and both comparison blocks.",
            "allocationGateSatisfied": False, "performanceAcceptanceGranted": False}


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--verify-copies", action="store_true")
    parser.add_argument("directory", type=Path)
    args = parser.parse_args()
    sources = read(args.directory / "source-bindings.json")
    count = verify_copies(sources, "Admin")
    if not args.verify_copies:
        result = evaluate(args.directory, sources)
        result["identicalPublishedFiles"] = count
        write(args.directory / "admin-control.json", result)
        require(result["controlsPassed"], "Identical copies exceeded the primary control bound")
