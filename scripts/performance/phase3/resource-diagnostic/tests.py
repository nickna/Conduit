"""Exercise attribution failures and the exact recorded SQL/Redis deltas of the native A/A reference."""
from copy import deepcopy
from hashlib import sha256
from pathlib import Path
import json
import runpy
import sys
from zipfile import ZipFile

HERE=Path(__file__).resolve().parent
e=runpy.run_path(str(HERE/"evidence.py"));stamp=e["utc"];D=e["D"]
ref=e["read"](HERE/"reference.json")
sys.path.insert(0,str(HERE.parents[3]/"scripts/qualification"))
from qualification import ledger_cohort, EvidenceError


def reject(fn,*args):
    try:fn(*args)
    except (AssertionError,KeyError,EvidenceError):return
    raise AssertionError("A false resource, binary, process or financial association was accepted")


def tests(zip_path):
    assert sha256(zip_path.read_bytes()).hexdigest()==ref["sha256"]
    with ZipFile(zip_path) as zipfile:
        read=lambda k:json.loads(zipfile.read("phase3-gateway/"+k))
        cfg=read("configuration.json"); defs=cfg["cohorts"]; manifest=read("measure/manifest.json")
        table={r["id"]:r for r in read("source-bindings.json")}
        accounts={a["id"]:read("accounting/"+a["id"]+"/snapshot.json") for a in defs}
        start={}; prior={}; begin=lambda x:read("measure/"+x["providerInstanceId"]+"-identity.json")["snapshot"]["utc"]
        groups=[manifest[i:i+4] for i in range(0,len(manifest),4)]
        ts=[begin(g[0]) for g in groups]+[min(a["capturedAtUtc"] for a in accounts.values())]
        seen={a["id"]:set() for a in defs}
        for c in defs:
            a=c["id"];exp=read(a+"-financial-expectation.json")
            prior[a]=dict(logCount=0,logCost="0",ledgerDebit="0",spent=exp["seedSpent"],balance=exp["seedBalance"],credits=exp["seedCredits"])
        for seq,g in enumerate(groups):
            m=g[0]; a=m["cohort"]; slot=seq%3+1; rep=seq//3+1; target=ref["originalSchedule"][rep-1]
            assert a==target["arms"][slot-1] and [x["case"] for x in g]==target["cases"]
            c=next(d for d in defs if d["id"]==a); prefix="measure/"+m["providerInstanceId"]
            chosen=accounts[a]; d=read(prefix+"-financial-drain.json")["finalState"]
            ids=[read("measure/"+x["result"])["measured"]["requests"][0]["requestBillingId"] for x in g]
            costs=[D(read(a+"-financial-expectation.json")["chatCost"])]*4; logs=chosen["postgres"]["requests"]
            args=[logs,chosen,ids,costs,stamp(ts[seq]),stamp(ts[seq+1]),prior[a],d,d["database"]]
            owned,total=e["charge"](*args); assert not seen[a].intersection(owned);seen[a].update(owned)
            prior[a]=d
            if seq==0:
                other=next(x for x in defs if x["id"]!=a)
                foreign=accounts[other["id"]]
                bad=args.copy();bad[1]=foreign;reject(e["charge"],*bad)
                bad=args.copy();bad[2]=ids[:-1]+[ids[0]];reject(e["charge"],*bad)
                bad=args.copy();bad[5]=bad[4];reject(e["charge"],*bad)
                bad=args.copy();bad[7]=dict(d,logCost="0");reject(e["charge"],*bad)
                bad=args.copy();bad[8]=foreign["postgres"]["database"];reject(e["charge"],*bad)
                original=[dict(x,resourceId=a,resourceSlot=slot) for x in g]
                assembly=next(f["sha256"] for f in table[a]["files"] if f["path"]==a+"-gateway/ConduitLLM.Gateway.dll")
                b={"role":a,"run":rep,"slot":slot,"mode":"role","resource":a,"sourceSha":c["sourceSha"],"binary":c["gateway"],"binarySha256":assembly,
                   "gatewayPid":m["gatewayProcessId"],"providerPid":m["providerProcessId"],"gatewayStartTicks":1,"gatewayLaunchUtc":ts[seq],
                   "postgresDatabase":d["database"],"redisDatabase":chosen["redis"]["database"],"environment":"phase2-1766-"+a.ljust(16,"-"),
                   "messagingBackend":"Wolverine","runtimeOverrides":[]}
                stop={"cohort":a,"resource":a,"run":rep,"gatewayStoppedUtc":ts[seq+1]}
                binding_args=[b,stop,original,c,c,slot,"role",assembly];e["binding"](*binding_args)
                for k,v in (("role",other["id"]),("resource",other["id"]),("slot",3),("postgresDatabase","phase2_legacy"),("redisDatabase",999),
                            ("environment","foreign"),("sourceSha","0"*40),("gatewayPid",m["providerProcessId"]),("binary",other["gateway"]),
                            ("binarySha256","0"*64),("messagingBackend","InMemory"),("runtimeOverrides",["DOTNET_TieredCompilation"])):
                    reject(e["binding"],dict(b,**{k:v}),*binding_args[1:])
                bad=deepcopy(original);bad[1]["resourceId"]=other["id"];reject(e["binding"],b,stop,bad,*binding_args[3:])
        assert all(len(v)==288 for v in seen.values()) and len(groups)==216
        slots=[(rep["run"],i+1,role,["fixed","legacy","candidate"][i]) for rep in ref["originalSchedule"] for i,role in enumerate(rep["arms"])]
        for rep,slot,role,physical in slots:
            row={"cohort":role,"resourceSlot":slot,"resourceId":physical}
            assert ledger_cohort(row,dict(cfg,fixtureResourceMode="slot"))==physical
            assert ledger_cohort(dict(row,resourceId=role),dict(cfg,fixtureResourceMode="role"))==role
            reject(ledger_cohort,dict(row,resourceId="unbound"),dict(cfg,fixtureResourceMode="slot"))
            reject(ledger_cohort,row,dict(cfg,fixtureResourceMode="slot",sameRevisionControl=False))
            if role!=physical:reject(ledger_cohort,dict(row,resourceId=role),dict(cfg,fixtureResourceMode="slot"))
        for resource in ("fixed","legacy","candidate"):
            sequence=[i for i,v in enumerate(slots) if v[3]==resource]
            assert len(sequence)==72 and all(b-a==3 for a,b in zip(sequence,sequence[1:]))
            assert all(sum(v[2]==role and v[3]==resource for v in slots)==24 for role in ("fixed","legacy","candidate"))
        print("Checked all 864 historical SQL rows and Redis reservations, 216 complete Gateway deltas, slot frequency and negative attribution cases.")


if __name__=="__main__":tests(Path(sys.argv[1]))
