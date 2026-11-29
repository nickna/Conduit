"""Restore only the official native publications and verify both repeated full histories."""
from hashlib import sha256
import json
from pathlib import Path, PurePosixPath
import sys
from zipfile import ZipFile

BASE="96ffd94da1286becc60404858c948824235bea93"
HEAD="10d9190d52d764a547841c696e4daa8edaca4b61"
DIGEST="266d671aff6a9a77eda73f7a3ec701277e6eedf203a1635e2f96cffea5c2a74c"
PLACEMENT={"gateway":"0,2","fixture":"1,3","siblingGroups":["0,2","1,3"]}
DIRS={"fixed-gateway","fixed-migrator","legacy-gateway","legacy-migrator","candidate-gateway","candidate-migrator","client","drain","observer","provider","seed"}
STAGES=(("measure","",414,23),("core-measure","core-",126,7))

def read(root, name):
    return json.loads((root/name).read_bytes())

def restore(archive, dest):
    with archive.open("rb") as f:
        from hashlib import file_digest
        assert file_digest(f,"sha256").hexdigest()==DIGEST
    dest.mkdir(parents=True,exist_ok=False)
    with ZipFile(archive) as z:
        assert len(z.namelist())==len(set(z.namelist()))
        names=["source-bindings.json","qualification-state.json","published-input-integrity.json"]
        for folder,prefix,_,_ in STAGES:
            names.extend((folder+"/manifest.json",prefix+"configuration.json",prefix+"summary.json"))
        for name in names:
            target=dest/name
            target.parent.mkdir(parents=True,exist_ok=True)
            target.write_bytes(z.read("phase3-gateway/"+name))
        state=read(dest,"qualification-state.json")
        assert (state["baselineRevision"],state["candidateRevision"],state["architecture"],state["profile"])==(BASE,HEAD,"X64","main")
        assert state["interleavedControl"] and state["primaryCollectionValidated"] and state["coreCollectionValidated"] and state["coreAllWorkloadsPassed"]
        assert len(state["financial"])==3 and all(r["financialInvariantsPassed"] and r["recordedSpendConservationPassed"] for r in state["financial"])
        assert read(dest,"published-input-integrity.json")["passed"]
        for _,prefix,_,_ in STAGES:
            assert read(dest,prefix+"configuration.json")["cpuPlacement"]==PLACEMENT
        records={r["id"]:r for r in read(dest,"source-bindings.json")}
        assert {k:len(r["files"]) for k,r in records.items()}=={"fixed":179,"legacy":179,"candidate":179,"fixed-tools":39}
        assert records["fixed"]["sourceSha"]==records["legacy"]["sourceSha"]==BASE and records["candidate"]["sourceSha"]==HEAD
        declared=set()
        for r in records.values():
            for item in r["files"]:
                path=PurePosixPath(item["path"])
                assert path.parts[0] in DIRS and not {"..","."}.intersection(path.parts) and str(path) not in declared
                raw=z.read("phase3-gateway/work/"+str(path))
                assert len(raw)==item["bytes"] and sha256(raw).hexdigest()==item["sha256"]
                declared.add(str(path))
                target=dest/"work"/path
                target.parent.mkdir(parents=True,exist_ok=True)
                target.write_bytes(raw)
                if (z.getinfo("phase3-gateway/work/"+str(path)).external_attr>>16)&0o111:
                    target.chmod(0o755)
        assert declared=={str(PurePosixPath(n).relative_to("phase3-gateway/work")) for n in z.namelist() if n.startswith("phase3-gateway/work/") and len(PurePosixPath(n).parts)>3 and PurePosixPath(n).parts[2] in DIRS}
    print("Restored and SHA-verified the 576 measured publication files for run 46190384780 artifact 15291504070.")

def compare(reference, new, order):
    assert order in ("original","reversed")
    for folder,prefix,count,ncases in STAGES:
        ref,measured=(read(root,folder+"/manifest.json") for root in (reference,new))
        assert len(ref)==len(measured)==count
        assert read(reference,prefix+"configuration.json")["cpuPlacement"]==PLACEMENT
        placement=read(new,prefix+"configuration.json")["cpuPlacement"]
        groups=placement["siblingGroups"]
        assert len(groups)==2 and all(len(g.split(","))==2 for g in groups)
        assert len({int(cpu) for group in groups for cpu in group.split(",")})==4
        assert (placement["gateway"],placement["fixture"])==tuple(groups)
        assert placement==read(new,"configuration.json")["cpuPlacement"]
        def signature(rows):
            return {(r["case"],r["run"],r["cohort"]):(r["logicalCaseId"],r["configurationSignature"],r["requests"],r["externalWarmups"]) for r in rows}
        sig0,sig1=(signature(read(root,prefix+"summary.json")["runs"]) for root in (reference,new))
        assert len(sig0)==count and sig0==sig1
        for run in range(1,7):
            a,b=([r for r in rows if r["run"]==run] for rows in (ref,measured))
            sched0,sched1=(list(dict.fromkeys(r["cohort"] for r in rows)) for rows in (a,b))
            assert len(sched0)==3 and sched1==(sched0 if order=="original" else sched0[::-1])
            for arm in sched0:
                s0,s1=([tuple(r[k] for k in ("case","logicalCaseId","warmups","requests")) for r in rows if r["cohort"]==arm] for rows in (a,b))
                assert len(s0)==ncases and s0==s1
    print("Matched ordinary X64 placement, all 540 request signatures and all six "+order+" cohort orders to the retained official run.")

if __name__=="__main__":
    op=sys.argv[1]
    if op=="restore":
        restore(Path(sys.argv[2]),Path(sys.argv[3]))
    else:
        assert op=="compare"
        compare(Path(sys.argv[2]),Path(sys.argv[3]),sys.argv[4])
