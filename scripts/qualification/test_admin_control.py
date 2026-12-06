import unittest

from admin_control import BYTES, CPU, PEAK, PRECISE, RATE, READY, compare, repetitions
from stream_control import FIXED, verify_copies


class AdminControlTests(unittest.TestCase):
    def test_extended_timing_requires_three_complete_cycles(self):
        self.assertEqual(repetitions(dict(metric="precise", runs=6)), 6)
        self.assertEqual(repetitions(dict(metric="throughput", runs=18, extended=True)), 18)
        for metric, runs, extended in (("precise", 18, True), ("allocation", 18, True),
                                       ("throughput", 6, True), ("throughput", 18, False),
                                       ("throughput", 12, True), ("throughput", 18, "true")):
            with self.subTest(metric=metric, runs=runs, extended=extended), self.assertRaises(ValueError):
                repetitions(dict(metric=metric, runs=runs, extended=extended))

    def pair(self, metric, candidate, copy=100):
        return compare(metric, {"fixed": [100] * 6, "copy": [copy] * 6, "candidate": [candidate] * 6})

    def test_reverse_control_failure_suppresses_candidate(self):
        result = self.pair(RATE, 200, copy=95)
        self.assertLess(result["medianPairedRatios"]["copy/fixed"], 1.05)
        self.assertFalse(result["controlsPassed"])
        self.assertIsNone(result["candidateWithinBudgetInThisBlock"])

    def test_compares_both_controls_separately(self):
        result = self.pair(RATE, 95, copy=105)
        self.assertTrue(result["controlsPassed"])
        self.assertEqual(result["candidateWithinBudgetInThisBlock"],
                         {"candidate/fixed": True, "candidate/copy": False})

    def test_limits_are_inclusive(self):
        for metric, boundary in [(CPU, 105), (BYTES, 105), (PRECISE, 105), (PEAK, 110), (READY, 150),
                                 ("p50Milliseconds", 105), ("p95Milliseconds", 105), ("p99Milliseconds", 105)]:
            with self.subTest(metric=metric):
                self.assertTrue(self.pair(metric, boundary)["candidateWithinBudgetInThisBlock"]["candidate/fixed"])
                self.assertFalse(self.pair(metric, boundary + .01)["candidateWithinBudgetInThisBlock"]["candidate/fixed"])

    def test_latency_uses_absolute_allowance_per_pair(self):
        result = compare("p50Milliseconds", {"fixed": [2] * 6, "copy": [2] * 6, "candidate": [4] * 6})
        self.assertTrue(result["candidateWithinBudgetInThisBlock"]["candidate/copy"])

    def test_incomplete_or_zero_pairs_rejected(self):
        for values in ([1] * 5, [1] * 5 + [0]):
            with self.assertRaises(ValueError):
                compare(CPU, {"fixed": [1] * 6, "copy": values})

    def test_admin_copy_requires_identical_complete_inventory(self):
        bindings = [{"id": arm, "sourceSha": FIXED, "sourceSdk": "10.0.404", "archiveSha256": "archive",
                     "files": [{"path": arm + "-" + path, "sha256": "same", "bytes": 10}
                               for path in ("admin/ConduitLLM.Admin.dll", "migrator/ConduitLLM.Migrator.dll")]}
                    for arm in ("fixed", "copy")]
        self.assertEqual(verify_copies(bindings, "Admin"), 2)
        bindings[1]["files"][1]["sha256"] = "different"
        with self.assertRaises(ValueError):
            verify_copies(bindings, "Admin")
