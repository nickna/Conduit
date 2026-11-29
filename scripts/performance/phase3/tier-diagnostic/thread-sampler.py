"""Track CPU on one verified Gateway PID over its four complete request histories."""
import gzip,json,os,select,sys,time
from pathlib import Path


def read_at(fd,name):
    child=os.open(name,os.O_RDONLY|os.O_CLOEXEC|os.O_NOFOLLOW,dir_fd=fd)
    try:return os.read(child,8192)
    finally:os.close(child)


def stat_fields(value):
    right=value.rindex(b")")
    f=value[right+2:].split()
    return value[value.index(b"(")+1:right].decode(),int(f[19]),int(f[11])+int(f[12])


def main():
    pid=int(sys.argv[1]);stem=Path(sys.argv[2]);assembly=Path(sys.argv[3]).resolve(strict=True)
    fixture={int(v) for v in sys.argv[4].split(",")}
    gateway={int(v) for v in sys.argv[5].split(",")}
    mode=sys.argv[6];provider=int(sys.argv[7])
    assert pid>1 and provider>1 and assembly.name=="ConduitLLM.Gateway.dll" and fixture.isdisjoint(gateway)
    assert os.sched_getaffinity(0)==fixture and os.sched_getaffinity(provider)==fixture
    assert mode in ("default","single","named")
    def overrides(who):
        entries=(Path("/proc")/str(who)/"environ").read_bytes().split(b"\0")
        env=dict(x.split(b"=",1) for x in entries if b"=" in x)
        return {k.decode():v.decode() for k,v in env.items() if k.lower().startswith((b"dotnet_tiered",b"complus_tiered",b"dotnet_tc_",b"complus_tc_",b"dotnet_perfmap",b"complus_perfmap",b"dotnet_readytorun",b"complus_readytorun"))}
    expected={"DOTNET_TieredCompilation":"0"} if mode=="single" else {"DOTNET_PerfMapEnabled":"3"} if mode=="named" else {}
    assert overrides(pid)==expected and not overrides(provider) and not overrides(os.getpid())
    assert not any("Tiered" in key for key in json.loads(assembly.with_suffix(".runtimeconfig.json").read_bytes())["runtimeOptions"]["configProperties"])

    assert not any(Path(str(stem)+s).exists() for s in (".ready",".stop",".json.gz"))
    path=Path("/proc")/str(pid)
    pfd=os.pidfd_open(pid)
    poll=select.poll();poll.register(pfd,select.POLLIN)
    dirs=os.O_RDONLY|os.O_DIRECTORY|os.O_NOFOLLOW|os.O_CLOEXEC
    proc=os.open(path,dirs)
    tasks=os.open("task",dirs,dir_fd=proc)
    assert os.fstat(proc).st_uid==os.getuid() and Path(os.readlink("exe",dir_fd=proc)).name=="dotnet"
    assert os.fsencode(str(assembly)) in read_at(proc,"cmdline").split(b"\0")
    assert os.sched_getaffinity(pid)==gateway
    born=stat_fields(read_at(proc,"stat"))[1]
    def sample():
        start=time.monotonic_ns()
        _,birth,ticks=stat_fields(read_at(proc,"stat"))
        assert birth==born and not poll.poll(0)
        threads=[]
        for tid in os.listdir(tasks):
            try: task=os.open(tid,dirs,dir_fd=tasks)
            except (FileNotFoundError,ProcessLookupError):continue
            try:
                name,instance,used=stat_fields(read_at(task,"stat"))
                cpu=int(read_at(task,"schedstat").split()[0])
                # An open task dir binds these files to this thread even when its TID is reused.
                assert stat_fields(read_at(task,"stat"))[1]==instance
                threads.append([int(tid),instance,name,used,cpu])
            except (FileNotFoundError,ProcessLookupError):pass
            finally:os.close(task)
        return [start,time.monotonic_ns(),birth,ticks,threads]
    rows=[sample()]
    Path(str(stem)+".ready").touch(exist_ok=False)
    stop=Path(str(stem)+".stop")
    deadline=time.monotonic()+300
    while not stop.exists():
        assert time.monotonic()<deadline and not poll.poll(0)
        time.sleep(.03)
        rows.append(sample())
    rows.append(sample())
    for fd in (tasks,proc,pfd):os.close(fd)
    with gzip.open(str(stem)+".json.gz","xt",compresslevel=1) as out:
        json.dump({"pid":pid,"birth":born,"assembly":str(assembly),"hz":os.sysconf("SC_CLK_TCK"),"monitorCpus":sorted(fixture),"gatewayCpus":sorted(gateway),"gatewayMode":mode,"gatewayOverrides":expected,"providerPid":provider,
                   "samplerCpuSeconds":time.process_time(),"rows":rows},out,separators=(",",":"))


if __name__=="__main__":main()
