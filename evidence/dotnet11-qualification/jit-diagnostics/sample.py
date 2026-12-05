"""Linux user CPU-clock recorder for the disposable Gateway child only."""
import ctypes
import fcntl
import mmap
import os
from pathlib import Path
import platform
import signal
import struct
import subprocess
import sys
import time


def record(pid, out):
    numbers = {"x86_64": 298, "aarch64": 241}
    if sys.platform != "linux" or platform.machine() not in numbers or sys.byteorder != "little":
        raise RuntimeError("Require native little-endian Linux x64 or ARM64")
    proc = Path("/proc") / str(pid)
    libc = ctypes.CDLL(None, use_errno=True)
    # The kernel publishes data_head and consumes data_tail concurrently.
    atomic = ctypes.CDLL("libatomic.so.1")
    load = atomic.__atomic_load_8
    load.argtypes, load.restype = (ctypes.c_void_p, ctypes.c_int), ctypes.c_uint64
    store = atomic.__atomic_store_8
    store.argtypes, store.restype = (ctypes.c_void_p, ctypes.c_uint64, ctypes.c_int), None
    # Software CPU clock, 800,000 ns period, IP + TID + callchain. Start
    # disabled. Exclude kernel, hypervisor and kernel callchains.
    attr = struct.pack("IIQQQQQ", 1, 128, 0, 800000, 1 | 2 | 32, 0,
                       1 | 32 | 64 | (1 << 21)) + bytes(80)
    page = mmap.PAGESIZE
    size = page * 128
    rings = {}
    count = lost = 0

    def attach():
        for task in (proc / "task").iterdir():
            if task.name in rings:
                continue
            fd = libc.syscall(numbers[platform.machine()], attr, int(task.name), -1, -1, 0)
            if fd < 0:
                if ctypes.get_errno() == 3:  # thread exited
                    continue
                raise OSError(ctypes.get_errno(), os.strerror(ctypes.get_errno()))
            ring = mmap.mmap(fd, page + size)
            fcntl.ioctl(fd, 0x2400, 0)  # PERF_EVENT_IOC_ENABLE
            rings[task.name] = (fd, ring)

    def drain(output):
        nonlocal count, lost
        for fd, ring in rings.values():
            address = ctypes.addressof(ctypes.c_char.from_buffer(ring, 1024))
            head, tail = load(address, 2), load(address + 8, 0)  # acquire head
            if head - tail > size:
                raise RuntimeError("Ring overflow")
            while tail < head:
                offset = tail % size

                def take(length):
                    first = min(size - offset, length)
                    return ring[page + offset:page + offset + first] + ring[page:page + length - first]

                kind, _, length = struct.unpack("IHH", take(8))
                if not 8 <= length <= head - tail:
                    raise RuntimeError("Invalid sample record")
                if kind == 9:  # PERF_RECORD_SAMPLE
                    data = take(length)
                    ip, _, tid, n = struct.unpack_from("QIIQ", data, 8)
                    chain = struct.unpack_from("Q" * n, data, 32)
                    print(tid, hex(ip), *(hex(v) for v in chain if v < 2**63), file=output)
                    count += 1
                elif kind == 2:  # PERF_RECORD_LOST
                    lost += struct.unpack_from("Q", take(length), 16)[0]
                tail += length
            store(address + 8, tail, 5)  # full barrier before releasing consumed bytes

    with (out / "samples").open("w") as output:
        attach()
        (out / "sampling").touch()
        while not (out / "done").exists():
            drain(output)
            attach()
            time.sleep(.05)
        for fd, ring in rings.values():
            fcntl.ioctl(fd, 0x2401, 0)  # PERF_EVENT_IOC_DISABLE
        drain(output)
    (out / "maps").write_text((proc / "maps").read_text())
    (out / "perf.map").write_bytes(Path(f"/tmp/perf-{pid}.map").read_bytes())
    print(count, lost, len(rings), flush=True)
    if not count or lost:
        raise RuntimeError("Missing CPU samples")
    (out / "recorded").touch()


if __name__ == "__main__":
    directory = Path(sys.argv[2])
    gateway = subprocess.Popen(["dotnet", "ConduitLLM.Gateway.dll"], cwd=sys.argv[1],
                               env=dict(os.environ, DOTNET_PerfMapEnabled="3"),
                               stdout=(directory / "gateway.log").open("w"), stderr=subprocess.STDOUT)
    try:
        signal.signal(signal.SIGTERM, lambda *_: sys.exit(0))
        (directory / "pid.tmp").write_text(str(gateway.pid))
        (directory / "pid.tmp").rename(directory / "pid")
        while not (directory / "begin").exists():
            if gateway.poll() is not None:
                raise RuntimeError("Gateway exited before sampling")
            time.sleep(.05)
        record(gateway.pid, directory)
        while not (directory / "stop").exists():
            if gateway.poll() is not None:
                raise RuntimeError("Gateway exited before drain")
            time.sleep(.05)
        gateway.terminate()
        if gateway.wait(timeout=60) != 0:
            raise RuntimeError("Gateway shutdown failed")
    finally:
        if gateway.poll() is None:
            gateway.terminate()
            gateway.wait(timeout=60)
