"""Restore the original native binary publication, verify the two placements, and retain absolute rates."""
from hashlib import file_digest
from copy import deepcopy
from hashlib import sha256
from itertools import permutations
import json
from pathlib import Path, PurePosixPath
from statistics import median
import sys
from zipfile import ZipFile

BASE="96ffd94da1286becc60404858c948824235bea93"
ARCHIVE="266d671aff6a9a77eda73f7a3ec701277e6eedf203a1635e2f96cffea5c2a74c"
DONOR=15291504070
PR="10d9190d52d764a547841c696e4daa8edaca4b61"
FROZEN="48e0b51a8506da93a8614cdfb6e3ff277722f5ac9c546f341742ebf39f08ef62"
ARMS=("fixed","legacy","candidate")


def read(p):
    return json.loads(p.read_bytes())


def norm(rows):
    result={}
    for r in rows:
        a=r["id"]
        assert a not in result and a in (*ARMS,"fixed-tools")
        if a in ARMS:
            assert r["sourceSha"]==BASE and r["sourceSdk"]=="11.0.100"
            assert r["sourceTree"]=="3a8dbe053717124b04e199478f3826ed7ac8d798"
        else:
            assert r["sourceSdk"]=="10.0.404"
        fs={v["path"] if a=="fixed-tools" else v["path"][len(a):]:(v["bytes"],v["sha256"]) for v in r["files"]}
        assert len(fs)==len(r["files"])==(39 if a=="fixed-tools" else 179)
        result[a]=fs
    assert set(result)=={*ARMS,"fixed-tools"} and result["fixed"]==result["legacy"]==result["candidate"]
    return result


def publications(first,second):
    assert norm(read(first/"source-bindings.json"))==norm(read(second/"source-bindings.json"))


def crossover(first, second):
    publications(first, second)
    a,b=[read(p.parent/"placement-evidence.json") for p in (first,second)]
    assert (a["block"],b["block"])==("swapped","stock")
    assert a["placement"]["topology"]==b["placement"]["topology"]
    assert a["placement"]["gateway"]==b["placement"]["fixture"] and b["placement"]["gateway"]==a["placement"]["fixture"]
    samples=lambda block:[r["scheduling"] for s in block["stages"].values() for r in s["rawSamples"]]
    assert {v["boot"] for v in samples(a)}=={v["boot"] for v in samples(b)} and len({v["boot"] for v in samples(a)})==1
    assert max(v["end"] for v in samples(a))<min(v["begin"] for v in samples(b))


def restore(archive,dest):
    with archive.open("rb") as fp:
        assert file_digest(fp,"sha256").hexdigest()==ARCHIVE
    dest.mkdir(parents=True)
    with ZipFile(archive) as z:
        def blob(key):
            return z.read("phase3-gateway/"+key)
        frozen=json.loads(z.read("phase3-input-integrity.json"))
        assert frozen["passed"] and frozen["checkedFiles"]==21 and frozen["manifestSha256"]==FROZEN
        (dest/"phase3-input-integrity.json").write_bytes(z.read("phase3-input-integrity.json"))
        original=json.loads(blob("source-bindings.json"))
        donor={a["id"]:a for a in original}
        assert set(donor)=={*ARMS,"fixed-tools"} and donor["candidate"]["sourceSha"]==PR
        assert donor["fixed"]["sourceSha"]==donor["legacy"]["sourceSha"]==BASE
        copies=[]
        for role in ARMS:
            copy=deepcopy(donor["fixed"])
            copy["id"]=role
            for f in copy["files"]:
                assert f["path"].startswith(("fixed-gateway/","fixed-migrator/"))
                f["path"]=role+f["path"][5:]
            copies.append(copy)
        assert copies[0]==donor["fixed"] and copies[1]==donor["legacy"]
        for original_arm in original:
            for f in original_arm["files"]:
                data=blob("work/"+f["path"])
                assert len(data)==f["bytes"] and sha256(data).hexdigest()==f["sha256"]
        bindings=copies+[donor["fixed-tools"]]
        (dest/"source-bindings.json").write_text(json.dumps(bindings))
        (dest/"input-provenance.json").write_text(json.dumps({"artifact":DONOR,"sha256":ARCHIVE,
            "original":original,"diagnosticClonedFrom":"fixed","registeredOrder":"swapped,stock"}))
        norm(bindings)
        for rel in ("measure/manifest.json","core-measure/manifest.json","summary.json","core-summary.json","configuration.json","core-configuration.json"):
            target=dest/rel;target.parent.mkdir(parents=True,exist_ok=True);target.write_bytes(blob(rel))
        for arm in bindings:
            if arm["id"] not in ("fixed","fixed-tools"):
                continue
            for f in arm["files"]:
                rel=PurePosixPath(f["path"])
                assert not rel.is_absolute() and ".." not in rel.parts and rel.parts[0] in {"fixed-gateway","fixed-migrator","client","provider","drain","seed","observer"}
                p=dest/"work"/rel;p.parent.mkdir(parents=True,exist_ok=True);p.write_bytes(blob("work/"+rel.as_posix()))
                with p.open("rb") as fp:
                    assert file_digest(fp,"sha256").hexdigest()==f["sha256"] and p.stat().st_size==f["bytes"]


