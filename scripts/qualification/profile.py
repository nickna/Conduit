"""Sample an owned live Gateway on Linux. The caller brackets its observer window with .ready/.stop."""
import argparse
from collections import Counter
import hashlib
import json
import os
from pathlib import Path
import re
import select
import shutil
import signal
import stat
import struct
import subprocess
import tempfile
import time

PERIOD = round(1_000_000_000 / 199)
HEADER = re.compile(r"^\s*(?P<comm>.*?)\s+(?P<pid>\d+)\s*/\s*(?P<tid>\d+)\s+\[(?P<cpu>\d+)\]\s+"
                    r"(?P<sec>\d+)\.(?P<frac>\d{9}):\s+(?P<period>\d+)\s+cpu-clock(?::[a-zA-Z]+)?:\s*(?P<tail>.*)$")
FRAME = re.compile(r"^\s*(?:0x)?([0-9a-fA-F]+)\s+(.+?)\s*$")
FIELDS = "comm,pid,tid,cpu,time,period,event,ip,sym,dso"
MAP_ENTRY = re.compile(rb"\s*(?:0x)?([0-9a-f]+)\s+(?:0x)?([0-9a-f]+)\s+(\S.*)", re.IGNORECASE)


def require(value, message):
    if not value:
        raise RuntimeError(message)


def framespec(text):
    m = FRAME.fullmatch(text)
    require(m, f"Unrecognized perf stack frame: {text[:150]}")
    sym = m[2]
    dso = ""
    if sym.endswith(")") and " (" in sym:
        # Managed symbols can contain signatures and mapped DSOs may end in " (deleted)".
        end = -len(" (deleted))") if sym.endswith(" (deleted))") else -1
        split = sym.rfind(" (", 0, len(sym) + end)
        if split >= 0:
            dso, sym = sym[split + 2:-1], sym[:split]
    return {"ip": int(m[1], 16), "symbol": sym, "dso": dso}


def samples(text):
    """Yield each sample with its actual nanosecond period and leaf-first call chain."""
    current = None
    for line in text.splitlines():
        if not line.strip() or line.lstrip().startswith("#"):
            continue
        m = HEADER.fullmatch(line)
        if m:
            if current is not None:
                yield current
            current = {"pid":int(m["pid"]), "tid":int(m["tid"]), "cpu":int(m["cpu"]), "comm":m["comm"].strip(),
                       "stampNs":int(m["sec"]) * 10**9 + int(m["frac"]), "periodNs":int(m["period"]), "frames":[]}
            if m["tail"].strip():
                current["frames"].append(framespec(m["tail"]))
        else:
            require(current is not None, f"Expected perf sample header: {line[:130]}")
            current["frames"].append(framespec(line))
    if current is not None:
        yield current


