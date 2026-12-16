"""Validate and retain test execution evidence. Uses only Python's standard library."""
import argparse
from collections import Counter
import json
import os
from pathlib import Path
import xml.etree.ElementTree as ET


def summarize_trx(path):
    root = ET.parse(path).getroot()
    results = root.findall('.//{*}UnitTestResult')
    definitions = {node.attrib['id']: node.find('{*}TestMethod').attrib
                   for node in root.findall('.//{*}UnitTest')}
    tests = []
    for result in results:
        method = definitions.get(result.attrib['testId'], {})
        tests.append({'name': f"{method.get('className', '')}.{method.get('name', result.attrib['testName'])}",
                      'outcome': result.attrib['outcome'], 'duration': result.attrib.get('duration')})
    return {'discovered': len(results), 'executed': sum(t['outcome'] in ('Passed', 'Failed') for t in tests),
            'passed': sum(t['outcome'] == 'Passed' for t in tests),
            'failed': sum(t['outcome'] == 'Failed' for t in tests),
            'skipped': sum(t['outcome'] not in ('Passed', 'Failed') for t in tests), 'tests': tests}


def validate(summary, minimum=1, maximum_skips=0):
    if summary['executed'] < minimum:
        raise ValueError(f"Expected at least {minimum} executed tests, found {summary['executed']}")
    if summary['failed']:
        raise ValueError(f"{summary['failed']} tests failed")
    if summary['skipped'] > maximum_skips:
        raise ValueError(f"Skip budget {maximum_skips} exceeded: {summary['skipped']}")


def validate_core_inventories(tests, functional, timing, locks):
    # Each functional method counts once even when a theory runs multiple cases.
    executed = {test['name'] for test in tests if test['outcome'] in ('Passed', 'Failed')}
    methods = Counter(name.rsplit('.', 1)[0] for name in executed)
    for suite, minimum in functional.items():
        if methods[suite] < minimum:
            raise ValueError(f'{suite} promised {minimum} executed methods, found {methods[suite]}')
        print(f'{suite}: {methods[suite]} methods executed')

    for method in timing:
        if method not in executed:
            raise ValueError(f'Restored timing method did not execute: {method}')
    print(f'All {len(timing)} previously excluded timing methods executed.')

    # Lock ownership counts passed cases, including individual theory rows.
    passed = Counter(test['name'].rsplit('.', 1)[0] for test in tests if test['outcome'] == 'Passed')
    missing = [f'{name}: {passed[name]}/{minimum}' for name, minimum in locks.items() if passed[name] < minimum]
    if missing:
        raise ValueError('Main suite lost lock-policy ownership: ' + '; '.join(missing))
    print(f'Main suite owns all {sum(locks.values())} formerly repeated lock cases across {len(locks)} classes.')


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('trx', type=Path)
    parser.add_argument('--minimum', type=int, default=1)
    parser.add_argument('--maximum-skips', type=int, default=0)
    parser.add_argument('--core-inventories', action='store_true',
                        help='Verify functional methods, timing methods and lock cases in the core suite')
    args = parser.parse_args()
    summary = summarize_trx(args.trx)
    # Write evidence even if validation fails.
    args.trx.with_suffix('.json').write_text(json.dumps(summary, indent=2), encoding='utf-8')
    print(json.dumps({key: value for key, value in summary.items() if key != 'tests'}))
    if os.environ.get('GITHUB_STEP_SUMMARY'):
        with open(os.environ['GITHUB_STEP_SUMMARY'], 'a', encoding='utf-8') as output:
            output.write(f"\n{args.trx.stem}: discovered {summary['discovered']}, executed {summary['executed']}, passed {summary['passed']}, failed {summary['failed']}, skipped {summary['skipped']}.\n")
    validate(summary, args.minimum, args.maximum_skips)
    if args.core_inventories:
        def inventory(filename):
            return json.loads(Path(__file__).with_name(filename).read_text(encoding='utf-8'))

        validate_core_inventories(summary['tests'], inventory('functional-inventory.json'),
                                  inventory('timing-inventory.json'), inventory('lock-unit-ownership.json'))


if __name__ == '__main__':
    main()
