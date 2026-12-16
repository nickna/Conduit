from contextlib import redirect_stdout
from importlib.util import spec_from_file_location, module_from_spec
from io import StringIO
import json
import os
from pathlib import Path
import subprocess
import sys
from tempfile import NamedTemporaryFile
import unittest


spec = spec_from_file_location('evidence', Path(__file__).with_name('test-evidence.py'))
evidence = module_from_spec(spec)
spec.loader.exec_module(evidence)
coverage_spec = spec_from_file_location('coverage', Path(__file__).with_name('coverage-ratchet.py'))
coverage = module_from_spec(coverage_spec)
coverage_spec.loader.exec_module(coverage)


class EvidenceTests(unittest.TestCase):
    def test_coverage_regressions_and_missing_components_fail(self):
        coverage.validate({'component': 81.25}, {'component': 81})
        with self.assertRaises(ValueError):
            coverage.validate({'component': 80}, {'component': 81})
        with self.assertRaises(ValueError):
            coverage.validate({}, {'component': 81})

    def test_empty_failed_and_skip_only_suites_fail(self):
        for summary in ({'executed': 0, 'failed': 0, 'skipped': 0},
                        {'executed': 1, 'failed': 1, 'skipped': 0},
                        {'executed': 0, 'failed': 0, 'skipped': 1}):
            with self.assertRaises(ValueError):
                evidence.validate(summary)

    def test_skip_budget_is_explicit(self):
        summary = {'executed': 2, 'failed': 0, 'skipped': 1}
        with self.assertRaises(ValueError):
            evidence.validate(summary)
        evidence.validate(summary, maximum_skips=1)

    def test_core_inventories_distinguish_methods_from_cases(self):
        tests = [
            {'name': 'Suite.A.Theory', 'outcome': 'Passed'},
            {'name': 'Suite.A.Theory', 'outcome': 'Passed'},
            {'name': 'Suite.A.Skipped', 'outcome': 'NotExecuted'},
            {'name': 'Suite.B.Other', 'outcome': 'Passed'},
        ]
        with redirect_stdout(StringIO()):
            evidence.validate_core_inventories(tests, {'Suite.A': 1}, ['Suite.A.Theory'], {'Suite.A': 2})
            with self.assertRaisesRegex(ValueError, 'promised 2 executed methods, found 1'):
                evidence.validate_core_inventories(tests, {'Suite.A': 2}, [], {})
            with self.assertRaisesRegex(ValueError, 'timing method did not execute: Suite.A.Skipped'):
                evidence.validate_core_inventories(tests, {}, ['Suite.A.Skipped'], {})
            tests.append({'name': 'Suite.A.Failed', 'outcome': 'Failed'})
            with self.assertRaisesRegex(ValueError, 'lock-policy ownership: Suite.A: 2/3'):
                evidence.validate_core_inventories(tests, {}, [], {'Suite.A': 3})

    def test_inventory_checks_are_opt_in_and_retain_evidence_on_failure(self):
        with NamedTemporaryFile('w', suffix='.trx', delete=False) as fixture:
            trx = Path(fixture.name)
            self.addCleanup(trx.unlink, missing_ok=True)
            fixture.write('''<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
<TestDefinitions><UnitTest id="1"><TestMethod className="Suite" name="Method" /></UnitTest></TestDefinitions>
<Results><UnitTestResult testId="1" testName="Friendly display" outcome="Passed" /></Results></TestRun>''')
        command = [sys.executable, evidence.__file__, trx]
        env = {**os.environ, 'GITHUB_STEP_SUMMARY': ''}
        report = trx.with_suffix('.json')
        self.addCleanup(report.unlink, missing_ok=True)
        subprocess.run(command, check=True, capture_output=True, env=env)
        original = report.read_bytes()
        self.assertEqual(json.loads(original)['tests'],
                         [{'name': 'Suite.Method', 'outcome': 'Passed', 'duration': None}])
        report.unlink()
        result = subprocess.run([*command, '--core-inventories'], capture_output=True, text=True, env=env)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('executed methods, found 0', result.stderr)
        self.assertEqual(report.read_bytes(), original)


if __name__ == '__main__':
    unittest.main()