def raw_records(path):
    """Verify the actual ABI attributes and count sample and loss records in a regular PERF file."""
    with path.open("rb") as f:
        magic, header, stride, offset, size, dataoff, datasize = struct.unpack("<8s6Q", f.read(56))
        require(magic == b"PERFILE2" and header >= 72 and stride >= 112 and size > 0 and size % stride == 0,
                "Unsupported perf.data header")
        require(dataoff + datasize <= path.stat().st_size and 0 < datasize, "Truncated or empty perf records")
        f.seek(offset)
        matched = []
        for _ in range(size // stride):
            a = f.read(stride)
            typ, attrbytes, config, period, sampletypes, _, flags = struct.unpack_from("<II5Q", a)
            if typ == 1 and config == 0:  # PERF_TYPE_SOFTWARE / PERF_COUNT_SW_CPU_CLOCK
                required = sum(1 << b for b in (0, 1, 2, 5, 7, 8))  # IP TID TIME CALLCHAIN CPU PERIOD
                clockid, = struct.unpack_from("<i", a, 92)
                require(attrbytes >= 96 and period == PERIOD and sampletypes & required == required,
                        "Wrong event period or missing sample fields")
                require(flags & (1<<25) and clockid == time.CLOCK_MONOTONIC and not flags & ((1<<4)|(1<<5)|(1<<10)),
                        "Wrong event clock or an excluded execution mode")
                matched.append({"type":typ,"config":config,"periodNs":period,"sampleType":sampletypes,"clockid":clockid,
                                "inherit":bool(flags & 2)})
        require(len(matched) == 1 and matched[0]["inherit"], "Expected one inheriting task-attached CPU clock")
        f.seek(dataoff)
        counts = Counter()
        end = dataoff + datasize
        while f.tell() < end:
            pos = f.tell()
            typ, _, eventsize = struct.unpack("<IHH", f.read(8))
            require(8 <= eventsize <= end - pos, "Damaged perf event size")
            counts[typ] += 1
            if typ == 2:  # PERF_RECORD_LOST: id and count
                require(eventsize >= 24, "Truncated lost-event record")
                _, lost = struct.unpack("<QQ", f.read(16))
                counts["lost"] += lost
            if typ == 13:  # PERF_RECORD_LOST_SAMPLES
                require(eventsize >= 16, "Truncated lost-samples record")
                counts["lostSamples"] += struct.unpack("<Q", f.read(8))[0]
            f.seek(pos+eventsize)
        return matched[0], {"samples":counts[9],"lostEvents":counts["lost"],"lostSamples":counts["lostSamples"],
                            "lostRecords":counts[2]+counts[13],"throttle":counts[5],"unthrottle":counts[6]}


def identity(pid, assembly):
    proc = Path("/proc") / str(pid)
    require(proc.stat().st_uid == os.getuid(), "Gateway PID must be owned by the invoking user")
    statline = (proc/"stat").read_text()
    birth = int(statline[statline.rindex(")")+2:].split()[19])
    require((proc/"exe").resolve().name == "dotnet", "Target is not the dotnet host")
    argv=(proc/"cmdline").read_bytes().split(b"\0")
    require(len(argv) >= 2 and Path(os.fsdecode(argv[1])).name == assembly, "Unexpected owned target assembly")
    return birth


def save_json(path, data):
    temp = path.with_name(path.name+".partial")
    with temp.open("x", encoding="utf-8") as f:
        json.dump(data, f, indent=2)
        f.write("\n")
    temp.replace(path)


def sudo_safe(executable):
    path = Path(executable).resolve(strict=True)
    for part in (path, *path.parents):
        st = part.stat()
        require(st.st_uid == 0 and not st.st_mode & 0o022, "Privileged perf must be a root-owned distro executable")


def checked_map(pid, prefix, kind):
    path=Path("/tmp") / f"{kind}-{pid}.map"
    st=path.lstat()
    require(stat.S_ISREG(st.st_mode) and st.st_uid == os.getuid(), "Unexpected managed map owner/type")
    dest=Path(str(prefix)+(".perf.map" if kind=="perf" else ".perfinfo.map"))
    # Preserve the exact extent at stop, even if validation subsequently fails.
    with path.open("rb") as f:
        size=os.fstat(f.fileno()).st_size
        data=f.read(size)
    with dest.open("xb") as f:
        f.write(data)
    require(len(data)==size and b"\n" in data, "Empty or incomplete managed map")
    if kind=="perf":
        complete=data[:data.rfind(b"\n")+1]
        require(any(MAP_ENTRY.fullmatch(row) for row in complete.splitlines()), "Invalid managed perf map entries")
    return dest


class RecorderExited(RuntimeError):
    pass


def control(pid, ctl, ack, command, log, log_offset, timeout=12):
    request=time.monotonic_ns()
    os.write(ctl, command.encode("ascii")+b"\n")
    reply=b""
    until=time.monotonic()+timeout
    while time.monotonic()<until:
        if select.select([ack], [], [], .05)[0]:
            reply+=os.read(ack,128)
            if b"\n" in reply or b"\0" in reply:
                require(reply.strip(b"\0\n\r ") == b"ack", "Unexpected perf control acknowledgement")
                return request,time.monotonic_ns()
        if pid.poll() is not None:
            reason=log.read_bytes()[log_offset:].decode(errors="replace").strip()
            raise RecorderExited(f"perf exited ({pid.returncode}) awaiting {command}: {reason[-1000:] or '(no output from this attempt)'}")
    raise RuntimeError("Timed out awaiting perf "+command+" acknowledgement")


def collect(args, prefix, suffix, tmp, log_path, log):
    pid = args.pid
    birth = identity(pid,args.expected_assembly)
    perf = shutil.which("perf")
    require(perf,"Missing Linux perf")
    perf = str(Path(perf).resolve(strict=True))
    version=subprocess.check_output([perf,"--version"], text=True,timeout=10).strip()
    map_file = Path(f"/tmp/perf-{pid}.map")
    require(map_file.is_file() and map_file.stat().st_size > 0, "Enable DOTNET_PerfMapEnabled=3 on the Gateway before profiling")
    # Every attempt ends before .ready. Once the measured window is released it may never be retried.
    attempts=[]
    modes=[False,True,True,True] if args.sudo_perf else [False]
    for attempt,elevated in enumerate(modes):
        require(identity(pid,args.expected_assembly) == birth, "Gateway PID changed before attach")
        ctlname=tmp/("ctl-"+str(attempt)); ackname=tmp/("ack-"+str(attempt))
        os.mkfifo(ctlname,0o600);os.mkfifo(ackname,0o600)
        ctl=os.open(ctlname,os.O_RDWR|os.O_NONBLOCK)
        ack=os.open(ackname,os.O_RDWR|os.O_NONBLOCK)
        raw=tmp/("data-"+str(attempt))
        raw.touch(mode=0o600,exist_ok=False)  # Keep ownership for unprivileged decoding even when perf needs CAP_PERFMON.
        rec=[perf,"record","--pid",str(pid),"-e","cpu-clock:uk","-c",str(PERIOD),"-P","-T","--sample-cpu",
             "--clockid","mono","--call-graph","fp","--delay=-1",f"--control=fifo:{ctlname},{ackname}","-o",str(raw)]
        if elevated:
            sudo_safe(perf)
            sudo="/usr/bin/sudo"
            sudo_safe(sudo)
            rec=[sudo,"-n","--",*rec]
        proc=None
        try:
            print(f"Attach attempt {attempt+1} "+("via scoped sudo" if elevated else "as current user"),file=log,flush=True)
            offset=log.tell()
            proc=subprocess.Popen(rec,stdin=subprocess.DEVNULL,stdout=log,stderr=log,env={**os.environ,"LC_ALL":"C"})
            try:
                enable,enabled=control(proc,ctl,ack,"enable",log_path,offset)
            except RecorderExited as err:
                output=log_path.read_bytes()[offset:].strip()
                reasons=output.lower()
                failure={"attempt":attempt+1,"sudoPerf":elevated,"exitCode":proc.returncode,"output":output[-1000:].decode(errors="replace")}
                attempts.append(failure)
                print(str(err),file=log,flush=True)
                if not elevated and args.sudo_perf and any(s in reasons for s in (b"permission",b"not permitted",b"perf_event_paranoid",b"access is limited")):
                    continue
                # perf 7.0.14 on hosted ARM64 occasionally exited 255 without output before enable.
                # A disappearing thread can also be reported while attaching to a still-live process.
                if elevated and proc.returncode==255 and attempt+1<len(modes) and (not output or b"no such process" in reasons):
                    require(identity(pid,args.expected_assembly)==birth,"Gateway PID changed after failed attach")
                    time.sleep(.1*attempt)
                    continue
                raise
            ready={"pid":pid,"processStartTicks":birth,"recorderProcessId":proc.pid,"enableRequestedNs":enable,"enableAckNs":enabled,
                   "event":"cpu-clock:uk","clock":"CLOCK_MONOTONIC","periodNs":PERIOD,"sudoPerf":elevated,
                   "attachAttempt":attempt+1,"failedPreWindowAttempts":attempts}
            save_json(suffix(".ready"),ready)
            limit=time.monotonic()+args.timeout
            while not suffix(".stop").exists():
                require(proc.poll() is None and time.monotonic()<limit,"Recorder stopped before release or exceeded deadline")
                require(identity(pid,args.expected_assembly)==birth,"Gateway changed before observer completed")
                time.sleep(.05)
            disable,disabled=control(proc,ctl,ack,"disable",log_path,offset)
            os.write(ctl,b"stop\n")
            require(proc.wait(timeout=35)==0,"perf recording failed while finalizing")
            require(identity(pid,args.expected_assembly)==birth,"Gateway changed before map capture")
            raw.replace(suffix(".perf.data"))
            mapped=checked_map(pid,prefix,"perf")
            files=[suffix(".perf.data"),mapped]
            optional_map=Path(f"/tmp/perfinfo-{pid}.map")
            if optional_map.is_file() and optional_map.stat().st_size > 0:
                files.append(checked_map(pid,prefix,"perfinfo"))
            break
        finally:
            if proc is not None and proc.poll() is None:
                os.write(ctl,b"stop\n")
                try:proc.wait(timeout=8)
                except subprocess.TimeoutExpired:
                    proc.terminate()
                    try:proc.wait(timeout=5)
                    except subprocess.TimeoutExpired:proc.kill();proc.wait(timeout=5)
            os.close(ctl);os.close(ack)
    attr,raw_count=raw_records(suffix(".perf.data"))
    require(raw_count["samples"]>0 and not any(v for k,v in raw_count.items() if k!="samples"),f"Missing, lost or throttled samples: {raw_count}")
    decoded=suffix(".perf-script.txt")
    with decoded.open("x",encoding="utf-8") as output:
        subprocess.run([perf,"script","--ns","--no-inline","-F",FIELDS,"-i",str(suffix(".perf.data"))],stdout=output,stderr=log,
                       stdin=subprocess.DEVNULL,timeout=90,check=True,env={**os.environ,"LC_ALL":"C"})
    count=period_sum=stacks=empty=0
    tids=set();cpus=set();periods=Counter()
    for row in samples(decoded.read_text(errors="replace")):
        require(row["pid"]==pid and enable<=row["stampNs"]<=disabled and row["periodNs"]>0,"Foreign PID, time or period in sampled records")
        count+=1;period_sum+=row["periodNs"];periods[row["periodNs"]]+=1
        stacks+=len(row["frames"])>1;empty+=not row["frames"]
        tids.add(row["tid"]);cpus.add(row["cpu"])
    require(count==raw_count["samples"] and stacks>0 and empty==0, f"Decoded/recorded samples or call chains differ: {count}/{raw_count}, stacks={stacks}, empty={empty}")
    log.flush()
    files.extend([decoded, log_path])
    digests={p.name:hashlib.sha256(p.read_bytes()).hexdigest() for p in files}
    return {**ready,"disableRequestedNs":disable,"disableAckNs":disabled,"perf":perf,"perfVersion":version,"command":rec,
            "actualEvent":attr,"rawRecords":raw_count,"decodedSamples":count,"sampledPeriodNs":period_sum,"periodHistogram":dict(periods),
            "samplesWithCallers":stacks,"tids":sorted(tids),"cpus":sorted(cpus),"artifactSha256":digests}


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    sub=parser.add_subparsers(dest="mode",required=True)
    rec=sub.add_parser("record")
    rec.add_argument("pid",type=int);rec.add_argument("prefix",type=Path)
    rec.add_argument("--sudo-perf",action="store_true",help="Retry only an access-denied attach with sudo -n perf record -p")
    rec.add_argument("--expected-assembly",default="ConduitLLM.Gateway.dll")
    rec.add_argument("--timeout",type=int,default=180,help="Maximum wait (seconds) after ready for the measurement stop marker")
    args=parser.parse_args()
    require(os.name=="posix" and Path("/proc/self/stat").exists(),"Native Linux required")
    require(args.pid>1 and args.prefix.is_absolute() and 5<=args.timeout<=900 and Path(args.expected_assembly).name==args.expected_assembly,
            "Invalid target, capture prefix or timeout")
    prefix=args.prefix
    suffix=lambda ext:Path(str(prefix)+ext)
    require(not any(suffix(s).exists() for s in (".ready",".stop",".perf.data",".perf.map",".perfinfo.map",".perf-meta.json",".perf.log",".perf-script.txt")),
            "Use a fresh output prefix")
    os.umask(0o077)
    def interrupt(sig,frame):
        raise KeyboardInterrupt(f"Stopping owned recorder on signal {sig}")
    signal.signal(signal.SIGTERM,interrupt)
    with tempfile.TemporaryDirectory(prefix=".perf-capture-",dir=prefix.parent) as dirname, suffix(".perf.log").open("x",encoding="utf-8") as log:
        result=collect(args,prefix,suffix,Path(dirname),suffix(".perf.log"),log)
        save_json(suffix(".perf-meta.json"),result)

if __name__=="__main__":
    main()
