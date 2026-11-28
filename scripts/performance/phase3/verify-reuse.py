from pathlib import Path
import json,sys

previous,now=map(Path,sys.argv[1:3])
def read(d,n): return json.loads((d/n).read_bytes())
q=read(previous,"qualification-state.json")
assert q["sameRevisionControl"] and q["baselineRevision"]==q["candidateRevision"]=="96ffd94da1286becc60404858c948824235bea93"
assert read(previous,"published-input-integrity.json")["passed"]
arms=lambda d:{r["id"]:r for r in read(d,"source-bindings.json")}
old,new=arms(previous),arms(now)
for arm in ("fixed","legacy","fixed-tools"):
    a,b=old[arm],new[arm]
    files=lambda x:{f["path"]:(f["bytes"],f["sha256"]) for f in x["files"]}
    assert a["sourceSdk"]==b["sourceSdk"] and a.get("sourceSha")==b.get("sourceSha")
    assert len(a["files"])==(40 if arm=="fixed-tools" else 179) and files(a)==files(b)
assert new["candidate"]["sourceSha"]=="10d9190d52d764a547841c696e4daa8edaca4b61"
print("Verified identical Gateway, migrator and fixture files across calibration and candidate measurements.")
