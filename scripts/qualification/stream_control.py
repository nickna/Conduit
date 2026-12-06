"""Check one native streaming block. Never pool blocks or accept a release."""
import argparse
from collections import Counter
from decimal import Decimal
from pathlib import Path
from statistics import median

from qualification import integer, money, number, read, require, sha256, write
from retired_heaps import precise_delta, validate_calibration

FIXED = "911d7b6bbe54b4a6b77058b75ee2a86bc2d59097"
CPU = "serverWindowCpuMillisecondsPerValidated"
PEAK = "serverWindowSampledPeakWorkingSetBytes"
RATE = "validatedRatePerSecond"
READY = "readyMilliseconds"
LATENCY = ("p50Milliseconds", "p95Milliseconds", "p99Milliseconds")
LIMIT = Decimal("1.05")
PEAK_LIMIT = Decimal("1.10")
ORIGINAL_CASES = {
    "chat100": ("phase0", "chat-json"),
    "audio1": ("phase0", "audio-1MiB-c1"),
    "audio1c4": ("phase0", "audio-1MiB-c4"),
    "audio8": ("phase0", "audio-8MiB-c4"),
    "fast64": ("pressure64", "pressure-standard-fast"),
}


def compare(metric, values, repetitions=6):
    """Controls must agree both ways even where the service budget has absolute slack."""
    pairs = [("copy", "fixed"), ("fixed", "copy")]
    if "candidate" in values:
        pairs += [("candidate", "fixed"), ("candidate", "copy")]
    ratios, budget = {}, {}
    for after, before in pairs:
        left, right = values[before], values[after]
        require(len(left) == len(right) == repetitions and all(number(x) > 0 for x in left + right),
                "Need complete positive pairs")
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


def check_order(manifest, arms, repetitions=6, *, mixed=False):
    extended = 12 if mixed else 18
    require(repetitions in (6, extended) and len(manifest) == repetitions * len(arms), "Incomplete block")
    for first in range(0, repetitions, 6):
        cycle = manifest[first * len(arms):(first + 6) * len(arms)]
        check_cycle(cycle, arms, first)


