"""Resolve ARM64 perf's absolute caller IPs offline, including userspace interrupted by kernel work."""
from collections import Counter
from functools import lru_cache
from pathlib import Path
from statistics import mean, median
import argparse
import json
import runpy
import struct

HERE = Path(__file__).resolve().parent
reader = runpy.run_path(str(HERE / "perf-managed.py"))
ManagedMap = reader["ManagedMap"]
leaf_samples = reader["raw_leaf_samples"]
USER, KERNEL = 2, 1
CONTEXTS = {-32: 3, -128: KERNEL, -512: USER, -2048: 0, -2176: 4, -2560: 5}


def chains(path):
    # Fixed wire layout verified against each recording's perf_event_attr. PERF_SAMPLE_STACK_USER
    # (bit 12) is stored after the callchain and need not be decoded here.
    data = path.read_bytes()
    magic, _, stride, attrs, size, offset, data_size = struct.unpack_from("<8s6Q", data)
    assert magic == b"PERFILE2"
    flags = [struct.unpack_from("<Q", data, p + 24)[0] for p in range(attrs, attrs + size, stride)
             if struct.unpack_from("<I", data, p)[0] == 1 and struct.unpack_from("<Q", data, p + 8)[0] == 0]
    assert len(flags) == 1
    assert flags[0] & ((1 << 11) - 1) == sum(1 << i for i in (0, 1, 2, 5, 7, 8))
    assert flags[0] & (1 << 16)
    end = offset + data_size
    expected = iter(leaf_samples(path))
    while offset < end:
        typ, misc, length = struct.unpack_from("<IHH", data, offset)
        assert 8 <= length <= end - offset
        if typ == 9:
            _, ip, pid, tid, stamp, cpu, _, period, depth = struct.unpack_from("<QQIIQIIQQ", data, offset + 8)
            assert offset + 64 + 8 * depth <= offset + length
            key = pid, tid, stamp, period
            assert next(expected) == (key, (cpu, ip, misc & 7))
            frames = []
            mode = misc & 7
            for (address,) in struct.iter_unpack("<Q", data[offset + 64:offset + 64 + 8 * depth]):
                if address >= (1 << 64) - 4095:
                    mode = CONTEXTS[address - (1 << 64)]
                else:
                    frames.append((mode, address))
            yield key, misc & 7, ip, frames
        offset += length
    assert next(expected, None) is None
