import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import check_processor


class ProcessorTests(unittest.TestCase):
    def check(self, topology, expected, machine="aarch64"):
        with tempfile.TemporaryDirectory() as tmp, patch.dict(os.environ, {
            "RUNNER_TEMP": tmp, "REQUIRED_PROCESSOR": "Neoverse-V3", "ARCHITECTURE": "Arm64",
            "GITHUB_RUN_ID": "42", "GITHUB_RUN_ATTEMPT": "2", "GITHUB_SHA": "checkout",
            "CANDIDATE_REVISION": "product", "BLOCK_PROFILE": "stream-control", "BLOCK_NUMBER": "1",
        }), patch.object(check_processor.platform, "machine", return_value=machine), \
                patch.object(check_processor.subprocess, "check_output", return_value=topology), patch("builtins.print"):
            path = Path(tmp, "processor.json")
            if expected is None:
                with self.assertRaises(ValueError):
                    check_processor.main()
                self.assertFalse(path.exists())
                return
            if expected:
                check_processor.main()
            else:
                with self.assertRaisesRegex(SystemExit, "mismatch before measurement"):
                    check_processor.main()
            receipt = json.loads(path.read_text(encoding="utf-8"))
            self.assertIs(receipt["matched"], expected)
            self.assertEqual(receipt["topology"], topology.splitlines())
            self.assertEqual((receipt["run"], receipt["attempt"], receipt["block"]), ("42", 2, 1))
            self.assertEqual((receipt["checkout"], receipt["candidate"]), ("checkout", "product"))

    def test_requires_exact_model(self):
        self.check("CPU(s): 4\nModel name:    Neoverse-V3", True)
        self.check("Model name: Neoverse-N2", False)
        self.check("Model name: Neoverse-V30", False)
        self.check("Model name: Neoverse-V3\nModel name: Neoverse-N2", False)

    def test_unknown_identity_is_an_error(self):
        self.check("Model: 1", None)
        self.check("Model name: Neoverse-V3", None, "x86_64")


if __name__ == "__main__":
    unittest.main()