def check_cycle(manifest, arms, first):
    for slot in range(len(arms)):
        column = manifest[slot::len(arms)]
        require([row["run"] for row in column] == list(range(first + 1, first + 7)), "Unexpected run order")
        require(Counter(row["cohort"] for row in column) == {arm: 6 // len(arms) for arm in arms},
                "Unbalanced execution slots")
    orders = Counter(tuple(row["cohort"] for row in manifest[i:i+len(arms)])
                     for i in range(0, len(manifest), len(arms)))
    require(len(orders) == (2 if len(arms) == 2 else 6) and
            all(set(order) == arms for order in orders), "Missing execution permutations")


def resource_checks(comparisons, candidate, name, repetitions=6):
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
        require(pair["pairedRuns"] == list(range(1, repetitions + 1)) and metric["pairs"] == repetitions and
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
    core = {"resp": "responses-json", "tool": "standard-tools"}
    require((selected == "rate") == (profile in core), "Use rate only for resp and tool")
    if profile in core:
        source = read(Path(__file__).with_name("phase0-catalog.json"))
        expected = [dict(case, requests=1000, warmupRequests=100) for case in source["cases"]
                    if case["id"] == core[profile]]
        require(len(expected) == 1 and catalog == dict(schemaVersion=1, profile=profile, cases=expected),
                "Changed expanded core workload")
    elif profile in ORIGINAL_CASES:
        require(selected == "cpu", "Original catalog cases require CPU as the primary metric")
        origin, name = ORIGINAL_CASES[profile]
        filename = "pressure-native-catalog.json" if origin == "pressure64" else "phase0-catalog.json"
        source = read(Path(__file__).with_name(filename))
        expected = [case for case in source["cases"] if case["id"] == name]
        require(len(expected) == 1 and catalog == dict(schemaVersion=1, profile=profile, cases=expected),
                "Changed original workload")
    elif profile in ("standard64", "enhanced64"):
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


def case_metrics(summary, arms, repetitions, requests, warmups):
    # Use the same per-process sample minima as the broad summary. Repeating
    # short windows never makes their high percentiles eligible for decisions.
    from summarize import DEFAULT_BUDGETS

    def series(rows, key):
        values = {}
        for arm in sorted(arms):
            ordered = sorted((r for r in rows if r["cohort"] == arm), key=lambda r: r["run"])
            require([r["run"] for r in ordered] == list(range(1, repetitions + 1)), "Incomplete case series")
            values[arm] = [number(r[key] if key == READY else r["metrics"][key]) for r in ordered]
        return compare(key, values, repetitions)

    runs = summary["runs"]
    require(len(runs) == repetitions * len(arms) and all(r["validated"] == requests and r["externalWarmups"] == warmups
                                                        for r in runs), "Unexpected case counts")
    eligible = [RATE, CPU, PEAK, "p50Milliseconds"]
    for tail in ("P95", "P99"):
        if requests >= DEFAULT_BUDGETS[f"minimum{tail}SamplesPerRun"]:
            eligible.append(tail.lower() + "Milliseconds")
    metrics = {key: series(runs, key) for key in eligible}
    metrics[READY] = series(summary["lifecycle"], READY)
    return metrics


def core_checks(summary, arms, repetitions=6):
    metrics = case_metrics(summary, arms, repetitions, 1000, 100)
    primary = metrics[RATE]
    return {"metric": RATE, "minimumRatio": Decimal("0.95"), "maximumControlRatio": LIMIT,
            "controlsPassed": primary["controlsPassed"], "medianPairedRatios": primary["medianPairedRatios"],
            "metrics": metrics}


def mixed_cases(catalog, manifest, arms, repetitions=6):
    """Keep the expanded traffic history and verify balanced process launch order."""
    names = ["chat-json", "standard-short", "enhanced-short", "standard-tools",
             "enhanced-tools", "responses-json", "responses-sse"]
    source = read(Path(__file__).with_name("phase0-catalog.json"))
    cases = [dict(case, requests=1000, warmupRequests=100) for case in source["cases"] if case["id"] in names]
    require([c["id"] for c in cases] == names and
            catalog == dict(schemaVersion=1, profile="mixed", cases=cases), "Changed mixed traffic")
    width = len(names)
    launches = manifest[::width]
    check_order(launches, arms, repetitions, mixed=True)
    if repetitions == 12:
        orders = [[row["cohort"] for row in launches if row["run"] == run] for run in range(1, 13)]
        require(orders[6:] == orders[:6][::-1], "Expected reversed mixed launch cycle")
    for i in range(0, len(manifest), width):
        group = manifest[i:i + width]
        offset = (group[0]["run"] - 1) % 6
        require([r["case"] for r in group] == names[offset:] + names[:offset], "Changed mixed case order")
        for key in ("run", "cohort", "gatewayProcessId", "providerInstanceId", "providerProcessId"):
            require(len({r[key] for r in group}) == 1, "Changed mixed process")
    return cases


def checked_debit(receipt, arm, repetitions, cases):
    count = repetitions * sum(case["requests"] + case["warmupRequests"] for case in cases)
    expected = repetitions * sum((case["requests"] + case["warmupRequests"]) *
                                 Decimal("0.001250" if case["endpoint"] == "audio" else "0.000075")
                                 for case in cases)
    require(receipt["cohort"] == arm and receipt["financialInvariantsPassed"] and receipt["fullyReconciled"] and
            receipt["clientsIncludingWarmups"] == count and
            money(receipt["loggedCost"]) == money(receipt["ledgerDebit"]) == expected, "Financial mismatch")
    return receipt["ledgerDebit"]


def evaluate(root, files):
    state = read(root / "qualification-state.json")
    summary = read(root / "summary.json")
    require(state["profile"] in ("stream-control", "stream-comparison"), "Unexpected profile")
    candidate = state["profile"] == "stream-comparison"
    arms = {"fixed", "copy", "candidate"} if candidate else {"fixed", "copy"}
    require(state["primaryCollectionValidated"] and summary["allWorkloadsPassed"] and
            summary["knownPersistedSpendDrain"]["qualified"] and read(root / "published-input-integrity.json")["passed"],
            "Protocol, drain or published input validation failed")
    config = read(root / "configuration.json")
    selected = config.get("metric", "cpu")
    repetitions = integer(config["runs"])
    mixed = summary["profile"] == "mixed"
    extended = 12 if mixed else 18
    require(repetitions == 6 or (repetitions == extended and selected in ("cpu", "peak", "rate")),
            "Unexpected repetition count for metric")
    catalog = root / "measure/catalog.source.json"
    require(summary["catalogSha256"] == sha256(catalog), "Unexpected workload catalog")
    manifest = read(root / "measure/manifest.json")
    if mixed:
        require(selected == "rate", "Expected mixed rate comparison")
        cases = mixed_cases(read(catalog), manifest, arms, repetitions)
    else:
        cases = [checked_case(read(catalog), summary["catalogSha256"], summary["profile"], selected)]
        check_order(manifest, arms, repetitions)
    totals = {}
    for arm in sorted(arms):
        revision = state["candidateRevision"] if arm == "candidate" else FIXED
        require(all(row["sourceSha"] == revision for row in manifest if row["cohort"] == arm), "Source mismatch")
        receipt = read(root / (arm + "-financial.json"))
        totals[arm] = checked_debit(receipt, arm, repetitions, cases)
    result = {"architecture": state["architecture"], "profile": state["profile"], "case": cases[0],
              "candidateRevision": state["candidateRevision"] if candidate else None,
              "controlRevision": FIXED, "identicalPublishedFiles": files, "ledgerDebitIncludingWarmups": totals,
              "summarySha256": sha256(root / "summary.json"), "allocationGateSatisfied": False,
              "performanceAcceptanceGranted": False}
    if mixed:
        by_case = {}
        for case in cases:
            name = case["id"]
            runs = [r for r in summary["runs"] if r["case"] == name]
            by_case[name] = core_checks(dict(runs=runs, lifecycle=summary["lifecycle"]), arms, repetitions)
        primary = by_case["chat-json"]
        return {**result, "metric": RATE, "controlsPassed": primary["controlsPassed"],
                "medianPairedRatios": primary["medianPairedRatios"], "byCase": by_case}
    if selected == "rate":
        return {**result, **core_checks(summary, arms, repetitions)}
    require(selected in ("cpu", "peak", "threads", "allocation", "precise"), "Unknown focused metric")
    metric, allocations = PEAK if selected == "peak" else CPU, None
    limit = PEAK_LIMIT if metric == PEAK else LIMIT
    ratios = resource_checks(summary["comparisons"], candidate, metric, repetitions)
    diagnostics = {}
    if summary["profile"] in ORIGINAL_CASES:
        origin, name = ORIGINAL_CASES[summary["profile"]]
        require(all(row["logicalCaseId"] == f"{origin}-r{row['run']}-{name}" for row in manifest),
                "Changed original request markers")
        diagnostics["metrics"] = case_metrics(summary, arms, repetitions, cases[0]["requests"], cases[0]["warmupRequests"])
    if selected == "peak":
        diagnostics["maximumControlRatio"] = LIMIT
    if selected == "threads":
        # The standalone Admin replay bundle shares these controls without the Linux sampler.
        from thread_cpu import analyze as thread_diagnostics

        diagnostics["outerCpuDiagnostics"] = thread_diagnostics(root / "measure", manifest)
    if selected in ("allocation", "precise"):
        metric = "preciseManagedBytesPerValidated" if selected == "precise" else "profiledManagedBytesPerValidated"
        ratios, allocations = allocation_checks(root, manifest, ratios)
    return {**result, "metric": metric, **decision(ratios, candidate, limit),
            "profiledManagedBytesPerValidated": allocations if selected == "allocation" else None,
            "preciseManagedBytesPerValidated": allocations if selected == "precise" else None,
            **diagnostics}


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
