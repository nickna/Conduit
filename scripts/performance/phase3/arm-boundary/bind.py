"""Freeze scope, capture inputs, and compare the exact chronological triplets to the completed native receipt."""
from hashlib import sha256
from itertools import permutations
import json
from pathlib import Path
import subprocess
import sys
from zipfile import ZipFile

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[3]
PARENT = "062dc0d47abee1fffc8a92a6ea1778b6d949289d"
BASE = "96ffd94da1286becc60404858c948824235bea93"
PR = "10d9190d52d764a547841c696e4daa8edaca4b61"
HIST = [11, 12, 17, 18, 31, 32, 37, 38, 59, 60, 65, 66]
LAST = "eb643aa830c95bb488adb1cf33ee1cfce38c462370f7fc3da8015176d64d17fd"
ARMS = ("fixed", "legacy", "candidate")
def read(path):
    return json.loads(path.read_bytes())

def plan(archive):
    with archive.open("rb") as f:
        import hashlib
        assert hashlib.file_digest(f, "sha256").hexdigest() == LAST
    with ZipFile(archive) as z:
        data=lambda name:json.loads(z.read("phase3-gateway/"+name))
        m, s, q = data("measure/manifest.json"), data("summary.json"), data("qualification-state.json")
        assert len(m) == len(s["runs"]) == 72 * 12 and q["architecture"] == "Arm64"
        assert q["baselineRevision"] == BASE and q["candidateRevision"] == PR and not q["sameRevisionControl"]
        assert s["allWorkloadsPassed"] and s["collectionValidated"] and all(v["fullyReconciled"] for v in q["financial"])
        result=[]
        for i,native in enumerate(HIST,1):
            subset=[v for v in m if v["run"]==native]
            arms=list(dict.fromkeys(v["cohort"] for v in subset))
            cases=[v["case"] for v in subset if v["cohort"]==arms[0]]
            h=int(subset[0]["logicalCaseId"].split("-r")[1].split("-")[0])
            assert h in (6,9) and len(cases)==len(set(cases))==4 and set(arms)==set(ARMS)
            for a in arms:
                group=[v for v in subset if v["cohort"]==a]
                assert [v["case"] for v in group]==cases and [v["logicalCaseId"] for v in group]==[f"pressure64-r{h}-{case}" for case in cases]
            result.append(dict(run=i,nativeRun=native,history=h,rotation=(native-1)//24,direction="original" if native%2 else "reversed",mode="default",arms=arms,cases=cases))
        for h in (6,9):
            assert {tuple(r["arms"]) for r in result if r["history"]==h}==set(permutations(ARMS))
        return result

def bind():
    git=lambda *args:subprocess.check_output(["git","-C",str(ROOT),*args])
    head=git("rev-parse","HEAD").decode().strip()
    git("merge-base","--is-ancestor",PARENT,head)
    drivers=["scripts/qualification/run-matched.ps1","scripts/performance/phase3/run-paired-gateway.ps1"]
    new=git("ls-files","--",HERE.relative_to(ROOT).as_posix()).decode().splitlines()+[".github/workflows/pr1778-arm-paced-boundary.yml"]
    changed=set(git("diff","--name-only",PARENT,head).decode().splitlines())
    assert set(drivers)<=changed<=set(drivers+new), changed
    frozen=git("ls-files","--","scripts/performance/phase3/tier-diagnostic","scripts/performance/phase3/settle-inputs.py","scripts/qualification/summarize.py","scripts/qualification/reconcile.py","scripts/qualification/owned-process.ps1","scripts/qualification/gateway-cpu-placement.ps1").decode().splitlines()
    files={}
    for name in drivers+new+frozen:
        committed=git("show",f"{head}:{name}"); actual=(ROOT/name).read_bytes()
        assert actual.replace(b"\r\n", b"\n")==committed
        files[name]=sha256(committed).hexdigest()
    return dict(checkout=head,parent=PARENT,baseline=BASE,candidate=PR,priorArtifact="15316301996",priorSha256=LAST,sources=files)

if __name__=="__main__":
    if sys.argv[1]=="schedule":
        result=plan(Path(sys.argv[2]))
        if len(sys.argv)>3:
            Path(sys.argv[3]).write_text(json.dumps(result,indent=2)+"\n")
        else:
            assert result==read(HERE/"schedule.json")
    else:
        Path(sys.argv[1]).write_text(json.dumps(bind(),indent=2)+"\n")