def cpus(text):
    nums=set()
    for v in text.strip().split(","):
        a,*last=v.split("-")
        nums.update(range(int(a),int(last[0])+1) if last else [int(a)])
    return nums


def block(root,retained,kind):
    publications(retained,root)
    assert read(root.parent/"phase3-input-integrity.json")==read(retained/"phase3-input-integrity.json")
    q=read(root/"qualification-state.json")
    assert q["sameRevisionControl"] and q["baselineRevision"]==q["candidateRevision"]==BASE and q["architecture"]=="X64" and q["profile"]=="main"
    assert len(q["financial"])==3 and all(f["financialInvariantsPassed"] and f["recordedSpendConservationPassed"] for f in q["financial"])
    assert read(root/"published-input-integrity.json")["passed"]
    cleanup=read(root/"cleanup.json")
    assert not cleanup["failure"] and not cleanup["evidenceFailures"] and not cleanup["cleanupFailures"] and cleanup["outsideContainerInventoryUnchanged"]
    config=read(root/"configuration.json")
    placement=config["cpuPlacement"]
    assert placement["mixedBlock"]==kind and kind in ("swapped","stock")
    gs=list(map(cpus,placement["siblingGroups"]))
    assert len(gs)==2 and all(len(g)==2 for g in gs) and not (gs[0]&gs[1])
    assert gs==list(map(cpus,(placement["stockGateway"],placement["stockFixture"])))
    gateway,fixture,client=map(cpus,(placement["gateway"],placement["fixture"],placement["client"]))
    assert [gateway,fixture]==(gs[::-1] if kind=="swapped" else gs) and client==fixture
    topo=placement["topology"]
    assert {v["cpu"] for v in topo}==gs[0]|gs[1] and len(topo)==4
    assert all(cpus(v["siblings"])==next(g for g in gs if v["cpu"] in g) for v in topo)
    assert all(len({(v["physicalPackageId"],v["coreId"]) for v in topo if v["cpu"] in g})==1 for g in gs)
    assert len({(v["physicalPackageId"],v["coreId"]) for v in topo})==2
    cont=read(root/"mixed-container-placement.json")
    assert len(cont)==2 and all(cpus(v["configured"])==cpus(v["effective"])==fixture for v in cont)
    assert {c["role"] for c in cont}=={"postgres","redis"}
    from slot_evidence import validate
    result={}
    totals=[0,0]
    for stage,pre,n in (("primary","",23),("expanded","core-",7)):
        folder=root/(pre+"measure")
        conf=read(root/(pre+"configuration.json"))
        assert conf["cpuPlacement"]==placement and not conf.get("diagnosticBudgets")
        for sub in ([root/"prepare",folder] if not pre else [folder]):
            bb=read(sub/"bindings.json")
            assert cpus(bb["observedDriverCpus"])==fixture
        summary=read(root/(pre+"summary.json"))
        manifest=read(folder/"manifest.json")
        prior=read(retained/(pre+"measure")/"manifest.json")
        signature=lambda rs:[(x["cohort"],x["run"],x["case"],x["logicalCaseId"],x["requests"],x["warmups"]) for x in rs]
        assert signature(manifest)==signature(prior) and len(manifest)==len(summary["runs"])==18*n
        assert summary["allWorkloadsPassed"] and summary["collectionValidated"]
        by_id={r["caseId"]:r for r in summary["runs"]}
        before=read(retained/(pre+"summary.json"))
        configuration=lambda rs:{(r["cohort"],r["run"],r["case"]):(r["configurationSignature"],r["requests"],r["externalWarmups"]) for r in rs}
        assert configuration(summary["runs"])==configuration(before["runs"])
        expected={a+"->"+b for a,b in permutations(ARMS,2)}
        gates={}; absolute={}; samples=[]
        for c in summary["comparisons"]:
            name=c["baseline"]+"->"+c["candidate"]
            rows=gates.setdefault(c["case"],{})
            assert name not in rows and c["metrics"]["serverWindowCpuMillisecondsPerValidated"]["pairs"]==6
            rows[name]={k:round(100*(v["medianPairedRatio"]-1),4) for k,v in c["metrics"].items() if v["status"]=="outside-working-threshold"}
        assert len(gates)==n and all(set(s)==expected for s in gates.values())
        for m in manifest:
            r=by_id[m["caseId"]]; stem=folder/r["caseId"]
            assert r["requests"]==r["validated"]==m["requests"] and not r["failures"]
            masks=read(folder/(m["providerInstanceId"]+"-cpu-affinity.json"))
            assert cpus(masks["gateway"])==gateway and cpus(masks["provider"])==fixture
            for suffix in (["-warm",""] if m["warmups"] else [""]):
                mask_file=Path(str(stem)+suffix+"-client-cpus.txt")
                assert cpus(mask_file.read_text())==client
                usage=Path(str(stem)+suffix+"-client-rusage.txt").read_text().split()
                assert len(usage)==3 and float(usage[2])>0
                if suffix:
                    totals[0]+=1
            totals[1]+=1
            t=read(Path(str(stem)+"-role-cpu.json"))
            scheduling=validate(t,m,stem,gateway,fixture,cont,cpus)
            a,b=t["start"],t["end"]
            elapsed=(b["ticks"]-a["ticks"])/t["frequency"]
            assert elapsed>0 and b["providerCpuMs"]>=a["providerCpuMs"]
            def busy(mask):
                vals=[]
                for cpu in sorted(mask):
                    dt=[y-x for x,y in zip(a["cpus"][str(cpu)],b["cpus"][str(cpu)])]
                    assert len(dt)==8 and min(dt[:4]+dt[5:])>=0 and sum(dt)>0
                    if dt[4]<0:  # Linux permits iowait to decrease on a vCPU; report that sample as unavailable.
                        return None
                    vals.append((sum(dt)-dt[3]-dt[4])/sum(dt))
                return sum(vals)
            d=read(Path(str(stem)+".stdout.log"))
            rows=d["measured"]["requests"]; hz=d["stopwatchFrequency"]
            assert len(rows)==r["validated"] and all(v["validated"] and v["id"]==v["provider"]["id"] for v in rows)
            first=min(v["provider"]["requestAcceptedTicks"] for v in rows)
            last=max(v["provider"]["handlerEndTicks"] for v in rows)
            assert 0<first<last
            gateway_rate=r["metrics"]["validatedRatePerSecond"]
            assert abs(gateway_rate-1000*len(rows)/d["measured"]["elapsedMilliseconds"])<.00001
            sample={"gatewayValidatedPerSecond":gateway_rate,"providerRequestsPerActiveSecond":len(rows)*hz/(last-first),
                "gatewayCpuMsPerValidated":r["metrics"]["serverWindowCpuMillisecondsPerValidated"],
                "providerCpuMsPerValidated":(b["providerCpuMs"]-a["providerCpuMs"])/len(rows),
                "clientProcessCpuCores":(float(usage[0])+float(usage[1]))/float(usage[2]),
                "clientCpuSetBusyCores":busy(client),"fixtureCpuSetBusyCores":busy(fixture),"gatewayCpuSetBusyCores":busy(gateway)}
            samples.append({"cohort":r["cohort"],"history":r["run"],"case":r["case"],"scheduling":scheduling,**sample})
            for key,val in sample.items():
                vs=absolute.setdefault(r["case"],{}).setdefault(key,[])
                if val is not None: vs.append(val)
        abs_medians={case:{k:median(values) if values else None for k,values in body.items()} for case,body in absolute.items()}
        result[stage]={"absoluteMedians":abs_medians,"rawSamples":samples,"sixDirectionBudgetMisses":gates,
             "validated":sum(r["validated"] for r in summary["runs"]),"windows":len(manifest)}
    assert totals[1]==540 and sum(v["validated"] for v in result.values())==198360
    res={"block":kind,"sourceForAllArms":BASE,"publicationFiles":576,"warmClientMasks":totals[0],"measuredClientMasks":totals[1],
         "financialInvariantsPassed":True,"placement":placement,"stages":result}
    (root.parent/"placement-evidence.json").write_text(json.dumps(res,indent=2)+"\n")
    print(kind,totals,placement,{k:[c for c,arms in v["sixDirectionBudgetMisses"].items() if any(arms.values())] for k,v in result.items()})


if __name__=="__main__":
    mode,*args=sys.argv[1:]
    if mode=="restore":restore(*map(Path,args))
    elif mode=="publications":publications(*map(Path,args))
    elif mode=="crossover":crossover(*map(Path,args))
    elif mode=="block":block(Path(args[0]),Path(args[1]),args[2])
    else:raise ValueError(mode)
