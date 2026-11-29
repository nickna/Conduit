"""Check unchanged binaries, payload signatures, opposite arm order and both six-pair gates."""
import json
import sys
from collections import defaultdict
from pathlib import Path

def read(folder, name):
    return json.loads((folder / name).read_bytes())

def verify_publications(first, second):
    def inventory(folder):
        return {a["id"]: (a.get("sourceSha"), a["sourceSdk"], {f["path"]: (f["sha256"],f["bytes"]) for f in a["files"]})
                for a in read(folder, "source-bindings.json")}
    a, b = inventory(first), inventory(second)
    assert a == b
    assert {k: len(a[k][2]) for k in a} == {"fixed":179, "legacy":179, "candidate":179, "fixed-tools":39}
    assert a["fixed"][0] == a["legacy"][0] == "10d9190d52d764a547841c696e4daa8edaca4b61"
    assert a["candidate"][0] == "5da774d93389e77c3a653d46719324be52a835b1"
    strip = lambda arm: {p[len(arm):]: f for p, f in a[arm][2].items()}
    assert strip("fixed") == strip("legacy") != strip("candidate")
    print("All 576 publication files are unchanged between blocks.")

def verify_order(first, second):
    for run in range(1,7):
        blocks = [[row for row in block if row["run"] == run] for block in (first, second)]
        orders = [tuple(dict.fromkeys(r["cohort"] for r in block)) for block in blocks]
        assert len(orders[0]) == 3 and orders[0] == orders[1][::-1]
        for arm in orders[0]:
            signatures = [tuple((r["case"],r["logicalCaseId"],r["requests"],r["warmups"]) for r in block if r["cohort"] == arm)
                          for block in blocks]
            assert signatures[0] and signatures[0] == signatures[1]

def compare_blocks(first, second, compare_runs):
    result = {}
    all_scores={}
    assert read(first,"qualification-state.json")["architecture"] == read(second,"qualification-state.json")["architecture"]
    for folder in (first, second):
        q=read(folder,"qualification-state.json")
        assert q["architecture"] in ("X64","Arm64") and q["profile"] == "main" and q["interleavedControl"] and not q["sameRevisionControl"]
        assert (q["baselineRevision"],q["candidateRevision"]) == ("10d9190d52d764a547841c696e4daa8edaca4b61","5da774d93389e77c3a653d46719324be52a835b1")
        assert q['primaryCollectionValidated'] and len(q["financial"]) == 3 and all(r["fullyReconciled"] and r["financialInvariantsPassed"] and r["recordedSpendConservationPassed"] for r in q["financial"])
        assert read(folder, "published-input-integrity.json")["passed"]
    assert read(first.parent, "phase3-input-integrity.json") == read(second.parent, "phase3-input-integrity.json")
    for stage, prefix, manifest, count in (("responses","","measure",18),):
        stages = [read(folder, prefix+"summary.json") for folder in (first, second)]
        configs = [read(folder, prefix+"configuration.json") for folder in (first,second)]
        assert configs[0]["cpuPlacement"] == configs[1]["cpuPlacement"]
        assert not any(c.get("diagnosticBudgets") for c in configs)
        assert all(s["collectionValidated"] and s["allWorkloadsPassed"] and len(s["runs"]) == count for s in stages)
        assert all(r['case']=='responses-json' and r['requests']==r['validated']==1000 and r['externalWarmups']==100 for s in stages for r in s['runs'])
        verify_order(*(read(folder,manifest+"/manifest.json") for folder in (first,second)))
        def signatures(summary):
            return {(r["case"], r["run"], r["cohort"]): (r["logicalCaseId"], r["configurationSignature"], r["requests"], r["externalWarmups"])
                    for r in summary["runs"]}
        assert len(signatures(stages[0])) == count and signatures(stages[0]) == signatures(stages[1])
        sample_sets = []
        for s in stages:
            data = defaultdict(list)
            for row in s["runs"]:
                assert row["requests"] == row["validated"] and row["failures"] == 0
                data[row["case"],row["cohort"]].append(row)
            sample_sets.append(data)
        output = {}
        for c in stages[0]["comparisons"]:
            case, left, right = c["case"],c["baseline"],c["candidate"]
            direction = left+"->"+right
            blocks = [[data[case,left], data[case,right]] for data in sample_sets]
            combined = [[*blocks[0][i], *[dict(r,run=r["run"]+6) for r in blocks[1][i]]] for i in (0,1)]
            for ix, (label, rows) in enumerate(zip(("original","reversed","combined"),[*blocks,combined])):
                score = compare_runs(*rows)
                all_scores.setdefault(stage,{}).setdefault(case,{}).setdefault(label,{})[direction]=score
                assert score["pairedRuns"] == list(range(1,13 if ix==2 else 7))
                if ix < 2:
                    recorded = next(x for x in stages[ix]["comparisons"] if (x["case"],x["baseline"],x["candidate"]) == (case,left,right))
                    assert recorded["metrics"] == score["metrics"]
                output.setdefault(case,{}).setdefault(label,{})[direction] = {
                    k:100*(v["medianPairedRatio"]-1) for k,v in score["metrics"].items() if v["status"]=="outside-working-threshold"}
        for case, labels in output.items():
            for label, sides in labels.items():
                assert set(sides)=={"fixed->legacy","legacy->fixed","fixed->candidate","legacy->candidate"}
                if any(sides.values()):
                    print(stage, case, label, {k:v for k,v in sides.items() if v})
        result[stage]=output
    (first.parent/'all-paired-scores.json').write_text(json.dumps(all_scores,indent=2)+'\n')
    return result

if __name__ == "__main__":
    mode, first, second = sys.argv[1], Path(sys.argv[2]), Path(sys.argv[3])
    verify_publications(first, second)
    if mode == "score":
        sys.path.insert(0,str(Path(__file__).resolve().parents[2]/"qualification"))
        from summarize import compare_runs
        results = compare_blocks(first, second, compare_runs)
        Path(sys.argv[4]).write_text(json.dumps(results,indent=2)+"\n")
        if any(any(sides.values()) for stage in results.values() for case in stage.values() for sides in case.values()):
            sys.exit("An original, reversed or combined comparison exceeded the existing budgets.")
    else:
        assert mode == "publications"
