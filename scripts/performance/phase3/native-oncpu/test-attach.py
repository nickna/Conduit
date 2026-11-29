"""Exercise pre-window recovery without Linux privileges or a running Gateway."""
from pathlib import Path
import os
import runpy
import sys
import tempfile
from types import SimpleNamespace
from unittest.mock import patch

profiler=Path(__file__).resolve().parents[3]/"qualification/profile.py"
collector=runpy.run_path(str(profiler))["collect"]
scope=collector.__globals__
exited=scope["RecorderExited"]


class ReachedWindow(Exception):
    pass


def replay(failures,expected_exception,expected_calls,changed_on_retry=False,after_ready=False):
    receipt=[]
    launched=[]
    opens=[]
    class Process:
        def __init__(self,ret):
            self.pid=421
            self.returncode=ret
        def poll(self):return self.returncode
        def wait(self,timeout):return 0
    with tempfile.TemporaryDirectory() as work:
        tmp=Path(work)
        log_path=tmp/"perf.log"
        failed=iter(failures)
        class Cmd:
            DEVNULL=-3
            TimeoutExpired=TimeoutError
            @staticmethod
            def check_output(*a,**k):return "perf version 7.0.14"
            @staticmethod
            def Popen(command,stdout,**k):
                launched.append(command)
                step=next(failed,(None,""))
                if step[1]:
                    print(step[1],file=stdout,flush=True)
                return Process(step[0])
        def ctl(proc,out,ack,command,log,offset):
            if proc.returncode is not None or command=="disable" and after_ready:
                raise exited("failure scoped to this attempt")
            return 100,110
        def save(path,obj):
            receipt.append(obj)
            if not after_ready:raise ReachedWindow()
            (tmp/"out.stop").touch()
        def identity(pid,assembly):
            return 2 if changed_on_retry and len(launched)>=2 else 1
        old_is_file=Path.is_file
        old_stat=Path.stat
        old_open,old_close=os.open,os.close
        gatewaymap=Path("/tmp/perf-12345.map")
        def stat(path,*args,**kwargs):
            return SimpleNamespace(st_size=128) if path==gatewaymap else old_stat(path,*args,**kwargs)
        def newopen(name,*args):
            if Path(name).name.startswith(("ctl-","ack-")):
                opens.append(Path(name).name)
                return 99991
            return old_open(name,*args)
        def newclose(fd):
            if fd!=99991:old_close(fd)
        overrides={"subprocess":Cmd,"identity":identity,"sudo_safe":lambda _:None,"control":ctl,"save_json":save}
        with patch.dict(scope,overrides), patch("shutil.which",return_value=sys.executable), patch("time.sleep"), \
             patch.object(os,"O_NONBLOCK",getattr(os,"O_NONBLOCK",0),create=True), \
             patch.object(os,"mkfifo",create=True),patch.object(os,"open",side_effect=newopen),patch.object(os,"close",side_effect=newclose), \
             patch.object(os,"write"),patch.object(Path,"is_file",lambda p:True if p==gatewaymap else old_is_file(p)),patch.object(Path,"stat",stat):
            args=SimpleNamespace(pid=12345,expected_assembly="test.dll",sudo_perf=True,timeout=5)
            with log_path.open("w") as log:
                try:
                    collector(args,tmp/"out",lambda suffix:tmp/("out"+suffix),tmp,log_path,log)
                except expected_exception as error:
                    assert type(error) is expected_exception
                else:
                    raise AssertionError("Unexpectedly completed collection")
        assert len(launched)==expected_calls and len(set(opens))==2*expected_calls
        assert len({c[-1] for c in launched})==expected_calls
        assert all(("--pid" in c and c[c.index("--pid")+1]=="12345" and "cpu-clock:uk" in c) for c in launched)
        return receipt,log_path.read_text()


denied=(255,"perf_event_paranoid setting is 4")
silent=(255,"")
success=(None,"")

if __name__=="__main__":
    with tempfile.TemporaryDirectory() as work:
        previous=b"perf_event_paranoid setting is 4\n"
        log=Path(work)/"attempt.log"
        log.write_bytes(previous)
        stopped=SimpleNamespace(returncode=255,poll=lambda:255)
        with patch.object(os,"write"),patch("select.select",return_value=([],[],[])):
            try:
                scope["control"](stopped,10,11,"enable",log,len(previous))
            except exited as err:
                assert "(no output from this attempt)" in str(err) and "paranoid" not in str(err)
            else:raise AssertionError("Failed to diagnose the exited recorder")
    ready,_=replay([denied,silent,success],ReachedWindow,3)
    assert ready[0]["attachAttempt"]==3 and ready[0]["failedPreWindowAttempts"][1]["output"]==""
    replay([denied,silent,silent,silent],exited,4)
    replay([denied,(255,"no such process"),success],ReachedWindow,3)
    replay([denied,(255,"unknown event")],exited,2)
    replay([denied,(1,"sudo: password required")],exited,2)
    replay([denied,silent],RuntimeError,2,changed_on_retry=True)
    replay([(255,"invalid clock")],exited,1)
    replay([success],ReachedWindow,1)
    replay([denied,success],exited,2,after_ready=True)
    print("Verified fresh pre-window attach recovery, bounded failure, owned PID identity, fatal post-ready failure and unchanged sampling event.")
