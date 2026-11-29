"""Bind the compiled inputs, actual measurement driver, sampler and prospective schedule to Git."""
import argparse
import hashlib
import json
from pathlib import Path
import subprocess

DEF = Path(__file__).resolve().parent
ROOT = DEF.parents[3]
BASE = "96ffd94da1286becc60404858c948824235bea93"
PARENT = "04be23aaa88f1bddca9c8ffe8d571f11b733f98b"


def check_sources():
    git = lambda *args: subprocess.check_output(["git", "-C", str(ROOT), *args])
    source = git("rev-parse", "HEAD").decode().strip()
    assert git("rev-parse", "HEAD^").decode().strip() == PARENT
    names = ["scripts/qualification/run-matched.ps1", "scripts/qualification/owned-process.ps1",
             "scripts/performance/phase3/run-paired-gateway.ps1", "scripts/performance/phase3/settle-inputs.py",
             ".github/workflows/pr1778-pressure-tier-crossover.yml"]
    names += git("ls-files", "--", DEF.relative_to(ROOT).as_posix()).decode().splitlines()
    changed = set(git("diff", "--name-only", PARENT, source).decode().splitlines())
    assert changed <= set(names) and "scripts/qualification/run-matched.ps1" in changed
    files = {}
    for name in names:
        committed = git("show", f"{source}:{name}")
        actual = (ROOT / name).read_bytes()
        assert committed == actual, name
        files[name] = hashlib.sha256(actual).hexdigest()
    return {"checkout": source, "parent": PARENT, "baseline": BASE, "sources": files}


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    args.output.write_text(json.dumps(check_sources(), indent=2) + "\n")
