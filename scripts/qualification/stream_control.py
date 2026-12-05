"""Check one native standard-stream block. Never pool blocks or accept a release."""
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
LIMIT = Decimal("1.05")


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


def cpu_checks(comparisons, candidate):
    expected = {("fixed", "copy"), ("copy", "fixed")}
    if candidate:
        expected.update({("fixed", "candidate"), ("copy", "candidate")})
    results = {}
    for pair in comparisons:
        key = pair["baseline"], pair["candidate"]
        require(key in expected, "Unexpected or duplicated comparison")
        expected.remove(key)
        metric = pair["metrics"][CPU]
        require(pair["pairedRuns"] == list(range(1, 7)) and metric["pairs"] == 6 and
                metric["workingThreshold"] == LIMIT and metric["thresholdDirection"] == "maximum",
                "Incomplete pairs or changed CPU budget")
        ratio = metric["medianPairedRatio"]
        require(ratio > 0 and metric["status"] == ("within-working-threshold" if ratio <= LIMIT else "outside-working-threshold"),
                "Invalid CPU result")
        results["/".join(reversed(key))] = ratio
    require(not expected, "Missing comparison")
    return results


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


def evaluate(root, files):
    state = read(root / "qualification-state.json")
    summary = read(root / "summary.json")
    require(state["profile"] in ("stream-control", "stream-comparison"), "Unexpected profile")
    candidate = state["profile"] == "stream-comparison"
    arms = {"fixed", "copy", "candidate"} if candidate else {"fixed", "copy"}
    require(state["primaryCollectionValidated"] and summary["allWorkloadsPassed"] and
            summary["knownPersistedSpendDrain"]["qualified"] and read(root / "published-input-integrity.json")["passed"],
            "Protocol, drain or published input validation failed")
    case = read(root / "measure/catalog.source.json")["cases"][0]
    require(summary["catalogSha256"] == sha256(Path(__file__).with_name(summary["profile"] + ".json")),
            "Unexpected workload catalog")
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
    ratios = cpu_checks(summary["comparisons"], candidate)
    metric, allocations = CPU, None
    selected = read(root / "configuration.json").get("metric", "cpu")
    require(selected in ("cpu", "threads", "allocation", "precise"), "Unknown focused metric")
    diagnostics = {}
    if selected == "threads":
        diagnostics["outerCpuDiagnostics"] = thread_diagnostics(root / "measure", manifest)
    if selected in ("allocation", "precise"):
        metric = "preciseManagedBytesPerValidated" if selected == "precise" else "profiledManagedBytesPerValidated"
        ratios, allocations = allocation_checks(root, manifest, ratios)
    controls = max(ratios["copy/fixed"], ratios["fixed/copy"]) <= LIMIT
    return {"architecture": state["architecture"], "profile": state["profile"], "case": case,
            "candidateRevision": state["candidateRevision"] if candidate else None,
            "controlRevision": FIXED, "identicalPublishedFiles": files, "ledgerDebitIncludingWarmups": totals,
            "metric": metric, "maximumRatio": LIMIT, "medianPairedRatios": ratios, "controlsPassed": controls,
            "profiledManagedBytesPerValidated": allocations if selected == "allocation" else None,
            "preciseManagedBytesPerValidated": allocations if selected == "precise" else None,
            "candidateExceededBothInThisBlock": (min(ratios["candidate/fixed"], ratios["candidate/copy"]) > LIMIT
                                                if candidate and controls else None),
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
