import { createRequire } from 'node:module';
import { isDeepStrictEqual } from 'node:util';
const { parseDocument } = createRequire(new URL('../../tools/ci/package.json', import.meta.url))('yaml');
export function parseWorkflow(source) {
  const document = parseDocument(source, { uniqueKeys: true });
  if (document.errors.length) throw new Error(document.errors.map(e => e.message).join('\n'));
  return document.toJS();
}
const array = value => Array.isArray(value) ? value : value ? [value] : [];
function require(condition, message) { if (!condition) throw new Error(message); }
const managedRunners = [
  { arch: 'amd64', runner: 'ubuntu-24.04', platform: 'linux/amd64' },
  { arch: 'arm64', runner: 'ubuntu-24.04-arm', platform: 'linux/arm64' },
];
function requireManagedMatrix(job, name) {
  require(job['runs-on'] === '${{ matrix.runner }}' && job.strategy?.['fail-fast'] === false &&
    !job['continue-on-error'] && JSON.stringify(job.strategy?.matrix) === JSON.stringify({ include: managedRunners }),
    `${name}: require native amd64 and ARM64 validation without an optional matrix leg`);
}
function requireReleaseInputs(job, name, path) {
  const checkouts = job.steps.filter(s => s.uses?.startsWith('actions/checkout@'));
  const downloads = job.steps.filter(s => s.uses?.startsWith('actions/download-artifact@'));
  // Default checkout and artifact sources bind both halves of the handoff to this run.
  require(checkouts.length === 1 && downloads.length === 1 &&
    [checkouts[0], downloads[0]].every(s => s.if === undefined && !s['continue-on-error']) &&
    ['repository', 'ref', 'path'].every(k => checkouts[0].with?.[k] === undefined) &&
    isDeepStrictEqual(downloads[0].with, { name, path }),
    `Require the release checkout and this run's ${name} artifact`);
}
export function validateWorkflows(workflows, required) {
  for (const [name, workflow] of Object.entries(workflows)) {
    require(workflow.name && workflow.on && workflow.jobs, `${name}: missing workflow structure`);
    require(workflow.permissions?.contents === 'read', `${name}: default token must read contents`);
    for (const concurrency of [workflow.concurrency, ...Object.values(workflow.jobs).map(job => job.concurrency)]) {
      if (typeof concurrency !== 'object' || concurrency?.queue === undefined) continue;
      require(['max', 'single'].includes(concurrency.queue) && !(concurrency.queue === 'max' && concurrency['cancel-in-progress'] !== false),
        `${name}: unsupported queue or cancellation combination`);
    }
    for (const [id, job] of Object.entries(workflow.jobs)) {
      if (!job.uses) require(Number.isInteger(job['timeout-minutes']) && job['timeout-minutes'] > 0 && job['timeout-minutes'] <= 90,
        `${name}/${id}: missing bounded timeout`);
    }
  }
  require(array(workflows['native-aot.yml']?.on?.pull_request?.paths).includes('tools/ConduitLLM.HealthProbe/**'),
    'NativeAOT pull requests must explicitly include the packaged HealthProbe project');
  const pricingProof = array(workflows['native-aot.yml']?.jobs?.['publish-and-smoke']?.steps)
    .filter(step => step.uses === './.github/actions/run-tests' && step.with?.suite === 'native-persistence-parity');
  require(pricingProof.length === 1 && pricingProof[0].with?.project === 'Tests/ConduitLLM.IntegrationTests' &&
    pricingProof[0].with?.filter?.split('|').includes('FullyQualifiedName~FunctionCostCacheRedisTests'),
    'Shared persistence parity must retain the real Redis function pricing cache regressions');
  const ci = workflows['ci.yml'];
  const validationSteps = array(ci.jobs.validate.steps);
  require(validationSteps.some(s => s.uses === './.github/actions/run-tests' && s.with?.suite === 'core' &&
    s.with['core-inventories'] === 'true' && s.if === undefined && !s['continue-on-error']),
    'The core test suite must verify the functional, timing and lock inventories');
  const rdgCommands = ['Admin', 'Gateway'].map(service => `./scripts/test/verify-rdg.ps1 -Service ${service} -NoRestore`);
  require(rdgCommands.every(command => validationSteps.some(s => s.shell === 'pwsh' && s.if === undefined &&
    !s['continue-on-error'] && s.run === command)),
    'Core validation must retain both request-delegate generation guards');
  const packagedCheckout = array(ci.jobs.docker.steps).filter(step => step.uses?.startsWith('actions/checkout@'));
  require(packagedCheckout.length === 1 && packagedCheckout[0].with?.['persist-credentials'] === false,
    'Packaged builds must not retain checkout credentials for dependency/build steps');
  requireManagedMatrix(ci.jobs.docker, 'Packaged CI');
  const packagedBuilds = array(ci.jobs.docker.steps).filter(s => s.uses?.startsWith('docker/build-push-action@'));
  require(packagedBuilds.length === 3 && packagedBuilds.every(s => s.with?.platforms === '${{ matrix.platform }}' && s.with.load === true),
    'Packaged CI must load all three services for the selected native platform');
  const armContracts = array(ci.jobs.docker.steps).filter(s => s.uses === './.github/actions/run-tests');
  require(armContracts.some(s => s.if === "matrix.arch == 'arm64'" && s.with?.suite === 'managed-arm64-serialization' &&
    s.with?.project === 'Tests/ConduitLLM.SerializationTests/ConduitLLM.SerializationTests.csproj') &&
    armContracts.some(s => s.if === "matrix.arch == 'arm64'" && s.with?.suite === 'managed-arm64-openapi' && s.with?.filter === 'Component=OpenApi'),
    'Managed ARM64 must execute reflection-disabled serialization and OpenAPI contracts');
  require(armContracts.some(s => s.if === "matrix.arch == 'arm64'" &&
    !s['continue-on-error'] &&
    s.with?.suite === 'managed-arm64-duration-billing' &&
    s.with?.project === 'Tests/ConduitLLM.Tests/ConduitLLM.Tests.csproj' &&
    s.with?.filter === 'FullyQualifiedName~BillingDurationCompatibilityTests' &&
    s.with?.['no-build'] === 'true' && Number(s.with?.minimum) >= 39 &&
    !s.with?.['maximum-skips']), 'Managed ARM64 must execute exact duration billing contracts without a skip allowance');
  require(array(ci.jobs.docker.steps).some(s => s.if === "matrix.arch == 'arm64'" && s.shell === 'pwsh' &&
    !s['continue-on-error'] && rdgCommands.every(command => s.run?.split(/\r?\n/).includes(command))),
    'Managed ARM64 must retain both request-delegate generation guards');
  require(array(ci.jobs.docker.steps).some(s => s.run === 'node scripts/ci/container-smoke.mjs' &&
    s.env?.CI_CONTAINER_PLATFORM === '${{ matrix.platform }}'), 'Packaged smoke must verify actual native image architecture');
  for (const event of ['push', 'pull_request']) {
    for (const workflow of [ci, workflows['native-aot.yml']]) {
      const branches = workflow.on[event]?.branches;
      require(Array.isArray(branches) && branches.length === 1 && branches[0] === 'master',
        `${workflow.name}: ${event} must target only master`);
    }
    const trigger = ci.on[event];
    require(!trigger.paths && !trigger['paths-ignore'], `CI must validate all ${event} changes on master`);
  }
  const gate = ci.jobs.required;
  const alwaysJobs = ['select', 'source-ignore-guard', 'dependencies'];
  require(alwaysJobs.every(id => required.includes(id)) && new Set(required).size === required.length,
    'Required inventory must include the selector and unconditional policy guards exactly once');
  require(JSON.stringify(Object.keys(ci.jobs).sort()) === JSON.stringify([...required, 'required'].sort()),
    'Every CI job must belong to the protected validation inventory');
  for (const id of alwaysJobs) {
    require(ci.jobs[id]?.if === undefined && array(ci.jobs[id]?.needs).length === 0,
      `${id}: selection and policy guards must run independently on every change`);
  }
  const selector = ci.jobs.select;
  const selectorCheckout = array(selector.steps).filter(step => step.uses?.startsWith('actions/checkout@'));
  require(selectorCheckout.length === 1 && selectorCheckout[0].with?.['fetch-depth'] === 0 &&
    selector.outputs?.plan === '${{ steps.plan.outputs.plan }}' &&
    array(selector.steps).some(step => step.id === 'plan' && step.run === 'node scripts/ci/change-impact.mjs'),
    'Selector must classify complete Git history and publish its validated plan');
  require(array(selector.steps).some(step => step.uses?.startsWith('actions/upload-artifact@') &&
    step.if === 'always()' && step.with?.path === 'artifacts/ci-selection/plan.json' && step.with?.['if-no-files-found'] === 'error'),
    'Selector must retain its complete plan and selection reasons');
  for (const id of required.filter(id => !alwaysJobs.includes(id))) {
    require(JSON.stringify(array(ci.jobs[id]?.needs)) === JSON.stringify(['select']) &&
      ci.jobs[id]?.if === `\${{ needs.select.result == 'success' && fromJSON(needs.select.outputs.plan).jobs['${id}'] }}`,
      `${id}: validation must use its own selector decision after successful classification`);
  }
  const transportProof = array(ci.jobs['media-dispatch-integration'].steps)
    .filter(step => step.uses === './.github/actions/run-tests');
  require(transportProof.length === 1 &&
    transportProof[0].with?.project === 'Tests/ConduitLLM.IntegrationTests/ConduitLLM.IntegrationTests.csproj' &&
    transportProof[0].with?.filter === 'Component=MediaDispatch|FullyQualifiedName~FunctionProviderRetryTransportTests',
    'Media dispatch integration must retain both durable media and function provider transport regressions');
  const timingInput = ci.on.workflow_dispatch?.inputs?.measure_previous_scheduling;
  require(timingInput?.type === 'boolean' && timingInput.default === false &&
    ci.jobs['distributed-lock'].with?.repeat_policy_tests === "${{ github.event_name == 'workflow_dispatch' && inputs.measure_previous_scheduling }}",
    'Scheduling comparison must be opt-in and manual without changing ordinary validation');
  require(gate.name === 'CI required' && gate.if === '${{ always() }}', 'Aggregate must always report with its protected name');
  require(JSON.stringify([...array(gate.needs)].sort()) === JSON.stringify([...required].sort()) && required.every(id => ci.jobs[id]),
    'Aggregate dependency graph differs from required inventory');
  require(array(gate.steps).some(step => step.run === 'node scripts/ci/required-check.mjs' &&
    step.env?.CI_NEEDS === '${{ toJSON(needs) }}' && step.env?.CI_PLAN === '${{ needs.select.outputs.plan }}'),
    'Aggregate must verify every result against the successful selector plan');
  const codeql = workflows['codeql-analysis.yml'];
  require(ci.jobs.codeql.with?.languages === '${{ toJSON(fromJSON(needs.select.outputs.plan).codeqlLanguages) }}' &&
    codeql.on.workflow_call?.inputs?.languages?.type === 'string' &&
    codeql.on.workflow_call.inputs.languages.default === '["csharp","javascript"]',
    'CodeQL must receive the complete planned language inventory with a full standalone default');
  require(Object.hasOwn(codeql.on, 'workflow_dispatch') && !codeql.on.workflow_dispatch?.inputs,
    'Standalone CodeQL must support manual scans without branch or language overrides');
  require(codeql.on.schedule?.length > 0 &&
    codeql.jobs.analyze.strategy?.matrix?.language === '\${{ fromJSON(inputs.languages || \'["csharp","javascript"]\') }}' &&
    Object.keys(codeql.jobs.analyze.strategy.matrix).length === 1,
    'CodeQL language matrix must select exactly the plan and keep scheduled/manual scans full');
  require(array(codeql.jobs.analyze.steps).some(step => step.uses?.startsWith('github/codeql-action/init@') &&
    step.with?.['build-mode'] === "${{ matrix.language == 'csharp' && 'manual' || 'none' }}"),
    'CodeQL C# analysis must retain its instrumented manual build');
  const release = workflows['release.yml'];
  const production = release.jobs.production, candidates = release.jobs.candidates;
  const build = release.jobs.docker, indexes = release.jobs.images;
  const buildMatrix = {
    service: ['webadmin', 'http', 'admin'], arch: ['amd64', 'arm64'],
    include: [
      { service: 'webadmin', context: '.', dockerfile: 'WebAdmin/Dockerfile' },
      { service: 'http', context: '.', dockerfile: 'Services/ConduitLLM.Gateway/Dockerfile' },
      { service: 'admin', context: '.', dockerfile: 'Services/ConduitLLM.Admin/Dockerfile' },
      ...managedRunners,
    ],
  };
  require(build['runs-on'] === '${{ matrix.runner }}' && build.strategy?.['fail-fast'] === false && !build['continue-on-error'] &&
    JSON.stringify(build.strategy?.matrix) === JSON.stringify(buildMatrix), 'Release must build all six managed service/platform children natively');
  require(array(build.steps).some(s => s.uses?.startsWith('docker/build-push-action@') && s.with?.platforms === '${{ matrix.platform }}') &&
    array(build.steps).some(s => s.run?.includes('managed-platforms.mjs record') && s.env?.PLATFORM === '${{ matrix.platform }}'),
    'Release must record actual immutable platform children');
  require(indexes && !indexes.if && !indexes['continue-on-error'] &&
    ['metadata', 'docker'].every(id => array(indexes.needs).includes(id)) &&
    array(indexes.steps).some(s => s.run?.includes('managed-platforms.mjs assemble')),
    'Managed index assembly must wait for every child build');
  requireManagedMatrix(candidates, 'Release candidates');
  requireReleaseInputs(candidates, 'managed-indexes', 'artifacts/managed-indexes');
  require(array(candidates.needs).includes('images') && array(candidates.steps).some(s => s.id === 'images' &&
    s.run?.includes('managed-platforms.mjs select') && s.env?.PLATFORM === '${{ matrix.platform }}'),
    'Candidate proof must bind and select the exact index child for each platform');
  require(array(candidates.steps).some(s => s.run === 'node scripts/ci/container-smoke.mjs' &&
    s.env?.CI_CONTAINER_PLATFORM === '${{ matrix.platform }}'), 'Candidate smoke must verify actual native image architecture');
  const validatedSet = array(candidates.steps).filter(s => s.with?.name === 'validated-image-set');
  require(validatedSet.length === 1 && validatedSet[0].if === "matrix.arch == 'amd64'" &&
    validatedSet[0].uses?.startsWith('actions/upload-artifact@') && !validatedSet[0]['continue-on-error'] &&
    validatedSet[0].with['if-no-files-found'] === 'error' &&
    validatedSet[0].with.path === 'artifacts/release/image-set.json', 'Publish one canonical index set while production waits for both candidate legs');
  require(production?.concurrency?.group === 'conduit-production-release' && production.concurrency['cancel-in-progress'] === false && production.concurrency.queue === 'max',
    'Production must serialize across tags without cancelling a running release');
  require(production.environment === 'production' && !production.if && array(production.needs).includes('candidates') &&
    array(production.needs).includes('metadata'), 'Production must require successful validated candidates and exact-SHA metadata');
  require(!candidates.if && ['metadata', 'docker'].every(id => array(candidates.needs).includes(id)), 'Candidate proof must require complete builds');
  requireReleaseInputs(production, 'validated-image-set', 'artifacts/release');
  const steps = production.steps, scripts = steps.filter(s => s.run !== undefined);
  const [preflight, proof] = scripts;
  require(production['runs-on'] === 'ubuntu-latest' && !production['continue-on-error'] &&
    production.permissions?.statuses === 'read' && scripts.length === 2 &&
    JSON.stringify(steps.map(s => s.uses?.split('@')[0] ?? 'run')) === JSON.stringify([
      'actions/checkout','actions/download-artifact','docker/setup-buildx-action','docker/login-action',
      'run','run','softprops/action-gh-release','actions/upload-artifact']) &&
    steps[0].with?.['persist-credentials'] === false &&
    preflight.run === 'node scripts/ci/release-images.mjs preflight artifacts/release/image-set.json artifacts/release/promotion-ledger.json' &&
    proof.run === 'node scripts/ci/release-images.mjs verified-promotion artifacts/release/promotion-ledger.json' &&
    steps.indexOf(proof) === steps.indexOf(preflight) + 1 &&
    scripts.every(s => s.if === undefined && s['continue-on-error'] === undefined && s.shell === undefined) &&
    !preflight.env && Object.keys(proof.env ?? {}).length === 3 &&
    proof.env.GH_TOKEN === '${{ github.token }}' && proof.env.RELEASE_SHA === '${{ needs.metadata.outputs.commit_sha }}' &&
    proof.env.MIGRATION_GRANT === '${{ vars.CONDUIT_MIGRATION_GRANT }}' &&
    !JSON.stringify(production).includes('CONDUIT_RELEASE_DATABASE_URL'),
    'Require serialized registry preflight, mandatory operator proof and promotion of the exact candidate set');
  const [publish, retain] = steps.slice(-2);
  require(publish.if === undefined && !publish['continue-on-error'] &&
    publish.with?.repository === undefined && publish.with?.tag_name === undefined &&
    isDeepStrictEqual(publish.with?.files?.trim().split(/[,\n]/).map(file => file.trim()).sort(),
      ['artifacts/release/image-set.json', 'artifacts/release/promotion-ledger.json']),
    'Publish the verified image set and migration ledger on the release tag');
  require(retain.if === 'always()' && !retain['continue-on-error'] &&
    retain.with?.name === 'production-promotion-ledger' && retain.with.path === 'artifacts/release',
    'Retain the production recovery ledger even after a failed promotion');
  const scans = candidates.steps.filter(s => s.uses?.startsWith('aquasecurity/trivy-action@'));
  require(scans.length === 3 && scans.every(s => /^\$\{\{ steps\.images\.outputs\.(admin|http|webadmin) \}\}$/.test(s.with['image-ref'])),
    'Scan all three immutable candidate identities');
  require(candidates.steps.some(s => s.run?.includes('security-check.mjs image')), 'Candidate security policy must block production');
  for (const file of ['migration-validation.yml', 'distributed-lock.yml', 'codeql-analysis.yml']) {
    const workflow = workflows[file];
    require(workflow.on.workflow_call !== undefined, `${file}: required reusable entrypoint missing`);
    require(workflow.concurrency?.group && !workflow.concurrency.group.includes('github.workflow'), `${file}: reusable concurrency collides with its caller`);
  }
  return { workflows: Object.keys(workflows).length, requiredJobs: required.length };
}
