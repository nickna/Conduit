from itertools import permutations
import json
from pathlib import Path
import sys

root = Path(sys.argv[1])
arms = {"fixed", "legacy", "candidate"}
read = lambda name: json.loads((root / name).read_bytes())
state = read("qualification-state.json")
assert state["sameRevisionControl"] and state["baselineRevision"] == state["candidateRevision"]
assert state["interleavedControl"] and state["architecture"] == "Arm64"
assert {item["cohort"] for item in state["financial"]} == arms and len(state["financial"]) == 3
assert all(item["sourceSha"] == state["baselineRevision"] and item["financialInvariantsPassed"] and item["recordedSpendConservationPassed"] for item in state["financial"])
pubs = {}
for item in read("source-bindings.json"):
    arm = item["id"]
    if arm == "fixed-tools":
        continue
    assert item["sourceSha"] == state["baselineRevision"] and arm not in pubs
    pubs[arm] = {f["path"][len(arm):]: (f["sha256"], f["bytes"]) for f in item["files"]}
    assert len(pubs[arm]) == len(item["files"]) == 179
assert set(pubs) == arms and pubs["fixed"] == pubs["legacy"] == pubs["candidate"]
cfg = read("configuration.json")
assert cfg["runs"] == 6 and cfg["providerUploadStorage"]["fileSystem"] == "tmpfs"
for name, manifest_name, expected_cases in (("summary.json", "measure/manifest.json", 23),
                                          ("core-summary.json", "core-measure/manifest.json", 7)):
    summary, manifest = read(name), read(manifest_name)
    assert summary["allWorkloadsPassed"] and summary["collectionValidated"]
    assert len(manifest) == len(summary["runs"]) == 6 * 3 * expected_cases
    assert all(row["requests"] == row["validated"] and row["failures"] == 0 for row in summary["runs"])
    assert len({row["case"] for row in manifest}) == expected_cases
    for rep in range(1, 7):
        histories = [[(r["case"], r["logicalCaseId"], r["warmups"], r["requests"]) for r in manifest
                      if r["cohort"] == arm and r["run"] == rep] for arm in sorted(arms)]
        assert len(histories[0]) == expected_cases and histories[0] == histories[1] == histories[2]
    for case in {r["case"] for r in manifest}:
        pairs = [(c["baseline"], c["candidate"]) for c in summary["comparisons"] if c["case"] == case]
        assert len(pairs) == 6 and set(pairs) == set(permutations(arms, 2))
    print(name, expected_cases, "mixed cases with all six ordered comparisons")
