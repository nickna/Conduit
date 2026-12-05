"""Check one native streaming block. Never pool blocks or accept a release."""
import argparse
from collections import Counter
from decimal import Decimal
from pathlib import Path
from statistics import median

from qualification import integer, money, read, require, sha256, write
from retired_heaps import precise_delta, validate_calibration
from thread_cpu import analyze as thread_diagnostics

FIXED = "911d7b6bbe54b4a6b77058b75ee2a86bc2d59097"
CPU = "serverWindowCpuMillisecondsPerValidated"
PEAK = "serverWindowSampledPeakWorkingSetBytes"
LIMIT = Decimal("1.05")
PEAK_LIMIT = Decimal("1.10")


def verify_copies(bindings, service="Gateway"):
    def inventory(name):
        matches = [item for item in bindings if item["id"] == name]
        require(len(matches) == 1, "Expected one published control")
        item = matches[0]
        require(item["sourceSha"] == FIXED and item["sourceSdk"] == "10.0.404", "Wrong control revision or SDK")
        files = {}
        for row in item["files"]:
            prefix, sep, path = row["path"].partition("-")
            require(prefix == name and sep and path not in files, "Invalid or duplicate control file")
            files[path] = (row["sha256"], row["bytes"])
        require(f"{service.lower()}/ConduitLLM.{service}.dll" in files and any(p.startswith("migrator/") for p in files),
                f"Missing {service} or migrator files")
        return item["archiveSha256"], files

    original = inventory("fixed")
    require(original == inventory("copy"), "Control archive or published file hashes differ")
    return len(original[1])


