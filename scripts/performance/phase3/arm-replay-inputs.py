"""Use only the hash-verified publications and workload history from the failed native job."""
import hashlib
import json
import os
import stat
import sys
from pathlib import Path, PurePosixPath
from zipfile import ZipFile

DIGEST = "f037fadcc0e3007b0ca2ea1c104750d9857b997c105e7f1ce4c167412440b659"
BASE = "96ffd94da1286becc60404858c948824235bea93"
PR = "10d9190d52d764a547841c696e4daa8edaca4b61"
FILES = {"fixed":179,"legacy":179,"candidate":179,"fixed-tools":40}

def read(root,name):
    return json.loads((root/name).read_bytes())

def fingerprints(rows):
    assert len(rows)==4 and {a["id"] for a in rows}==set(FILES)
    pins = {}
    for a in rows:
        arm = a["id"]
        assert a["sourceSdk"] == ("10.0.404" if arm=="fixed-tools" else "11.0.100")
        if arm!="fixed-tools":
            assert a["sourceSha"] == (PR if arm=="candidate" else BASE)
        pins[arm]={r["path"]:(r["bytes"],r["sha256"]) for r in a["files"]}
        assert len(pins[arm])==len(a["files"])==FILES[arm]
    normalize = lambda arm:{k[len(arm):]:v for k,v in pins[arm].items()}
    assert normalize("fixed")==normalize("legacy") and normalize("candidate")!=normalize("fixed")
    return pins

def extract(archive,root):
    with archive.open("rb") as stream:
        assert hashlib.file_digest(stream,"sha256").hexdigest()==DIGEST
    root.mkdir()
    with ZipFile(archive) as z:
        names=z.namelist()
        assert len(names)==len(set(names))
        for name in ("source-bindings.json","summary.json","measure/manifest.json","configuration.json","qualification-state.json"):
            path=root/name
            path.parent.mkdir(parents=True,exist_ok=True)
            path.write_bytes(z.read("phase3-gateway/"+name))
        (root/"frozen.json").write_bytes(z.read("phase3-input-integrity.json"))
        for arm,files in fingerprints(read(root,"source-bindings.json")).items():
            prefix = {"seed","drain","provider","observer","client"} if arm=="fixed-tools" else {arm+"-gateway",arm+"-migrator"}
            for name,(size,digest) in files.items():
                item=PurePosixPath(name)
                assert item.parts[0] in prefix and len(item.parts)>1 and ".." not in item.parts and "\\" not in name
                info=z.getinfo("phase3-gateway/work/"+name)
                mode=info.external_attr>>16
                assert stat.S_ISREG(mode) and info.file_size==size
                data=z.read(info)
                assert hashlib.sha256(data).hexdigest()==digest
                dest=root/"work"/name
                dest.parent.mkdir(parents=True,exist_ok=True)
                with dest.open("xb") as f: f.write(data)
                if os.name!="nt": dest.chmod(mode & 0o755)
    print("Verified all 577 publication files from the official ARM64 retry.")

def compare(root,stage,complete):
    assert fingerprints(read(root,"source-bindings.json"))==fingerprints(read(stage,"source-bindings.json"))
    if not complete: return
    q=read(stage,"qualification-state.json")
    assert q["architecture"]=="Arm64" and q["profile"]=="pressure" and q["candidateRevision"]==PR and q["baselineRevision"]==BASE
    assert q["interleavedControl"] and not q["sameRevisionControl"] and len(q["financial"])==3
    assert all(x["fullyReconciled"] and x["financialInvariantsPassed"] and x["recordedSpendConservationPassed"] for x in q["financial"])
    assert read(stage,"published-input-integrity.json")["passed"]
    assert read(stage.parent,"phase3-input-integrity.json")==read(root,"frozen.json")
    cfg=read(stage,"configuration.json")
    for key in ("architecture","profile","runs","interleavedControl","sameRevisionControl","cpuPlacement","requireStreamQuiescence","diagnosticBudgets"):
        assert cfg.get(key)==read(root,"configuration.json").get(key),key
    fields=("run","cohort","case","caseId","logicalCaseId","providerInstanceId","sourceSha","requests","warmups")
    inventory=lambda d:[tuple(x[key] for key in fields) for x in read(d,"measure/manifest.json")]
    assert len(inventory(stage))==144 and inventory(stage)==inventory(root)
    s=read(stage,"summary.json")
    signature=lambda report:{(r["caseId"],r["logicalCaseId"],r["configurationSignature"]) for r in report["runs"]}
    assert s["collectionValidated"] and s["allWorkloadsPassed"] and signature(s)==signature(read(root,"summary.json"))
    assert len(s["runs"])==144 and all(r["requests"]==r["validated"]==1 and r["failures"]==r["externalWarmups"]==0 for r in s["runs"])
    print("Verified 144 windows, original arm order and histories, CPU placement, financial conservation and all publications.")

if __name__=="__main__":
    mode=sys.argv[1]
    a,b=map(Path,sys.argv[2:])
    if mode=="extract":extract(a,b)
    else:
        assert mode in ("publications","complete")
        compare(a,b,mode=="complete")
