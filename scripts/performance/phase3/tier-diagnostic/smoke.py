"""Prove named JIT attribution and the independently observed managed caller on the actual host."""
import json
import os
from pathlib import Path
import runpy
import subprocess
import sys
import time

work, probe=map(lambda p:Path(p).resolve(),sys.argv[1:3])
folder=Path(__file__).resolve().parent
work.mkdir()
(work/"global.json").write_text('{"sdk":{"version":"11.0.100","rollForward":"disable"}}')
(work/"Smoke.csproj").write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net11.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup></Project>')
body="""using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
File.WriteAllText("initialized", "");
var timer = Stopwatch.StartNew();
while (!File.Exists("begin") && timer.Elapsed.TotalSeconds < 75) Thread.Sleep(10);
if (!File.Exists("begin")) throw new TimeoutException();
JitSmoke.ForceNamedCompilerWork();
File.WriteAllText("computed", "");
while (!File.Exists("finish") && timer.Elapsed.TotalSeconds < 200) Thread.Sleep(10);
if (!File.Exists("finish")) throw new TimeoutException();
static class JitSmoke {
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
    public static void ForceNamedCompilerWork() {
        var methods = typeof(SmokeTargets).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
        foreach (var method in methods) RuntimeHelpers.PrepareMethod(method.MethodHandle);
        GC.KeepAlive(methods);
    }
}
static class SmokeTargets {
"""
def method(i):
    # Register many distinct static methods in Smoke.dll, called by one deliberately identifiable method.
    return f"public static int CompileTarget{i}(int x) {{ for(int j=0;j<16;j++) x=unchecked((x + j + {i}) * 31 + (x >>> 7)); return x; }}"
(work/"Program.cs").write_text(body+"\n".join(method(i) for i in range(5000))+"\n}\n")
subprocess.run(["dotnet","build","Smoke.csproj","-c","Release","--nologo"],cwd=work,check=True)
assembly=work/"bin/Release/net11.0/Smoke.dll"
target=subprocess.Popen(["dotnet",str(assembly)],cwd=work,env=dict(os.environ,DOTNET_PerfMapEnabled="3"))
methods=proc=None
stem=work/"known"
m=str(stem)+"-tier-methods"
p=str(stem)+"-tier-oncpu"
def wait(path, ctl, seconds):
    deadline=time.monotonic()+seconds
    while not Path(path).is_file():
        if ctl.poll() is not None or time.monotonic()>deadline:raise RuntimeError(f"Timed out waiting for {path}; exit={ctl.poll()}")
        time.sleep(.025)
try:
    wait(work/"initialized",target,25)
    proc=subprocess.Popen([sys.executable,str(folder/"profile.py"),"record",str(target.pid),p,"--sudo-perf","--expected-assembly","Smoke.dll"],cwd=work)
    methods=subprocess.Popen(["dotnet",probe,"capture",str(target.pid),m+".nettrace",m+".ready",m+".stop",m+"-clock.json"],cwd=work)
    wait(p+".ready",proc,50);wait(m+".ready",methods,50)
    (work/"begin").touch()
    wait(work/"computed",target,50)
    Path(p+".stop").touch();Path(m+".stop").touch()
    assert proc.wait(90)==methods.wait(90)==0
    analysis=runpy.run_path(str(folder/"named.py"))
    analysis["save_map"](target.pid,assembly,Path(m+".perf.map"))
    subprocess.run(["dotnet",probe,"decode",m+".nettrace",m+"-clock.json",m+".json"],check=True)
    rows, decoded=analysis["joined"](stem)
    known=[r for r in rows if r[2] and r[3] and "Smoke.dll | SmokeTargets.CompileTarget" in r[3]]
    callers=[r for r in known if any("ForceNamedCompilerWork" in name for name in r[4])]
    receipt={"pid":target.pid,"knownCompiledMethodSamples":len(known),"knownManagedCallerSamples":len(callers),
             "allSamples":len(rows),"clockMaxErrorMs":decoded["maxClockErrorMs"],
             "namedMethodExamples":[r[3] for r in known[:5]],"observedCallerExamples":[r[4] for r in callers[:5]]}
    (work/"smoke-verified.json").write_text(json.dumps(receipt,indent=2)+"\n")
    assert len(known)>=10 and len(callers)>=3, receipt
    (work/"finish").touch()
    assert target.wait(15)==0
finally:
    for child in (methods,proc,target):
        if child is not None and child.poll() is None:
            child.terminate()
            try:child.wait(10)
            except subprocess.TimeoutExpired:child.kill();child.wait(10)
