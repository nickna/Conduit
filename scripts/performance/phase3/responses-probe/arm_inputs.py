"""Restore signed ARM application files, pin native tooling, and check the exact prior reversed histories."""
from hashlib import file_digest,sha256
from pathlib import Path,PurePosixPath
from zipfile import ZipFile
import json,sys

BASE="96ffd94da1286becc60404858c948824235bea93"
PR="10d9190d52d764a547841c696e4daa8edaca4b61"
PRIOR="7f7b6be876c5fd314ba97462fe019dea4708de41"
DONOR_SHA="f094c965d130996f6041664241e307febabebf39f15ded18d571ace91db82c25"
RANKED_SHA="20f5dfad6731f8a2490ca25d89ad63e51764335b2078976f788914d73c6e83dd"
MASK={"gateway":"0,1","fixture":"2,3","siblingGroups":["0","1","2","3"]}
DIRS={"fixed-gateway","fixed-migrator","legacy-gateway","legacy-migrator","candidate-gateway","candidate-migrator","client","drain","observer","provider","seed"}
TOOLS={"client":"Conduit.Phase0.Workload","provider":"Conduit.Qualification.ProviderV2","observer":"Conduit.ServerObserver","drain":"DrainProbe"}
EXPECTED_MISSING={k+"/"+n+s for k,n in TOOLS.items() for s in (".dll",".pdb")}

def digest(p):
    with p.open("rb") as f:return file_digest(f,"sha256").hexdigest()
def read(p):return json.loads(p.read_bytes())
def write(p,x):p.write_text(json.dumps(x,indent=2)+"\n")

def restore(donor,ranked,builds,dest):
    assert digest(donor)==DONOR_SHA and digest(ranked)==RANKED_SHA
    dest.mkdir(exist_ok=False,parents=True)
    with ZipFile(donor) as zd,ZipFile(ranked) as zr:
        def get(z,n):return json.loads(z.read("phase3-gateway/"+n+".json"))
        for z in (zd,zr):
            q=get(z,"qualification-state");assert q["architecture"]=="Arm64" and q["baselineRevision"]==BASE and q["candidateRevision"]==PR and q["interleavedControl"]
            assert all(f["financialInvariantsPassed"] and f["recordedSpendConservationPassed"] for f in q["financial"])
            assert get(z,"published-input-integrity")["passed"] and len(z.namelist())==len(set(z.namelist()))
        assert get(zr,"qualification-state")["qualificationCheckout"]==PRIOR
        target=get(zr,"source-bindings");origin=get(zd,"source-bindings")
        def bypath(v):return {f["path"]:f for group in v for f in group["files"]}
        src,final=bypath(origin),bypath(target);assert set(src)==set(final) and len(src)==576
        from_archive={k for k in src if src[k]["sha256"]!=final[k]["sha256"]};assert from_archive==EXPECTED_MISSING
        changes=[];pinned=json.loads(json.dumps(target))
        for f in bypath(pinned).values():
            n=f["path"];p=PurePosixPath(n);assert len(p.parts)>=2 and p.parts[0] in DIRS and ".." not in p.parts and not p.is_absolute()
            item="phase3-gateway/work/"+n;raw=zd.read(item)
            assert len(raw)==src[n]["bytes"] and sha256(raw).hexdigest()==src[n]["sha256"]
            if n in from_archive:raw=(builds/p).read_bytes()
            h=sha256(raw).hexdigest()
            if h!=f["sha256"]:
                assert n in EXPECTED_MISSING
                changes.append(dict(path=n,previous=f["sha256"],now=h,bytes=len(raw)))
            f.update(sha256=h,bytes=len(raw))
            path=dest/"work"/p;path.parent.mkdir(parents=True,exist_ok=True);path.write_bytes(raw)
            if (zd.getinfo(item).external_attr>>16)&0o111:path.chmod(0o755)
        for n in ("summary","core-summary","measure/manifest","core-measure/manifest","qualification-state","configuration","core-configuration"):
            p=dest/(n+".json");p.parent.mkdir(parents=True,exist_ok=True);write(p,get(zr,n))
        write(dest/"source-bindings.json",pinned)
        result=dict(donorId=15286379393,donorDigest=DONOR_SHA,rankedId=15312291714,rankedDigest=RANKED_SHA,rankedCheckout=PRIOR,
               exactAppMigratorFiles=537,restoredKnown=568,rebuiltFromOriginalFixedToolSources=sorted(EXPECTED_MISSING),
               actualMatchingRankedFiles=576-len(changes),differencesFromRanked=changes)
        write(dest/"compatibility.json",result);print(json.dumps(result))

def check(ref,work):
    old,cur=read(ref/"source-bindings.json"),read(work/"source-bindings.json")
    def inventory(x):return {r["id"]:(r.get("sourceSha"),r["sourceSdk"],{f["path"]:(f["sha256"],f["bytes"]) for f in r["files"]}) for r in x}
    assert inventory(old)==inventory(cur) and sum(len(r["files"]) for r in cur)==576
    for stage,folder,n in (("summary","measure",414),("core-summary","core-measure",126)):
        summaries=[read(root/(stage+".json")) for root in (ref,work)]
        runs=lambda s:{(r["case"],r["run"],r["cohort"]):(r["logicalCaseId"],r["configurationSignature"],r["requests"],r["externalWarmups"]) for r in s["runs"]}
        assert runs(summaries[0])==runs(summaries[1]) and len(runs(summaries[0]))==n
        fields=("caseId","case","logicalCaseId","run","cohort","requests","warmups")
        seq=[[tuple(r[k] for k in fields) for r in read(root/folder/"manifest.json")] for root in (ref,work)]
        assert len(seq[0])==n and seq[0]==seq[1] and all(s["collectionValidated"] and s["allWorkloadsPassed"] and s["bindings"]["cpuPlacement"]==MASK for s in summaries)
    q=read(work/"qualification-state.json");assert (q["baselineRevision"],q["candidateRevision"],q["architecture"])==(BASE,PR,"Arm64")
    assert all(f["financialInvariantsPassed"] and f["recordedSpendConservationPassed"] for f in q["financial"])
    checks=read(work/"published-input-integrity.json");assert checks["passed"] and checks["expectedFiles"]==checks["actualFiles"]==576
    clean=read(work/"cleanup.json");assert clean["outsideContainerInventoryUnchanged"] and not(clean["failure"] or clean["cleanupFailures"] or clean["evidenceFailures"])
    print("Verified 540 exact prior histories and hardware placement, 576 current publications, closed accounting and cleanup.")

if __name__=="__main__":
    if sys.argv[1]=="restore":restore(*map(Path,sys.argv[2:]))
    else:assert sys.argv[1]=="check";check(*map(Path,sys.argv[2:]))
