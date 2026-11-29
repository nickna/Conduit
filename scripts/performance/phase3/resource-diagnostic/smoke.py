"""Exercise the live Linux process probe against a deliberate nonidentity role/slot binding."""
import json
import os
from pathlib import Path
import runpy
import shutil
import subprocess
import sys

probe=runpy.run_path(str(Path(__file__).with_name("binding.py")))["examine"]
assembly=Path(sys.argv[1]).resolve(strict=True)
roles=("fixed","legacy","candidate")
defs=[{"id":a,"dotnet":shutil.which("dotnet"),"gateway":str(assembly),"sourceSha":"0"*40,
       "databaseUrl":f"postgresql://local@127.0.0.1:15476/phase2_{a}","redisUrl":f"redis://127.0.0.1:16476/{i}"} for i,a in enumerate(roles)]
cfg={"fixtureResourceMode":"slot","sameRevisionControl":True,"cohorts":defs,"runs":72}
env=dict(os.environ,DATABASE_URL=defs[0]["databaseUrl"],REDIS_URL=defs[0]["redisUrl"],CONDUIT_ENVIRONMENT="phase2-1766-"+roles[0].ljust(16,"-"),
         ConduitLLM__Messaging__Backend="Wolverine")
with subprocess.Popen([defs[0]["dotnet"],str(assembly)],env=env,stdout=subprocess.PIPE,text=True) as p:
    try:
        assert p.stdout.readline().strip()=="READY"
        trial=lambda:probe(cfg,2,1,"candidate","fixed",p.pid,os.getpid(),"2026-01-01T01:00:00+00:00")
        bound=trial();assert bound["role"]=="candidate" and bound["resource"]=="fixed" and bound["gatewayPid"]==p.pid
        defs[0]["redisUrl"]=defs[1]["redisUrl"]
        try: trial()
        except AssertionError:pass
        else:raise AssertionError("Late Redis binding swap was undetected")
        print(json.dumps(bound))
    finally:
        p.terminate()
        p.wait(timeout=10)
