from collections import Counter, defaultdict
from itertools import permutations
import json
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "qualification"))
from summarize import compare_runs

root = Path(sys.argv[1])
read = lambda name: json.loads((root / name).read_bytes())
config = read("configuration.json")
summary = read("summary.json")
state = read("qualification-state.json")
manifest = read("measure/manifest.json")
runs = config["runs"]
assert runs in (24, 48) and config["crossPressureArmOrders"]
assert summary["allWorkloadsPassed"] and summary["collectionValidated"]
assert len(state["financial"]) == 3
assert all(row["financialInvariantsPassed"] and row["fullyReconciled"] for row in state["financial"])
assert len(manifest) == len(summary["runs"]) == 12 * runs
arms = ("fixed", "legacy", "candidate")
coverage = defaultdict(Counter)
orders = {}
for run in range(1, runs + 1):
    visits = [row for row in manifest if row["run"] == run]
    order = tuple(dict.fromkeys(row["cohort"] for row in visits))
    assert set(order) == set(arms) and len(visits) == 12
    histories = []
    logical = []
    for arm in order:
        rows = [row for row in visits if row["cohort"] == arm]
        assert len(rows) == 4 and all(row["requests"] == 1 and row["warmups"] == 0 for row in rows)
        assert len({row["gatewayProcessId"] for row in rows}) == 1
        histories.append(tuple(row["case"] for row in rows))
        logical.append(tuple(row["logicalCaseId"] for row in rows))
    assert len(set(histories)) == len(set(logical)) == 1 and set(histories[0]) == {
        "pressure-standard-fast", "pressure-enhanced-fast", "pressure-standard-paced", "pressure-enhanced-paced"
    }
    coverage[histories[0]][order] += 1
    orders[run] = (order, histories[0], logical[0])
    if run % 2 == 0:
        assert orders[run - 1] == (tuple(reversed(order)), histories[0], logical[0])
assert len(coverage) == 4
for counts in coverage.values():
    assert counts == Counter({order: runs // 24 for order in permutations(arms)})
if runs == 48:
    for run in range(1, 25):
        assert orders[run] == orders[49 - run]
    for parity in (0, 1):
        by_history = defaultdict(Counter)
        for run, (order, history, logical) in orders.items():
            if run % 2 == parity:
                by_history[history][order] += 1
        assert len(by_history) == 4 and all(counts == Counter(permutations(arms)) for counts in by_history.values())
assert all(row["validated"] == 1 and row["failures"] == 0 for row in summary["runs"])

comparisons = []
for entry in summary["comparisons"]:
    case, left, right = entry["case"], entry["baseline"], entry["candidate"]
    for label, parity in (("combined", None), ("original", 1), ("reversed", 0)):
        inputs = [[row for row in summary["runs"] if row["case"] == case and row["cohort"] == arm
                   and (parity is None or row["run"] % 2 == parity)] for arm in (left, right)]
        n = runs if parity is None else runs // 2
        assert all(len(rows) == n for rows in inputs)
        metrics = compare_runs(*inputs)["metrics"]
        assert metrics["serverWindowCpuMillisecondsPerValidated"]["pairs"] == n
        if parity is None:
            assert metrics == entry["metrics"]
        breaches = {k: v["medianPairedRatio"] for k, v in metrics.items() if v["status"] == "outside-working-threshold"}
        comparisons.append(dict(group=label, case=case, baseline=left, candidate=right, pairs=n, breaches=breaches, metrics=metrics))
assert len(comparisons) == (72 if state.get("sameRevisionControl") else 48)
if state.get("sameRevisionControl"):
    assert state["baselineRevision"] == state["candidateRevision"]
    publications = {a["id"]:{f["path"][len(a["id"]):]:(f["bytes"],f["sha256"]) for f in a["files"]} for a in read("source-bindings.json")}
    assert len(publications["fixed"]) == 179 and publications["fixed"] == publications["legacy"] == publications["candidate"]
    expected = set(permutations(arms,2))
    for case in {r["case"] for r in comparisons}:
        for group in ("combined","original","reversed"):
            assert {(r["baseline"],r["candidate"]) for r in comparisons if r["case"]==case and r["group"]==group} == expected
report = {
    "scope": f"All {runs} matched repetitions and each prespecified {runs // 2}-repetition order group use the original budgets.",
    "ordersByHistory": [{"workloadHistory": history, "armOrders": list(counts)} for history, counts in coverage.items()],
    "validatedStreams": len(manifest),
    "comparisons": comparisons
}
(root / "pressure-arm-order-results.json").write_text(json.dumps(report, indent=2) + "\n")
for item in comparisons:
    if item["breaches"]:
        print(item["group"], item["case"], item["baseline"] + "->" + item["candidate"], item["breaches"])
if any(item["breaches"] for item in comparisons):
    raise SystemExit("A combined or prespecified direction check exceeded an existing budget")
