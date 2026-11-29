"""Reject changes outside the fixture-resource intervention and bind the original scorers."""
from hashlib import sha256
import json
from pathlib import Path
import subprocess
import sys

HERE=Path(__file__).resolve().parent
ROOT=HERE.parents[3]
BASE="04be23aaa88f1bddca9c8ffe8d571f11b733f98b"
git=lambda *args:subprocess.check_output(["git","-C",str(ROOT),*args])

def check():
    head=git("rev-parse","HEAD").decode().strip()
    git("merge-base","--is-ancestor",BASE,head)
    new=git("ls-files",HERE.relative_to(ROOT).as_posix()).decode().splitlines()
    allowed=set(new)|{".github/workflows/pr1778-pressure-resource-slots.yml","scripts/qualification/run-matched.ps1",
                      "scripts/performance/phase3/run-paired-gateway.ps1","scripts/qualification/reconcile.py","scripts/qualification/qualification.py"}
    altered=set(git("diff","--name-only",BASE,head).decode().splitlines());assert altered==allowed
    fixed={"scripts/qualification/summarize.py","scripts/qualification/frozen-inputs.json","scripts/qualification/owned-process.ps1",
           "scripts/qualification/gateway-cpu-placement.ps1","scripts/qualification/accounting.sql","scripts/qualification/Drain/snapshot.sql",
           "scripts/performance/phase3/settle-inputs.py","scripts/performance/phase3/check-pressure-arm-orders.py",
           "scripts/performance/phase3/check-gateway-budgets.ps1","scripts/performance/phase3/extended-cpu.py"}
    hashes={}
    for name in sorted(allowed|fixed):
        expected=git("show",f"{head}:{name}"); actual=(ROOT/name).read_bytes()
        assert actual==expected,name
        if name in fixed:assert expected==git("show",f"{BASE}:{name}"),name
        hashes[name]=sha256(expected).hexdigest()
    return {"checkout":head,"parent":BASE,"sources":hashes,"unchangedBudgetAndAccountingSources":sorted(fixed)}

if __name__=="__main__":Path(sys.argv[1]).write_text(json.dumps(check(),indent=2)+"\n")
