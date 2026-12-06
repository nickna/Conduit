import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { writeFileSync } from 'node:fs';
import { resolve } from 'node:path';

// Exercise the real host options and supervisor, keeping the test worker out of the images.
export async function verifyHosts({ start, docker, inspect, until, env, images, output }) {
  const results = [];
  const mount = (file, target) => [
    '--mount',
    'type=bind,src=' + resolve(file) + ',dst=/app/' + target + ',readonly',
  ];
  const probe = 'artifacts/managed-probe/HostProbe';
  const logs = (id) => {
    const result = spawnSync('docker', ['logs', id], { encoding: 'utf8', maxBuffer: 16 * 1024 * 1024 });
    assert.equal(result.status, 0);
    return result.stdout + result.stderr;
  };
  const metrics = (id, gateway) => {
    const auth = gateway ? [] : ['-H', 'X-Master-Key: ' + env.CONDUIT_API_TO_API_BACKEND_AUTH_KEY];
    const body = docker(['exec', id, 'curl', '-fsS', ...auth, '--max-time', '5', 'http://127.0.0.1:8080/metrics']);
    const start = body.match(/^process_start_time_seconds\s+([0-9.e+]+)$/im);
    assert.ok(start && Number(start[1]) > 0, 'Prometheus process start time missing');
    return Number(start[1]);
  };
  for (const role of ['admin', 'gateway']) {
    const gateway = role === 'gateway';
    const key = gateway ? 'UsageTracking:GracefulShutdownSeconds' : 'Webhooks:Delivery:AttemptTimeoutSeconds';
    for (const valid of [false, true]) {
      const label = role + (valid ? '-restart' : '-invalid');
      const invalid = gateway ? 1 : 0;
      const conflict = valid ? invalid : 10;
      const file = resolve(output, label + '.json');
      writeFileSync(
        file,
        JSON.stringify(
          gateway
            ? { UsageTracking: { GracefulShutdownSeconds: conflict } }
            : { Webhooks: { Delivery: { AttemptTimeoutSeconds: conflict } } },
        ),
      );
      const host = start(
        label,
        images[role].id,
        null,
        {
          ...env,
          [key.replaceAll(':', '__')]: valid ? 7 : invalid,
          PROBE_OPTION: key,
          ASPNETCORE_HOSTINGSTARTUPASSEMBLIES: 'HostProbe',
          DOTNET_ADDITIONAL_DEPS: '/app/HostProbe.deps.json',
        },
        [
          ...mount(probe + '.dll', 'HostProbe.dll'),
          ...mount(probe + '.deps.json', 'HostProbe.deps.json'),
          ...mount(file, 'appsettings.json'),
          ...mount(file, 'appsettings.Production.json'),
          ...(valid ? ['--restart', 'on-failure:1'] : []),
        ],
        ['--' + key + '=' + conflict],
      );
      const id = host.id;
      const record = { role, image: host.imageId, key, environment: valid ? 7 : invalid, jsonAndCli: conflict };
      if (!valid) {
        await until(label + ' exit', () => !inspect(id).State.Running);
        const state = inspect(id).State;
        assert.ok(state.ExitCode !== 0 && !state.OOMKilled);
        const log = logs(id);
        assert.doesNotMatch(log, /host-probe started|Application started\./);
        assert.match(log, /OptionsValidationException/);
        assert.match(
          log,
          gateway
            ? /UsageTracking settings are outside their supported ranges/
            : /Invalid webhook delivery options/,
        );
        record.rejectedExit = state.ExitCode;
      } else {
        const ready = async (count) =>
          until(label + ' ready after ' + count + ' restarts', () => {
            const current = inspect(id);
            return (
              current.RestartCount === count &&
              current.State.Running &&
              docker(['exec', id, 'curl', '-fsS', '--max-time', '3', 'http://localhost:8080/health/ready'])
            );
          });
        await ready(0);
        record.before = metrics(id, gateway);
        const since = inspect(id).State.StartedAt;
        docker(['exec', id, 'touch', '/tmp/managed-qualification-fault']);
        await ready(1);
        record.after = metrics(id, gateway);
        assert.ok(record.after > record.before, 'Prometheus did not observe a new process');
        docker(['stop', '--time', '45', id]);
        const stopped = inspect(id);
        assert.equal(stopped.RestartCount, 1);
        assert.equal(stopped.State.ExitCode, 0);
        assert.equal(stopped.State.OOMKilled, false);
        const log = logs(id);
        assert.match(log, /Intentional managed qualification worker failure/);
        const scrape = log.match(/host-probe scrape runtime=(True|False) profiler=(True|False)/);
        assert.ok(scrape, 'Missing event source state after the first scrape');
        record.scrape = { runtimeEnabled: scrape[1] === 'True', asyncProfilerEnabled: scrape[2] === 'True' };
        assert.deepEqual(record.scrape, { runtimeEnabled: true, asyncProfilerEnabled: false });
        const expected = 'host-probe started ' + key + '=7 shutdown=' + (gateway ? 7 : 30);
        assert.equal(log.split(expected).length - 1, 2, 'effective environment settings on both starts');
        assert.equal(log.split('host-probe stopped').length - 1, 2);
        const events = docker([
          'events',
          '--since',
          since,
          '--until',
          stopped.State.FinishedAt,
          '--filter',
          'container=' + id,
          '--filter',
          'event=die',
          '--format',
          '{{json .Actor.Attributes.exitCode}}',
        ]);
        record.workerExit = Number(JSON.parse(events.split('\n')[0]));
        assert.ok(Number.isInteger(record.workerExit) && record.workerExit > 0 && record.workerExit !== 137);
        record.restarts = stopped.RestartCount;
        record.sigtermExit = stopped.State.ExitCode;
      }
      results.push(record);
      writeFileSync(resolve(output, 'hosts.json'), JSON.stringify(results, null, 2));
    }
  }
  return results;
}
