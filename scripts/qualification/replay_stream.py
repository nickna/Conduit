"""Replay a recorded focused streaming ZIP offline. Reproducing a failure is still a failure."""
import argparse
import hashlib
import json
from decimal import Decimal
from pathlib import Path
from statistics import median
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from qualification import EvidenceError, load_clients, loads, read, require, sha256
from reconcile import reconcile
from stream_control import CPU, LIMIT, PEAK, PEAK_LIMIT, RATE, READY, evaluate, verify_copies
from summarize import summarize

INDEX = Path(__file__).resolve().parents[2] / "evidence/dotnet11-qualification/dotnet11-streaming-results.json"


def compare(actual, recorded, label):
    # The fixture writes Decimal as exact strings.
    for key, value in loads(json.dumps(actual, default=str)).items():
        require(key in recorded and recorded[key] == value, f"{label} differs at {key}")


def stream_review(summary, block):
    """Rebuild the per-metric decisions in the focused stream evidence index.

    A candidate flag tests only the numerical budget. Acceptance also needs
    valid controls across independent blocks. Round only the displayed ratios.
    """
    def record(ratios, passed):
        return dict(controlsPassed=passed["fixed/copy"] and passed["copy/fixed"],
                    ratios={k: round(float(v), 8) for k, v in ratios.items()}, passed=passed)

    if block["metric"] == "preciseManagedBytesPerValidated":
        ratios = block["medianPairedRatios"]
        return {"allocation": record(ratios, {k: Decimal(v) <= LIMIT for k, v in ratios.items()})}

    review = {}
    for label, metric in (("cpu", CPU), ("rate", RATE), ("peak", PEAK),
                          ("p50", "p50Milliseconds"), ("ready", READY)):
        rows = summary["lifecycle" if metric == READY else "runs"]
        values = {}
        for row in rows:
            series = values.setdefault(row["cohort"], {})
            value = Decimal(str(row[metric] if metric == READY else row["metrics"][metric]))
            require(value > 0 and row["run"] not in series, "Invalid stream observation")
            series[row["run"]] = value
        ratios, passed, budgets = {}, {}, {}
        for pair in block["medianPairedRatios"]:
            after, before = (values[arm] for arm in pair.split("/"))
            require(after.keys() == before.keys(), "Unpaired stream observations")
            ratios[pair] = median(after[i] / before[i] for i in before)
            if not pair.startswith("candidate/"):
                passed[pair] = ratios[pair] <= LIMIT
            elif label in ("p50", "ready"):
                factor, slack = (PEAK_LIMIT, 50) if metric == READY else (LIMIT, 2)
                budget = median(after[i] / max(before[i] * factor, before[i] + slack) for i in before)
                passed[pair] = budget <= 1
                budgets[pair] = round(float(budget), 8)
            elif metric == RATE:
                passed[pair] = ratios[pair] >= Decimal("0.95")
            else:
                passed[pair] = ratios[pair] <= (PEAK_LIMIT if metric == PEAK else LIMIT)
        review[label] = record(ratios, passed)
        if label in ("p50", "ready"):
            review[label]["medianPairedBudgetRatio"] = budgets
    return review


def replay(root, expected):
    measure = root / "measure"
    for name, key in (("summary", "summarySha256"), ("source-bindings", "sourceBindingsSha256"),
                      ("harness-source-bindings", "harnessBindingsSha256")):
        require(sha256(root / f"{name}.json") == expected[key], f"Changed {name}")
    bindings = read(root / "source-bindings.json")
    copies = verify_copies(bindings)
    for item in bindings:
        if "archiveSha256" in item:
            require(sha256(root / "work" / (item["id"] + ".tar")) == item["archiveSha256"], "Source mismatch")
        for entry in item["files"]:
            path = root / "work" / entry["path"]
            require(path.stat().st_size == entry["bytes"] and sha256(path) == entry["sha256"], f"Changed {path}")

    summary = read(root / "summary.json")
    original = summary["profileDirectoryScope"]
    config = root / "configuration.json"
    require(sha256(config) == summary["bindings"]["configurationSha256"], "Changed configuration")
    result = summarize(measure, read(config), measure / "catalog.source.json")
    # Local replay moves exactly one measured profile. Preserve its archived request namespace.
    result["profileDirectoryScope"] = original
    compare(result, summary, "Measurement")
    for arm in {row["cohort"] for row in result["runs"]}:
        receipt = read(root / f"{arm}-financial.json")
        snapshot = root / "accounting" / arm / "snapshot.json"
        expectation = root / f"{arm}-financial-expectation.json"
        require(receipt["inputEvidence"] == {"snapshotSha256": sha256(snapshot),
                                             "expectationSha256": sha256(expectation)}, "Changed accounting inputs")
        clients, _ = load_clients(measure, arm)
        outcome = reconcile(read(snapshot), clients, read(expectation))
        for row in outcome["clientStates"]:
            row["profileDirectoryScope"] = original
        compare(outcome, receipt, arm)
        require(outcome["fullyReconciled"] and receipt["ledgerDebit"] == expected["ledgerDebitIncludingWarmups"][arm],
                "Unexpected financial outcome")

    if expected["metric"] == "invalid-profiler-cross-check":
        try:
            evaluate(root, copies)
        except EvidenceError as error:
            require("Profiler disagrees" in str(error), f"Unexpected failure {error}")
            return "reproduced invalid callback comparison"
        raise EvidenceError("Expected a failed callback cross-check")

    block = evaluate(root, copies)
    if "review" in expected:
        compare({"review": stream_review(summary, block)}, expected, "Stream limits")
    if "outerCpuDiagnostics" in block:
        from thread_cpu import analyze

        compare({"outerCpuComponentsMilliseconds": analyze(measure, read(measure / "manifest.json"), components=True)},
                expected, "User/system CPU breakdown")
    for recorded in (read(root / "stream-control.json"), expected):
        # Earlier schemas predate one or both optional allocation series.
        for key in ("profiledManagedBytesPerValidated", "preciseManagedBytesPerValidated"):
            recorded.setdefault(key, None)
        compare(block, recorded, "Block")
    return f"reproduced {block['metric']}, controlsPassed={block['controlsPassed']}"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path, nargs="+")
    parser.add_argument("--index", type=Path, default=INDEX, help="Evidence JSON containing nativeBlocks")
    args = parser.parse_args()
    blocks = read(args.index)["nativeBlocks"]
    for archive in args.archive:
        with archive.open("rb") as source:
            digest = "sha256:" + hashlib.file_digest(source, "sha256").hexdigest()
        matches = [row for row in blocks if row["digest"] == digest]
        require(len(matches) == 1, "ZIP digest absent or ambiguous in the reviewed evidence")
        with TemporaryDirectory() as directory, ZipFile(archive) as bundle:
            bundle.extractall(directory)
            print(archive, replay(Path(directory), matches[0]))


if __name__ == "__main__":
    main()
