"""Prove native compiler image identification on this hosted kernel before starting the suite."""
import json
import os
import runpy
import subprocess
import sys
import time
from pathlib import Path

work = Path(sys.argv[1]).resolve()
recorder = Path(__file__).with_name("profile.py").resolve()
work.mkdir()
(work/"global.json").write_text('{"sdk":{"version":"11.0.100","rollForward":"disable"}}')
(work/"Smoke.csproj").write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net11.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup></Project>')
(work/"Program.cs").write_text("""
using System.Diagnostics;
using System.Reflection.Emit;
File.WriteAllText("initialized", "");
var timer = Stopwatch.StartNew();
while (!File.Exists("begin") && timer.Elapsed.TotalSeconds < 60) Thread.Sleep(10);
if (!File.Exists("begin")) throw new TimeoutException();
var work = Stopwatch.StartNew();
long value = 0;
do {
    var method = new DynamicMethod("CompilerSmoke", typeof(int), new[] { typeof(int) });
    var body = method.GetILGenerator();
    body.Emit(OpCodes.Ldarg_0);
    for (int step = 0; step < 160; step++) {
        body.Emit(OpCodes.Ldc_I4, step);
        body.Emit(OpCodes.Add);
    }
    body.Emit(OpCodes.Ret);
    var compiled = (Func<int,int>)method.CreateDelegate(typeof(Func<int,int>));
    value += compiled(1);
} while (work.Elapsed.TotalSeconds < 3);
File.WriteAllText("computed", value.ToString());
while (!File.Exists("finish") && timer.Elapsed.TotalSeconds < 150) Thread.Sleep(10);
if (!File.Exists("finish")) throw new TimeoutException();
""")
subprocess.run(["dotnet","build","Smoke.csproj","-c","Release","--nologo"],cwd=work,check=True)
prefix = str(work/"smoke")
env = dict(os.environ,DOTNET_TieredCompilation="0")
target = subprocess.Popen(["dotnet",str(work/"bin/Release/net11.0/Smoke.dll")],cwd=work,env=env)
proc = None
def wait_file(path,process,limit):
    deadline = time.monotonic()+limit
    while not path.is_file():
        if process.poll() is not None or time.monotonic() >= deadline:
            raise RuntimeError(f"Failed waiting for {path.name}; process exit {process.poll()}")
        time.sleep(.05)
try:
    wait_file(work/"initialized",target,15)
    proc = subprocess.Popen([sys.executable,str(recorder),"record",str(target.pid),prefix,"--sudo-perf","--expected-assembly","Smoke.dll"],cwd=work)
    wait_file(Path(prefix+".ready"),proc,45)
    (work/"begin").touch()
    wait_file(work/"computed",target,10)
    Path(prefix+".stop").touch()
    assert proc.wait(90)==0
    parse = runpy.run_path(str(recorder))["samples"]
    rows = list(parse(Path(prefix+".perf-script.txt").read_text()))
    named = sum(any(Path(f["dso"]).name == "libclrjit.so" for f in sample["frames"]) for sample in rows)
    assert named >= 10, f"Only {named} samples have a frame mapped to the known active native compiler"
    (work/"finish").touch()
    assert target.wait(10)==0
    (work/"smoke-verified.json").write_text(json.dumps({"targetPid":target.pid,"samplesWithNativeCompilerFrame":named,"allSamples":len(rows)})+"\n")
finally:
    for owned in (proc,target):
        if owned is not None and owned.poll() is None:
            owned.terminate()
            owned.wait(10)
