"""Generate promtool expression tests from the provisioned Grafana queries.

Run with Python 3 and promtool:
    python tools/batch/test-alerts.py | promtool test rules /dev/stdin
"""
import json
import re
from pathlib import Path

root = Path(__file__).resolve().parents[2]
rules = (root / 'grafana/provisioning/alerting/batch-alerting-rules.yml').read_text(encoding='utf-8')
# The provisioning test also parses the complete YAML structure, including Grafana expressions.
queries = dict(re.findall(r"(?ms)^      - uid: conduit-batch-([a-z]+)$.*?^              expr: '([^'\n]+)'$", rules))
assert set(queries) == {'queue', 'poll', 'provider', 'items', 'holds', 'settlement', 'stale'}


def scenario(firing):
    """At 10m the old leader still exports high values. Only the newest sample counts."""
    series = []

    def emit(name, labels, values):
        series.append({'series': 'conduit_batch_' + name + '{job="gateway",' + labels + '}', 'values': values})

    for instance, stamp in [('old', '120x10'), ('new', '0+60x10')]:
        labels = 'instance="' + instance + '"'
        for source in ('jobs', 'funds'):
            emit('snapshot_timestamp_seconds', labels + ',source="' + source + '"', stamp)
        for name, high in [('queue_oldest_seconds', 1000), ('stalled_polls', 1),
                           ('unresolved_settlements', 1), ('held_dollars', 2000)]:
            emit(name, labels, f'{high if firing or instance == "old" else 0}x10')
        emit('provider_failures_total', labels + ',provider="groq",kind="retryable"', '0+1x10' if firing else '0x10')
        emit('item_outcomes_total', labels + ',provider="groq",outcome="failed"', '0+2x10' if firing else '0x10')
    return {
        'interval': '1m', 'input_series': series,
        'promql_expr_test': [
            {'expr': expr, 'eval_time': '10m', 'exp_samples': [{
                'labels': '{provider="groq"}' if name in ('items', 'provider') else '{}',
                'value': int(firing and name != 'stale')
            }]} for name, expr in queries.items()
        ],
    }


stale = {'interval': '1m', 'input_series': [], 'promql_expr_test': [
    {'expr': queries['stale'], 'eval_time': '10m', 'exp_samples': [{'labels': '{}', 'value': 2}]},
    {'expr': queries['holds'], 'eval_time': '10m', 'exp_samples': []},
]}
print(json.dumps({'evaluation_interval': '1m', 'tests': [scenario(False), scenario(True), stale]}))
