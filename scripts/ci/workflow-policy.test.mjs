import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { readdirSync, readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { parseWorkflow, validateWorkflows } from './workflow-policy.mjs';
const inventory = JSON.parse(readFileSync('scripts/ci/required-jobs.json', 'utf8'));
function workflows() { return Object.fromEntries(readdirSync('.github/workflows').filter(f => /\.ya?ml$/.test(f))
  .map(f => [f, parseWorkflow(readFileSync(`.github/workflows/${f}`, 'utf8'))])); }
test('real workflows and cancellable validation jobs satisfy the policy without release warnings', () => {
  assert.equal(validateWorkflows(workflows(), inventory).requiredJobs, inventory.length);
});
test('rejects removal of the core inventory checks', () => {
  const w = workflows();
  const core = w['ci.yml'].jobs.validate.steps.find(s => s.with?.suite === 'core');
  delete core.with['core-inventories'];
  assert.throws(() => validateWorkflows(w, inventory), /functional, timing and lock inventories/);
});
for (const job of ['validate', 'docker']) {
  for (const service of ['Admin', 'Gateway']) {
    test(`rejects a commented-out ${service} RDG guard in ${job}`, () => {
      const w = workflows();
      const command = `./scripts/test/verify-rdg.ps1 -Service ${service} -NoRestore`;
      const step = w['ci.yml'].jobs[job].steps.find(s => s.run?.includes(command));
      step.run = step.run.replace(command, `# ${command}`);
      assert.throws(() => validateWorkflows(w, inventory), /both request-delegate generation guards/);
    });
  }
}
test('rejects removal of real Redis function pricing cache regressions from shared persistence parity', () => {
  const w = workflows();
  const proof = w['native-aot.yml'].jobs['publish-and-smoke'].steps
    .find(step => step.with?.suite === 'native-persistence-parity');
  proof.with.filter = proof.with.filter.split('|')
    .filter(clause => clause !== 'FullyQualifiedName~FunctionCostCacheRedisTests').join('|');
  assert.throws(() => validateWorkflows(w, inventory), /real Redis function pricing cache regressions/);
});
for (const [name, key, value] of [
  ['function transport regression', 'filter', 'Component=MediaDispatch'],
  ['durable media regressions', 'filter', 'FullyQualifiedName~FunctionProviderRetryTransportTests'],
  ['Integration test project', 'project', 'Tests/ConduitLLM.Tests/ConduitLLM.Tests.csproj'],
]) {
  test(`rejects removal of ${name} from the shared integration job`, () => {
    const w = workflows();
    w['ci.yml'].jobs['media-dispatch-integration'].steps
      .find(step => step.uses === './.github/actions/run-tests').with[key] = value;
    assert.throws(() => validateWorkflows(w, inventory), /both durable media and function provider transport regressions/);
  });
}
for (const replacement of [null, 'tools/ConduitLLM.OtherProbe/**']) {
  test(`rejects the NativeAOT HealthProbe path ${replacement ? 'replaced by another project' : 'removed'}`, () => {
    const w = workflows();
    const paths = w['native-aot.yml'].on.pull_request.paths;
    paths.splice(paths.indexOf('tools/ConduitLLM.HealthProbe/**'), 1, ...(replacement ? [replacement] : []));
    assert.throws(() => validateWorkflows(w, inventory), /explicitly include the packaged HealthProbe project/);
  });
}
test('both native images restore and package the HealthProbe declared by their shared publisher', () => {
  const project = 'tools/ConduitLLM.HealthProbe/ConduitLLM.HealthProbe.csproj';
  const producer = readFileSync('scripts/aot/publish-native-image.ps1', 'utf8');
  const healthDefinition = producer.split(/\r?\n/).find(line => line.includes('role = "health-probe"'));
  assert.ok(healthDefinition?.includes(`project = "${project}"`), 'Shared publisher must compile the restored HealthProbe project');
  for (const service of ['Admin', 'Gateway']) {
    const dockerfile = readFileSync(`Services/ConduitLLM.${service}/Dockerfile.native`, 'utf8').replace(/\\\r?\n\s*/g, '');
    assert.ok(dockerfile.includes(`dotnet restore ${project} --runtime linux-x64`), `${service} must restore the HealthProbe project`);
    assert.ok(dockerfile.includes(`RUN pwsh -NoProfile -File scripts/aot/publish-native-image.ps1 -Service ${service.toLowerCase()} -ArtifactDirectory /app/native-publish`),
      `${service} must use the shared native image publisher`);
    assert.match(dockerfile, /^COPY --from=build (?:--chown=\S+ )?\/app\/native-publish\/payload\/ \.\/$/m);
    assert.match(dockerfile, /^HEALTHCHECK[^\r\n]* CMD \["\/app\/conduit-health-probe", "http:\/\/localhost:8080\/health\/live"\]$/m);
  }
});
for (const [name, mutate] of [
  ['missing required job', w => w['ci.yml'].jobs.required.needs.pop()],
  ['missing selector', w => delete w['ci.yml'].jobs.select],
  ['unprotected CI job', w => { w['ci.yml'].jobs.unprotected = { 'runs-on': 'ubuntu-latest', 'timeout-minutes': 5, steps: [{ run: 'echo unprotected' }] }; }],
  ['conditional selector', w => w['ci.yml'].jobs.select.if = '${{ success() }}'],
  ['conditional policy guard', w => w['ci.yml'].jobs.dependencies.if = '${{ needs.select.outputs.plan }}'],
  ['policy guard blocked by selector', w => w['ci.yml'].jobs['source-ignore-guard'].needs = ['select']],
  ['shallow selector checkout', w => w['ci.yml'].jobs.select.steps[0].with['fetch-depth'] = 1],
  ['missing selector output', w => delete w['ci.yml'].jobs.select.outputs.plan],
  ['missing selector classification', w => w['ci.yml'].jobs.select.steps.find(s => s.id === 'plan').run = 'echo ignored'],
  ['missing selection evidence', w => w['ci.yml'].jobs.select.steps.find(s => s.uses?.startsWith('actions/upload-artifact@')).with.path = 'artifacts/other'],
  ['aggregate without plan', w => delete w['ci.yml'].jobs.required.steps.find(s => s.env?.CI_PLAN).env.CI_PLAN],
  ['aggregate with wrong results', w => w['ci.yml'].jobs.required.steps.find(s => s.env?.CI_NEEDS).env.CI_NEEDS = '${{ toJSON(jobs) }}'],
  ['CodeQL without planned languages', w => delete w['ci.yml'].jobs.codeql.with.languages],
  ['selective standalone CodeQL default', w => w['codeql-analysis.yml'].on.workflow_call.inputs.languages.default = '["javascript"]'],
  ['CodeQL matrix readds unselected language', w => w['codeql-analysis.yml'].jobs.analyze.strategy.matrix.include = [{ language: 'csharp' }]],
  ['static CodeQL language matrix', w => w['codeql-analysis.yml'].jobs.analyze.strategy.matrix.language = ['csharp', 'javascript']],
  ['manual selective CodeQL option', w => w['codeql-analysis.yml'].on.workflow_dispatch = { inputs: { languages: { type: 'string', default: '["javascript"]' } } }],
  ['manual CodeQL branch override', w => w['codeql-analysis.yml'].on.workflow_dispatch = { inputs: { branch: { type: 'string' } } }],
  ['missing manual CodeQL scan', w => delete w['codeql-analysis.yml'].on.workflow_dispatch],
  ['missing scheduled full CodeQL scan', w => delete w['codeql-analysis.yml'].on.schedule],
  ['uninstrumented C# CodeQL mode', w => w['codeql-analysis.yml'].jobs.analyze.steps.find(s => s.uses?.startsWith('github/codeql-action/init@')).with['build-mode'] = 'none'],
  ['docs-only path filtering', w => w['ci.yml'].on.pull_request['paths-ignore'] = ['docs/**']],
  ['extra CI push branch', w => w['ci.yml'].on.push.branches.push('dev')],
  ['unrestricted CI pull requests', w => delete w['ci.yml'].on.pull_request.branches],
  ['missing NativeAOT master pushes', w => delete w['native-aot.yml'].on.push],
  ['extra NativeAOT pull request target', w => w['native-aot.yml'].on.pull_request.branches.push('dev')],
  ['skipped aggregate', w => w['ci.yml'].jobs.required.if = '${{ success() }}'],
  ['default packaged checkout credentials', w => delete w['ci.yml'].jobs.docker.steps[0].with],
  ['persisted packaged checkout credentials', w => w['ci.yml'].jobs.docker.steps[0].with['persist-credentials'] = true],
  ['missing ARM64 packaged leg', w => w['ci.yml'].jobs.docker.strategy.matrix.include.pop()],
  ['optional packaged failure', w => w['ci.yml'].jobs.docker['continue-on-error'] = true],
  ['emulated packaged runner', w => w['ci.yml'].jobs.docker.strategy.matrix.include[1].runner = 'ubuntu-24.04'],
  ['wrong packaged image platform', w => w['ci.yml'].jobs.docker.steps.find(s => s.uses?.startsWith('docker/build-push-action@')).with.platforms = 'linux/amd64'],
  ['missing ARM64 generated contracts', w => w['ci.yml'].jobs.docker.steps.splice(w['ci.yml'].jobs.docker.steps.findIndex(s => s.with?.suite === 'managed-arm64-serialization'), 1)],
  ['missing ARM64 duration billing contracts', w => w['ci.yml'].jobs.docker.steps.splice(w['ci.yml'].jobs.docker.steps.findIndex(s => s.with?.suite === 'managed-arm64-duration-billing'), 1)],
  ['incomplete ARM64 duration billing discovery', w => w['ci.yml'].jobs.docker.steps.find(s => s.with?.suite === 'managed-arm64-duration-billing').with.minimum = '1'],
  ['skippable ARM64 duration billing contracts', w => w['ci.yml'].jobs.docker.steps.find(s => s.with?.suite === 'managed-arm64-duration-billing').with['maximum-skips'] = '1'],
  ['optional ARM64 duration billing failure', w => w['ci.yml'].jobs.docker.steps.find(s => s.with?.suite === 'managed-arm64-duration-billing')['continue-on-error'] = true],
  ['missing release ARM64 build', w => w['release.yml'].jobs.docker.strategy.matrix.arch.pop()],
  ['missing release child dependency', w => w['release.yml'].jobs.images.needs = ['metadata']],
  ['conditional index assembly', w => w['release.yml'].jobs.images.if = '${{ always() }}'],
  ['missing ARM64 release validation', w => w['release.yml'].jobs.candidates.strategy.matrix.include.pop()],
  ['optional release candidate failure', w => w['release.yml'].jobs.candidates['continue-on-error'] = true],
  ['unbound release platform selection', w => w['release.yml'].jobs.candidates.steps.find(s => s.id === 'images').env.PLATFORM = 'linux/amd64'],
  ['missing release image architecture assertion', w => delete w['release.yml'].jobs.candidates.steps.find(s => s.run === 'node scripts/ci/container-smoke.mjs').env.CI_CONTAINER_PLATFORM],
  ['duplicate canonical release artifacts', w => delete w['release.yml'].jobs.candidates.steps.find(s => s.with?.name === 'validated-image-set').if],
  ['optional canonical upload', w => w['release.yml'].jobs.candidates.steps.find(s => s.with?.name === 'validated-image-set')['continue-on-error'] = true],
  ['missing canonical upload ignored', w => delete w['release.yml'].jobs.candidates.steps.find(s => s.with?.name === 'validated-image-set').with['if-no-files-found']],
  ['substitute candidate checkout', w => w['release.yml'].jobs.candidates.steps[0].with = { ref: 'master' }],
  ['indexes from another run', w => w['release.yml'].jobs.candidates.steps.find(s => s.with?.name === 'managed-indexes').with['run-id'] = 42],
  ['default timing experiment', w => w['ci.yml'].on.workflow_dispatch.inputs.measure_previous_scheduling.default = true],
  ['PR timing experiment', w => w['ci.yml'].jobs['distributed-lock'].with.repeat_policy_tests = '${{ true }}'],
  ['per-tag production lock', w => w['release.yml'].jobs.production.concurrency.group = '${{ github.ref }}'],
  ['status write permission', w => w['release.yml'].jobs.production.permissions.statuses = 'write'],
  ['ignored receipt failure', w => w['release.yml'].jobs.production.steps.find(s => s.env?.MIGRATION_GRANT)['continue-on-error'] = true],
  ['conditional receipt', w => w['release.yml'].jobs.production.steps.find(s => s.env?.MIGRATION_GRANT).if = 'false'],
  ['untrusted receipt approver', w => w['release.yml'].jobs.production.steps.find(s => s.env?.MIGRATION_GRANT).env.MIGRATION_GRANT = 'override'],
  ['manual success shortcut', w => w['release.yml'].jobs.production.steps.find(s => s.env?.MIGRATION_GRANT).run = 'node scripts/ci/release-images.mjs migrated fake'],
  ['post-migration registry preflight', w => w['release.yml'].jobs.production.steps.reverse()],
  ['publishing on failed proof', w => w['release.yml'].jobs.production.steps.find(s => s.uses?.startsWith('softprops/')).if = 'always()'],
  ['substitute artifact', w => w['release.yml'].jobs.production.steps[1].with.name = 'other-set'],
  ['alternate production ref', w => w['release.yml'].jobs.production.steps[0].with.ref = 'master'],
  ['production code from another repository', w => w['release.yml'].jobs.production.steps[0].with.repository = 'other/repo'],
  ['release artifact from another run', w => w['release.yml'].jobs.production.steps[1].with['run-id'] = 42],
  ['release artifact from another repository', w => w['release.yml'].jobs.production.steps[1].with.repository = 'other/repo'],
  ['skippable artifact download', w => w['release.yml'].jobs.production.steps[1].if = 'false'],
  ['ignored publication failure', w => w['release.yml'].jobs.production.steps[6]['continue-on-error'] = true],
  ['release missing the ledger', w => w['release.yml'].jobs.production.steps[6].with.files = 'artifacts/release/image-set.json'],
  ['release in another repository', w => w['release.yml'].jobs.production.steps[6].with.repository = 'other/repo'],
  ['release for another tag', w => w['release.yml'].jobs.production.steps[6].with.tag_name = 'v0.0.1'],
  ['recovery evidence only on success', w => delete w['release.yml'].jobs.production.steps[7].if],
  ['recovery evidence missing the ledger', w => w['release.yml'].jobs.production.steps[7].with.path = 'artifacts/release/image-set.json'],
  ['ignored recovery upload failure', w => w['release.yml'].jobs.production.steps[7]['continue-on-error'] = true],
  ['pending release replacement', w => delete w['release.yml'].jobs.production.concurrency.queue],
  ['invalid queue value', w => w['ci.yml'].concurrency.queue = 'unlimited'],
  ['queue cancellation conflict', w => w['ci.yml'].concurrency.queue = 'max'],
  ['invalid job queue value', w => w['ci.yml'].jobs.webadmin.concurrency = { group: 'fixture', queue: 'unlimited' }],
  ['job queue cancellation conflict', w => w['ci.yml'].jobs.webadmin.concurrency = { group: 'fixture', queue: 'max', 'cancel-in-progress': true }],
  ['workflow queue without explicit non-cancellation', w => { w['ci.yml'].concurrency.queue = 'max'; delete w['ci.yml'].concurrency['cancel-in-progress']; }],
  ['job queue without explicit non-cancellation', w => w['ci.yml'].jobs.webadmin.concurrency = { group: 'fixture', queue: 'max' }],
  ['non-string workflow queue', w => w['ci.yml'].concurrency.queue = true],
  ['non-string job queue', w => w['ci.yml'].jobs.webadmin.concurrency = { group: 'fixture', queue: 100 }],
  ['production bypass', w => w['release.yml'].jobs.production.if = '${{ always() }}'],
  ['unvalidated production', w => w['release.yml'].jobs.production.needs = ['metadata', 'docker']],
  ['missing scan', w => w['release.yml'].jobs.candidates.steps.splice(w['release.yml'].jobs.candidates.steps.findIndex(s => s.uses?.startsWith('aquasecurity')), 1)],
  ['reusable cancellation collision', w => w['migration-validation.yml'].concurrency.group = '${{ github.workflow }}-${{ github.ref }}']]) {
  test(`rejects ${name}`, () => { const w = workflows(); mutate(w); assert.throws(() => validateWorkflows(w, inventory)); });
}
for (const id of inventory.filter(id => !['select', 'source-ignore-guard', 'dependencies'].includes(id))) {
  test(`rejects an ungated ${id} validation job`, () => {
    const w = workflows();
    delete w['ci.yml'].jobs[id].if;
    assert.throws(() => validateWorkflows(w, inventory), /own selector decision/);
  });
  test(`rejects ${id} using another job's selection`, () => {
    const w = workflows();
    w['ci.yml'].jobs[id].if = "${{ needs.select.result == 'success' && fromJSON(needs.select.outputs.plan).jobs['select'] }}";
    assert.throws(() => validateWorkflows(w, inventory), /own selector decision/);
  });
  test(`rejects ${id} without its selector dependency`, () => {
    const w = workflows();
    delete w['ci.yml'].jobs[id].needs;
    assert.throws(() => validateWorkflows(w, inventory), /own selector decision/);
  });
}
test('malformed YAML and duplicate keys fail parsing', () => {
  assert.throws(() => parseWorkflow('jobs: [unterminated'));
  assert.throws(() => parseWorkflow('name: first\nname: second\n'));
});
const actionlintConfiguration = JSON.parse(readFileSync('scripts/ci/actionlint-config.json', 'utf8'));
const binary = process.env.ACTIONLINT ?? resolve(`artifacts/tools/actionlint/bin/actionlint${process.platform === 'win32' ? '.exe' : ''}`);
const base = 'name: Fixture\non: push\njobs:\n  proof:\n    runs-on: ubuntu-latest\n    steps:\n      - run: echo okay\n';
const queue = 'concurrency:\n  group: fixture\n  cancel-in-progress: false\n  queue: max\n';
function lint(source, compatibility = true) {
  const ignore = compatibility && actionlintConfiguration.queueCompatibilityDiagnostic
    ? ['-ignore', actionlintConfiguration.queueCompatibilityDiagnostic] : [];
  const result = spawnSync(binary, ['-shellcheck=', '-pyflakes=', ...ignore, '-stdin-filename', 'fixture.yml', '-'],
    { input: source, encoding: 'utf8', timeout: 10_000 });
  assert.ifError(result.error);
  assert.equal(result.signal, null, 'actionlint must finish normally');
  assert.ok([0, 1].includes(result.status), `Unexpected actionlint exit: ${result.status}\n${result.stderr}`);
  return { status: result.status, diagnostics: result.stdout + result.stderr };
}

test('actionlint executes successfully on a valid workflow before negative checks', () => {
  assert.equal(lint(base).status, 0);
});

test('the shared queue compatibility rule accepts workflow and job queues only while needed', () => {
  for (const queueValue of ['max', 'single']) {
    const concurrency = queue.replace('queue: max', `queue: ${queueValue}`);
    for (const source of [base.replace('jobs:\n', concurrency + 'jobs:\n'),
      base.replace('    runs-on:', concurrency.trimEnd().split('\n').map(line => `    ${line}`).join('\n') + '\n    runs-on:')]) {
      const unfiltered = lint(source, false);
      if (actionlintConfiguration.queueCompatibilityDiagnostic) {
        assert.equal(unfiltered.status, 1, 'Remove the queue compatibility rule when actionlint supports it');
        assert.match(unfiltered.diagnostics, /unexpected key "queue" for "concurrency" section/);
      } else assert.equal(unfiltered.status, 0);
      assert.equal(lint(source).status, 0);
    }
  }
});

test('queue compatibility never hides other syntax, expression, or job-reference diagnostics', () => {
  const queued = base.replace('jobs:\n', queue + 'jobs:\n');
  for (const [invalid, diagnostic] of [
    [queued.replace('queue: max', 'queue: max\n  typo: value'), /unexpected key "typo"/],
    [queued.replace('echo okay', '${{ unknown.value }}'), /\[expression\]/],
    [queued.replace('    runs-on:', '    needs: nonexistent\n    runs-on:'), /\[job-needs\]/]]) {
    const result = lint(invalid);
    assert.equal(result.status, 1);
    assert.match(result.diagnostics, diagnostic);
  }
});
