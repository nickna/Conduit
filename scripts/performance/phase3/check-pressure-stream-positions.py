import json
import statistics
import sys
from pathlib import Path

root = Path(sys.argv[1])
read = lambda file: json.loads(file.read_bytes())
summary = read(root / "summary.json")
state = read(root / "qualification-state.json")
assert summary["collectionValidated"] and summary["allWorkloadsPassed"]
assert all(row["financialInvariantsPassed"] and row["fullyReconciled"] for row in state["financial"])
assert len(summary["runs"]) == 144
observations = {}
for run in summary["runs"]:
    doc = read(root / "measure" / (run["caseId"] + ".stdout.log"))
    rows = sorted(doc["measured"]["requests"], key=lambda row: row["requestStartTicks"])
    assert doc["configuration"]["concurrency"] == 1 and run["externalWarmups"] == 0
    assert len(rows) == 2 and rows[0]["validatedEndTicks"] <= rows[1]["requestStartTicks"]
    assert all(row["validated"] and row["contentChunks"] == row["provider"]["contentChunksFlushed"] == 10000 for row in rows)
    observations[run["case"], run["run"], run["cohort"]] = [row["fullyValidatedMilliseconds"] for row in rows]
results = []
for pair in summary["comparisons"]:
    case, before, after = pair["case"], pair["baseline"], pair["candidate"]
    registration = pair["metrics"]["p50Milliseconds"]
    assert registration["pairs"] == 12
    for index in range(2):
        samples = [(observations[case, rep, before][index], observations[case, rep, after][index]) for rep in range(1, 13)]
        ratio = statistics.median(b / a for a, b in samples)
        budget_ratio = statistics.median(b / max(a * registration["workingThreshold"], a + registration["workingAbsoluteAllowanceMilliseconds"]) for a, b in samples)
        results.append({"case": case, "baseline": before, "candidate": after, "stream": index + 1,
                        "pairedRepetitions": 12, "medianPairedLatencyRatio": ratio, "medianPairedBudgetRatio": budget_ratio,
                        "withinOriginalLatencyBudget": budget_ratio <= 1})
data = {"scope": "First and second sequential 10000-chunk streams are retained separately. The full server CPU, allocation, working-set and rate budgets are checked from the normal report.", "requests": 288, "comparisons": results}
(root / "pressure-stream-positions.json").write_text(json.dumps(data, indent=2) + "\n")
for row in results:
    if not row["withinOriginalLatencyBudget"]:
        print(row)
if not all(row["withinOriginalLatencyBudget"] for row in results):
    raise SystemExit("A measured stream position exceeded the original latency budget")
