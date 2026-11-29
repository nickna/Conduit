"""Prove the recorder resolves a managed hot method on this hosted kernel before starting the suite."""
import json
import os
import runpy
import subprocess
import sys
import time
from pathlib import Path

work = Path(sys.argv[1]).resolve()
recorder = Path(sys.argv[2]).resolve()
work.mkdir()
(work/"global.json").write_text('{"sdk":{"version":"11.0.100","rollForward":"disable"}}')
(work/"Smoke.csproj").write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net11.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup></Project>')
(work/"Program.cs").write_text("""
using System.Diagnostics;
using System.Runtime.CompilerServices;
var timer = Stopwatch.StartNew();
while (!File.Exists("begin") && timer.Elapsed.TotalSeconds < 50) Thread.Sleep(10);
if (!File.Exists("begin")) throw new TimeoutException();
File.WriteAllText("computed", CpuSmoke.AccumulateSamples().ToString());
while (!File.Exists("finish") && timer.Elapsed.TotalSeconds < 120) Thread.Sleep(10);
if (!File.Exists("finish")) throw new TimeoutException();
static class CpuSmoke {
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static long AccumulateSamples() {
        var clock = Stopwatch.StartNew();
        long value = 1;
        do {
            for (var i=0; i<10000; i++) value = unchecked(value * 31 + i);
        } while (clock.Elapsed.TotalSeconds < 1.5);
        return value;
    }
}
""")
subprocess.run(["dotnet","build","Smoke.csproj","-c","Release","--nologo"],cwd=work,check=True)
prefix = str(work/"smoke")
env = dict(os.environ,DOTNET_PerfMapEnabled="3")
target = subprocess.Popen(["dotnet",str(work/"bin/Release/net11.0/Smoke.dll")],cwd=work,env=env)
proc = None
def wait_file(path,process,limit):
    deadline = time.monotonic()+limit
    while not path.is_file():
        if process.poll() is not None or time.monotonic() >= deadline:
            raise RuntimeError(f"Failed waiting for {path.name}; process exit {process.poll()}")
        time.sleep(.05)
try:
    wait_file(Path(f"/tmp/perf-{target.pid}.map"),target,15)
    proc = subprocess.Popen([sys.executable,str(recorder),"record",str(target.pid),prefix,"--sudo-perf","--expected-assembly","Smoke.dll"],cwd=work)
    wait_file(Path(prefix+".ready"),proc,45)
    (work/"begin").touch()
    wait_file(work/"computed",target,10)
    Path(prefix+".stop").touch()
    assert proc.wait(90)==0
    parse = runpy.run_path(str(recorder))["samples"]
    resolve = runpy.run_path(str(recorder.with_name("perf-managed.py")))["resolved_samples"]
    rows = list(resolve(Path(prefix+".perf.data"),Path(prefix+".perf.map"),parse(Path(prefix+".perf-script.txt").read_text())))
    named = sum(x["managedLeaf"] is not None and "AccumulateSamples" in x["managedLeaf"]["symbol"] for x in rows)
    assert named >= 10, f"Only {named} on-CPU samples landed in the managed hot method"
    (work/"finish").touch()
    assert target.wait(10)==0
    (work/"smoke-verified.json").write_text(json.dumps({"targetPid":target.pid,"samplesInManagedHotMethod":named,"allSamples":len(rows)})+"\n")
finally:
    for owned in (proc,target):
        if owned is not None and owned.poll() is None:
            owned.terminate()
            owned.wait(10)
