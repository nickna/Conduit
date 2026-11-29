"""Record the owned live Gateway's physical resource and binary after the last measured window."""
from hashlib import sha256
import json
import os
from pathlib import Path
import sys
from urllib.parse import urlsplit


def examine(config, rep, slot, role, resource, pid, provider_pid, begin_utc):
    assert config["fixtureResourceMode"] in ("slot","role") and config["sameRevisionControl"]
    defs=config["cohorts"]; assert [c["id"] for c in defs]==["fixed","legacy","candidate"]
    binary=next(c for c in defs if c["id"]==role)
    expected=defs[slot-1] if config["fixtureResourceMode"]=="slot" else binary
    assert resource==expected["id"] and 1<=slot<=3 and 1<=rep<=config["runs"] and provider_pid!=pid
    proc=Path("/proc")/str(pid)
    assert proc.stat().st_uid==os.getuid() and (proc/"exe").resolve()==Path(binary["dotnet"]).resolve()
    cmd=[os.fsdecode(v) for v in (proc/"cmdline").read_bytes().split(b"\0") if v]
    assert len(cmd)==2 and Path(cmd[1]).resolve(strict=True)==Path(binary["gateway"]).resolve(strict=True)
    env={os.fsdecode(k):os.fsdecode(v) for part in (proc/"environ").read_bytes().split(b"\0") if part for k,v in [part.split(b"=",1)]}
    assert env["DATABASE_URL"]==expected["databaseUrl"] and env["REDIS_URL"]==expected["redisUrl"]
    namespace="phase2-1766-"+resource.ljust(16,"-")
    assert env["CONDUIT_ENVIRONMENT"]==namespace and env["ConduitLLM__Messaging__Backend"]=="Wolverine"
    overrides=[k for k in env if k.upper().startswith(("COMPLUS_","DOTNET_TC_","DOTNET_TIERED","DOTNET_PERFMAP","DOTNET_GC","DOTNET_READYTORUN"))]
    assert not overrides, overrides
    db,redis=(urlsplit(env[n]) for n in ("DATABASE_URL","REDIS_URL"))
    assert db.hostname==redis.hostname=="127.0.0.1" and (db.port,redis.port)==(15476,16476)
    stat=(proc/"stat").read_text().rpartition(")")[2].split()
    hz=os.sysconf("SC_CLK_TCK")
    return {"run":rep,"slot":slot,"role":role,"sourceSha":binary["sourceSha"],"resource":resource,"mode":config["fixtureResourceMode"],
            "gatewayPid":pid,"providerPid":provider_pid,"gatewayStartTicks":int(stat[19]),
            "clockTicksPerSecond":hz,"processUserTicksAfterDrain":int(stat[11]),"processSystemTicksAfterDrain":int(stat[12]),"binary":cmd[1],
            "binarySha256":sha256(Path(cmd[1]).read_bytes()).hexdigest(),"postgresDatabase":db.path.lstrip("/"),
            "redisDatabase":int(redis.path[1:]),"environment":namespace,"messagingBackend":"Wolverine",
            "runtimeOverrides":overrides,"gatewayLaunchUtc":begin_utc}


if __name__=="__main__":
    config,rep,slot,role,resource,pid,provider,begin,output=sys.argv[1:]
    config=json.loads(Path(config).read_bytes())
    result=examine(config,int(rep),int(slot),role,resource,int(pid),int(provider),begin)
    with Path(output).open("x") as f: json.dump(result,f)
