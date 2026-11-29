"""Restore the original native binary publication, verify the two placements, and retain absolute rates."""
from hashlib import file_digest
from itertools import permutations
import json
from pathlib import Path, PurePosixPath
from statistics import median
import sys
from zipfile import ZipFile

BASE="96ffd94da1286becc60404858c948824235bea93"
ARCHIVE="fd4f433639dcf644386d85708c0e03f24e2ab5a92054bae8c0c38e54414de909"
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
        else:
            assert r["sourceSdk"]=="10.0.404"
        fs={v["path"] if a=="fixed-tools" else v["path"][len(a):]:(v["bytes"],v["sha256"]) for v in r["files"]}
        assert len(fs)==len(r["files"])==(39 if a=="fixed-tools" else 179)
        result[a]=fs
    assert set(result)=={*ARMS,"fixed-tools"} and result["fixed"]==result["legacy"]==result["candidate"]
    return result


def publications(first,second):
    assert norm(read(first/"source-bindings.json"))==norm(read(second/"source-bindings.json"))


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
        (dest/"source-bindings.json").write_bytes(blob("source-bindings.json"))
        bindings=read(dest/"source-bindings.json")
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
    assert q["sameRevisionControl"] and q["baselineRevision"]==q["candidateRevision"]==BASE and q["architecture"]=="Arm64" and q["profile"]=="main"
    assert len(q["financial"])==3 and all(f["financialInvariantsPassed"] and f["recordedSpendConservationPassed"] for f in q["financial"])
    assert read(root/"published-input-integrity.json")["passed"]
    cleanup=read(root/"cleanup.json")
    assert not cleanup["failure"] and not cleanup["evidenceFailures"] and not cleanup["cleanupFailures"] and cleanup["outsideContainerInventoryUnchanged"]
    config=read(root/"configuration.json")
    placement=config["cpuPlacement"]
    assert placement["mixedBlock"]==kind and len(placement["siblingGroups"])==4
    assert all(len(cpus(g))==1 for g in placement["siblingGroups"])
    gateway,fixture,client,orig=map(cpus,(placement["gateway"],placement["fixture"],placement["client"],placement["originalFixture"]))
    assert len(gateway)==len(orig)==2 and not (gateway&orig)
    baseline=read(retained/"configuration.json")["cpuPlacement"]
    assert gateway==cpus(baseline["gateway"]) and orig==cpus(baseline["fixture"]) and placement["siblingGroups"]==baseline["siblingGroups"]
    if kind=="split":
        assert len(fixture)==len(client)==1 and not(fixture&client) and fixture|client==orig
    else:
        assert kind=="shared" and fixture==client==orig
    cont=read(root/"mixed-container-placement.json")
    assert len(cont)==2 and all(cpus(v["configured"])==cpus(v["effective"])==fixture for v in cont)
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
            samples.append({"cohort":r["cohort"],"history":r["run"],"case":r["case"],**sample})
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
    elif mode=="block":block(Path(args[0]),Path(args[1]),args[2])
    else:raise ValueError(mode)
