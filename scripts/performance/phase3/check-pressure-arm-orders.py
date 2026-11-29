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
assert runs in (24,72) and config["crossPressureArmOrders"]
assert summary["allWorkloadsPassed"] and summary["collectionValidated"]
assert len(state["financial"]) == 3
assert all(row["financialInvariantsPassed"] and row["fullyReconciled"] for row in state["financial"])
assert len(manifest) == len(summary["runs"]) == runs*12
arms = ("fixed", "legacy", "candidate")
coverage = defaultdict(Counter)
orders = {}
for run in range(1, runs+1):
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
    assert counts == Counter({order:runs//24 for order in permutations(arms)})
if runs == 72:
    for parity in (None, 0, 1):
        exact = defaultdict(list)
        for run,(order,history,logical) in orders.items():
            if parity is None or run%2 == parity:
                exact[logical].append(order)
        assert len(exact)==12
        for visits in exact.values():
            if parity is None:
                assert Counter(visits)==Counter(permutations(arms))
            else:
                assert len(visits)==3
                assert all(Counter(order[slot] for order in visits)==Counter(arms) for slot in range(3))
assert all(row["validated"] == 1 and row["failures"] == 0 for row in summary["runs"])

comparisons = []
for entry in summary["comparisons"]:
    case, left, right = entry["case"], entry["baseline"], entry["candidate"]
    for label, parity in (("combined", None), ("original", 1), ("reversed", 0)):
        inputs = [[row for row in summary["runs"] if row["case"] == case and row["cohort"] == arm
                   and (parity is None or row["run"] % 2 == parity)] for arm in (left, right)]
        n = runs if parity is None else runs//2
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
    "scope": "All matched repetitions and both prespecified directions are independently scored against the original budgets.",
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
