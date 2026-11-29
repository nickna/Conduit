"""Verify all six directions of a calibrated, full-profile identical-binary control."""
from collections import defaultdict
from itertools import permutations
import json
from pathlib import Path
import re
import sys

QUALIFICATION = Path(__file__).resolve().parents[2] / "qualification"
sys.path.insert(0, str(QUALIFICATION))
from summarize import sha256, summarize


ARMS = {"fixed", "legacy", "candidate"}
CORE_CASES = {"chat-json", "standard-short", "enhanced-short", "standard-tools",
              "enhanced-tools", "responses-json", "responses-sse"}


def require(ok, message):
    if not ok:
        raise ValueError(message)


def verify(root, profile):
    def read(name):
        return json.loads((root / name).read_bytes())

    require(profile in ("main", "pressure"), "Unexpected profile")
    state = read("qualification-state.json")
    revision = state["baselineRevision"]
    require(state["profile"] == profile and state["sameRevisionControl"] is True
            and state["interleavedControl"] is True and state["candidateRevision"] == revision
            and re.fullmatch(r"[0-9a-f]{40}", revision), "Inconsistent control source or mode")
    financial = state["financial"]
    prefixes = ("", "core-") if profile == "main" else ("",)
    manifests = [sha256(root / (prefix + "measure/manifest.json")) for prefix in prefixes]
    require(len(financial) == 3 and {f["cohort"] for f in financial} == ARMS
            and all(f["sourceSha"] == revision and f["financialInvariantsPassed"]
                    and f["recordedSpendConservationPassed"] for f in financial),
            "Missing same-source financial evidence")
    for f in financial:
        arm = f["cohort"]
        receipt = read(arm + "-financial.json")
        expectation_name = arm + "-financial-expectation.json"
        expectation = read(expectation_name)
        require(expectation["cohort"] == receipt["cohort"] == arm and expectation["sourceSha"] == revision
                and receipt["database"] == expectation["postgresDatabase"] == "phase2_" + arm
                and receipt["redisDatabase"] == expectation["redisDatabase"] and expectation["profileSources"] == manifests
                and receipt["inputEvidence"]["expectationSha256"] == sha256(root / expectation_name)
                and receipt["inputEvidence"]["snapshotSha256"] == sha256(root / "accounting" / arm / "snapshot.json")
                and all(receipt[k] == f[k] for k in ("recordedSpendConservationPassed", "financialInvariantsPassed", "fullyReconciled")),
                "Control financial receipt differs from qualification")
    integrity = read("published-input-integrity.json")
    publications = read("source-bindings.json")
    require(integrity["passed"] and integrity["actualFiles"] == integrity["expectedFiles"]
            == sum(len(p["files"]) for p in publications), "Incomplete publication verification")
    require(len(publications) == 4 and {p["id"] for p in publications} == ARMS | {"fixed-tools"},
            "Unexpected publication inventory")
    copies = {}
    for pub in publications:
        arm = pub["id"]
        if arm == "fixed-tools":
            continue
        require(pub["sourceSha"] == revision and pub["files"], "Wrong control publication source")
        files = {}
        for f in pub["files"]:
            name = f["path"]
            require(name.startswith((arm + "-gateway/", arm + "-migrator/"))
                    and re.fullmatch(r"[0-9a-f]{64}", f["sha256"]) and f["bytes"] >= 0,
                    "Invalid control file binding")
            files[name[len(arm):]] = f["sha256"], f["bytes"]
        require(len(files) == len(pub["files"]), "Repeated control file path")
        copies[arm] = files
    require(copies["fixed"] == copies["legacy"] == copies["candidate"], "Control publications differ")

    repetitions = 6 if profile == "main" else 12
    runs = set(range(1, repetitions + 1))
    standard_catalog = "phase0-catalog.json" if profile == "main" else "pressure-native-catalog.json"
    stock = json.loads((QUALIFICATION / standard_catalog).read_bytes())["cases"]
    for prefix in prefixes:
        summary = read(prefix + "summary.json")
        config = read(prefix + "configuration.json")
        directory = root / (prefix + "measure")
        execution = read(prefix + "measure/bindings.json")
        require(config["runs"] == repetitions and config["sameRevisionControl"] is True
                and config["interleavedControl"] is True and config["baselineRevision"] == revision
                and not config.get("diagnostic") and not config.get("diagnosticBudgets")
                and summary["collectionValidated"] and summary["allWorkloadsPassed"]
                and execution["nativeArchitecture"] == state["architecture"]
                and execution["configurationSha256"] == sha256(root / (prefix + "configuration.json")),
                "Incomplete control workload")
        for cohorts in (config["cohorts"], execution["cohorts"]):
            require(len(cohorts) == 3 and {c["id"] for c in cohorts} == ARMS
                    and all(c["sourceSha"] == revision for c in cohorts), "Control cohort sources differ")
        for arm in config["cohorts"]:
            gateway = arm["gateway"]
            entry = "-gateway/ConduitLLM.Gateway.dll"
            measured = [f["sha256"] for f in execution["files"] if f["path"] == gateway]
            require(gateway.endswith("/" + arm["id"] + entry) and measured == [copies[arm["id"]][entry][0]],
                    "Measured Gateway differs from control publication")
        catalog_path = directory / "catalog.source.json"
        cases = [c["id"] for c in json.loads(catalog_path.read_bytes())["cases"]]
        require(cases == [c["id"] for c in stock if not prefix or c["id"] in CORE_CASES], "Incomplete full-profile catalog")
        histories = defaultdict(list)
        for w in read(prefix + "measure/manifest.json"):
            require(w["passed"] and w["sourceSha"] == revision, "Wrong control workload source or result")
            histories[w["run"], w["cohort"]].append((w["case"], w["logicalCaseId"]))
        for n in runs:
            history = histories[n, "fixed"]
            require(len(history) == len(cases) and history == histories[n, "legacy"] == histories[n, "candidate"],
                    "Control arms did not run the same workload history")
        pairs = [(p["baseline"], p["candidate"]) for p in config["comparisons"]]
        require(len(pairs) == 6 and set(pairs) == set(permutations(ARMS, 2)), "Missing ordered control comparisons")
        # Reuse the scorer that reads the original client, observer and scrape files. Summaries alone
        # cannot distinguish real measurements from identical numbers copied to all three arms.
        replay = summarize(directory, config, catalog_path)
        require(replay["allWorkloadsPassed"] and all(replay[k] == summary[k] for k in
                ("bindings", "catalogSha256", "inputEvidence", "runs", "comparisons", "reportSources", "knownPersistedSpendDrain")),
                "Control summary differs from raw workload evidence")


if __name__ == "__main__":
    verify(Path(sys.argv[1]), sys.argv[2])