def check_order(manifest, arms):
    require(len(manifest) == 6 * len(arms), "Incomplete block")
    for slot in range(len(arms)):
        column = manifest[slot::len(arms)]
        require([row["run"] for row in column] == list(range(1, 7)), "Unexpected run order")
        require(Counter(row["cohort"] for row in column) == {arm: 6 // len(arms) for arm in arms},
                "Unbalanced execution slots")
    orders = Counter(tuple(row["cohort"] for row in manifest[i:i+len(arms)])
                     for i in range(0, len(manifest), len(arms)))
    require(len(orders) == (2 if len(arms) == 2 else 6) and
            all(set(order) == arms for order in orders), "Missing execution permutations")


def resource_checks(comparisons, candidate, name):
    limit = PEAK_LIMIT if name == PEAK else LIMIT
    expected = {("fixed", "copy"), ("copy", "fixed")}
    if candidate:
        expected.update({("fixed", "candidate"), ("copy", "candidate")})
    results = {}
    for pair in comparisons:
        key = pair["baseline"], pair["candidate"]
        require(key in expected, "Unexpected or duplicated comparison")
        expected.remove(key)
        metric = pair["metrics"][name]
        require(pair["pairedRuns"] == list(range(1, 7)) and metric["pairs"] == 6 and
                metric["workingThreshold"] == limit and metric["thresholdDirection"] == "maximum",
                "Incomplete pairs or changed resource budget")
        ratio = metric["medianPairedRatio"]
        require(ratio > 0 and metric["status"] == ("within-working-threshold" if ratio <= limit else "outside-working-threshold"),
                "Invalid resource result")
        results["/".join(reversed(key))] = ratio
    require(not expected, "Missing comparison")
    return results


def cpu_checks(comparisons, candidate):
    return resource_checks(comparisons, candidate, CPU)


def allocation_delta(window, check_total):
    start, end = window["start"], window["end"]
    for snapshot in (start, end):
        probe = snapshot["profiledAllocation"]
        require(snapshot["isServerGc"] is True and integer(probe["calibrationBytes"]) ==
                integer(probe["calibrationThreadBytes"]) > 0, "Missing Server GC or failed thread calibration")
    count = integer(end["profiledAllocation"]["bytes"]) - integer(start["profiledAllocation"]["bytes"])
    require(count > 0, "Nonpositive profiler allocation delta")
    if check_total:
        # The two reads are adjacent but asynchronous application threads can
        # allocate between them. Reject a materially inconsistent window.
        reliable = integer(end["totalAllocatedBytes"]) - integer(start["totalAllocatedBytes"])
        require(reliable > 0 and abs(count - reliable) * 100 <= reliable,
                "Profiler disagrees with the .NET 11 precise process delta by more than 1%")
    return count


def allocation_checks(root, manifest, pairs):
    config = read(root / "configuration.json")
    precise = config["metric"] == "precise"
    if precise:
        validate_calibration(root / "calibration.json", config["architecture"])
    else:
        require(sha256(root / "allocation/counter.so") == config["allocationProfilerSha256"],
                "Profiler binary differs from launch binding")
    values = {}
    for row in manifest:
        arm = row["cohort"]
        window = read(root / "measure" / (row["caseId"] + "-server-end.json"))["window"]
        count = (precise_delta(window, config["architecture"], arm == "candidate")
                 if precise else allocation_delta(window, arm == "candidate"))
        values.setdefault(arm, {})[row["run"]] = Decimal(count) / row["requests"]
    ratios = {}
    for pair in pairs:
        after, before = pair.split("/")
        ratios[pair] = median(values[after][i] / values[before][i] for i in range(1, 7))
    return ratios, values


def checked_case(catalog, digest, profile, selected):
    require((selected == "peak") == (profile == "enhanced64"), "Use peak only for enhanced64")
    if profile in ("standard64", "enhanced64"):
        require(selected == ("peak" if profile == "enhanced64" else "cpu"), "Unexpected pressure metric")
        source = read(Path(__file__).with_name("pressure-native-catalog.json"))
        name = "pressure-" + profile.removesuffix("64") + "-paced"
        expected = [case for case in source["cases"] if case["id"] == name]
        require(len(expected) == 1 and catalog == dict(schemaVersion=1, profile=profile, cases=expected),
                "Changed focused pressure workload")
    else:
        require(digest == sha256(Path(__file__).with_name(profile + ".json")), "Unexpected workload catalog")
    return catalog["cases"][0]


def decision(ratios, candidate, limit):
    controls = max(ratios["copy/fixed"], ratios["fixed/copy"]) <= LIMIT
    exceeded = (min(ratios["candidate/fixed"], ratios["candidate/copy"]) > limit
                if candidate and controls else None)
    return {"maximumRatio": limit, "medianPairedRatios": ratios, "controlsPassed": controls,
            "candidateExceededBothInThisBlock": exceeded}


def evaluate(root, files):
    state = read(root / "qualification-state.json")
    summary = read(root / "summary.json")
    require(state["profile"] in ("stream-control", "stream-comparison"), "Unexpected profile")
    candidate = state["profile"] == "stream-comparison"
    arms = {"fixed", "copy", "candidate"} if candidate else {"fixed", "copy"}
    require(state["primaryCollectionValidated"] and summary["allWorkloadsPassed"] and
            summary["knownPersistedSpendDrain"]["qualified"] and read(root / "published-input-integrity.json")["passed"],
            "Protocol, drain or published input validation failed")
    selected = read(root / "configuration.json").get("metric", "cpu")
    catalog = root / "measure/catalog.source.json"
    require(summary["catalogSha256"] == sha256(catalog), "Unexpected workload catalog")
    case = checked_case(read(catalog), summary["catalogSha256"], summary["profile"], selected)
    manifest = read(root / "measure/manifest.json")
    check_order(manifest, arms)
    totals = {}
    for arm in sorted(arms):
        revision = state["candidateRevision"] if arm == "candidate" else FIXED
        require(all(row["sourceSha"] == revision for row in manifest if row["cohort"] == arm), "Source mismatch")
        receipt = read(root / (arm + "-financial.json"))
        count = 6 * (case["requests"] + case["warmupRequests"])
        require(receipt["cohort"] == arm and receipt["financialInvariantsPassed"] and receipt["fullyReconciled"] and
                receipt["clientsIncludingWarmups"] == count and
                money(receipt["loggedCost"]) == money(receipt["ledgerDebit"]) == count * Decimal("0.000075"),
                "Financial mismatch")
        totals[arm] = receipt["ledgerDebit"]
    require(selected in ("cpu", "peak", "threads", "allocation", "precise"), "Unknown focused metric")
    metric, allocations = PEAK if selected == "peak" else CPU, None
    limit = PEAK_LIMIT if metric == PEAK else LIMIT
    ratios = resource_checks(summary["comparisons"], candidate, metric)
    diagnostics = {}
    if selected == "peak":
        diagnostics["maximumControlRatio"] = LIMIT
    if selected == "threads":
        diagnostics["outerCpuDiagnostics"] = thread_diagnostics(root / "measure", manifest)
    if selected in ("allocation", "precise"):
        metric = "preciseManagedBytesPerValidated" if selected == "precise" else "profiledManagedBytesPerValidated"
        ratios, allocations = allocation_checks(root, manifest, ratios)
    return {"architecture": state["architecture"], "profile": state["profile"], "case": case,
            "candidateRevision": state["candidateRevision"] if candidate else None,
            "controlRevision": FIXED, "identicalPublishedFiles": files, "ledgerDebitIncludingWarmups": totals,
            "metric": metric, **decision(ratios, candidate, limit),
            "profiledManagedBytesPerValidated": allocations if selected == "allocation" else None,
            "preciseManagedBytesPerValidated": allocations if selected == "precise" else None,
            **diagnostics, "summarySha256": sha256(root / "summary.json"), "allocationGateSatisfied": False,
            "performanceAcceptanceGranted": False}


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--verify-copies", action="store_true")
    parser.add_argument("directory", type=Path)
    args = parser.parse_args()
    files = verify_copies(read(args.directory / "source-bindings.json"))
    if not args.verify_copies:
        result = evaluate(args.directory, files)
        write(args.directory / "stream-control.json", result)
        require(result["controlsPassed"], "Identical copies exceeded the selected limit. Investigate measurement first.")
