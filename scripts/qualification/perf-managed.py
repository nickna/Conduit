"""Join raw Linux perf sample IPs to a CoreCLR map and perf script's decoded stacks."""
import argparse
from bisect import bisect_right
from collections import Counter
from pathlib import Path
import runpy
import struct


def require(condition, message):
    if not condition:
        raise ValueError(message)


def raw_leaf_samples(path):
    data = Path(path).read_bytes()
    magic, header, stride, attr_offset, attr_size, offset, size = struct.unpack_from("<8s6Q", data)
    end = offset + size
    require(magic == b"PERFILE2" and header >= 72 and stride >= 112 and attr_size % stride == 0
            and 0 < size and end <= len(data), "Invalid Linux perf.data")
    cpu_ids = set()
    sample_type = None
    for pos in range(attr_offset, attr_offset + attr_size, stride):
        typ, attr_bytes, config, configured_period, fields, _, flags = struct.unpack_from("<II5Q", data, pos)
        if typ != 1 or config != 0:  # PERF_TYPE_SOFTWARE / PERF_COUNT_SW_CPU_CLOCK
            continue
        required = sum(1 << b for b in (16, 0, 1, 2, 7, 8))  # IDENTIFIER, IP, TID, TIME, CPU, PERIOD
        clock, = struct.unpack_from("<i", data, pos + 92)
        require(sample_type is None and fields & required == required and attr_bytes >= 96 and clock == 1
                and flags & (1 << 25) and configured_period > 0, "Expected a single monotonic software CPU clock")
        sample_type = fields
        ids_offset, ids_size = struct.unpack_from("<QQ", data, pos + stride - 16)
        require(ids_size > 0 and ids_size % 8 == 0 and ids_offset + ids_size <= len(data),
                "Missing perf event instance IDs")
        cpu_ids.update(v[0] for v in struct.iter_unpack("<Q", data[ids_offset:ids_offset + ids_size]))
    require(cpu_ids and sample_type is not None, "Missing CPU clock event")
    while offset < end:
        typ, misc, record_size = struct.unpack_from("<IHH", data, offset)
        require(8 <= record_size <= end - offset, "Truncated perf record")
        if typ == 9:
            identifier, ip, pid, tid, stamp = struct.unpack_from("<QQIIQ", data, offset + 8)
            require(identifier in cpu_ids, "Sample was recorded by a different perf event")
            # ABI order after TIME is ADDR, ID, STREAM_ID, CPU, PERIOD even though flag numbers differ.
            cursor = offset + 40 + 8 * sum(bool(sample_type & (1 << bit)) for bit in (3, 6, 9))
            require(cursor + 16 <= offset + record_size, "Truncated perf sample")
            cpu, _, period = struct.unpack_from("<IIQ", data, cursor)
            require(period > 0, "Invalid sample period")
            yield (pid, tid, stamp, period), (cpu, ip, misc & 7)
        offset += record_size


class ManagedMap:
    def __init__(self, path):
        data = Path(path).read_bytes()
        # The recorder snapshots a live file. A partial last line cannot name a complete range.
        data = data[:data.rfind(b"\n") + 1]
        ranges = []
        for line in data.splitlines():
            parts = line.split(None, 2)
            if len(parts) != 3:
                continue
            try:
                start, size = (int(field, 16) for field in parts[:2])
            except ValueError:
                continue
            if 0 <= start < 1 << 64 and 0 < size <= (1 << 64) - start:
                ranges.append((start, start + size, parts[2].decode("utf-8", errors="replace")))
        require(ranges, "No complete managed code ranges in the preserved map")
        self.ranges = sorted(ranges)
        self.starts = [r[0] for r in self.ranges]
        self.max_ends = []
        max_end = 0
        for _, end, _ in self.ranges:
            max_end = max(max_end, end)
            self.max_ends.append(max_end)

    def lookup(self, ip):
        i = bisect_right(self.starts, ip) - 1
        hits = []
        while i >= 0 and self.max_ends[i] > ip:
            start, end, name = self.ranges[i]
            if ip < end:
                hits.append((end - start, start, name))
            i -= 1
        if not hits:
            return None, False
        if len({hit[2] for hit in hits}) > 1:
            return None, True
        size, start, name = min(hits)
        return {"symbol": name, "startIp": start, "size": size, "offset": ip - start}, False


def resolved_samples(raw_path, map_path, decoded_rows):
    """Leave perf script frames untouched; attach absolute IP, execution mode and a unique map hit."""
    raw = {}
    for key, leaf in raw_leaf_samples(raw_path):
        require(key not in raw, "Duplicate (pid,tid,stamp,period) in raw samples")
        raw[key] = leaf
    require(raw, "Empty native raw trace")
    mapped = ManagedMap(map_path)
    for row in decoded_rows:
        key = tuple(row[field] for field in ("pid", "tid", "stampNs", "periodNs"))
        leaf = raw.pop(key, None)
        require(leaf is not None and leaf[0] == row["cpu"], "Decoded sample lacks a matching raw CPU record")
        _, ip, mode = leaf
        managed, ambiguous = mapped.lookup(ip) if mode == 2 else (None, False)  # PERF_RECORD_MISC_USER
        yield {**row, "rawLeafIp": ip, "rawCpuMode": mode, "managedLeaf": managed, "managedLeafAmbiguous": ambiguous}
    require(not raw, f"{len(raw)} native raw samples missing from decoded trace")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("prefix", type=Path)
    args = parser.parse_args()
    prefix = str(args.prefix)
    profiler = runpy.run_path(str(Path(__file__).with_name("profile.py")))
    decoded = profiler["samples"](Path(prefix + ".perf-script.txt").read_text(encoding="utf-8", errors="replace"))
    counts = Counter(r["managedLeaf"]["symbol"] if r["managedLeaf"] else "[ambiguous]" if r["managedLeafAmbiguous"]
                     else "[outside managed map]" for r in resolved_samples(prefix + ".perf.data", prefix + ".perf.map", decoded))
    for name, count in counts.most_common():
        print(f"{count}\t{name}")
