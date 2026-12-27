import { execFileSync } from 'node:child_process';
import { readFileSync, writeFileSync, mkdirSync } from 'node:fs';
import { dirname } from 'node:path';
import { missingManifest, preflight } from './image-promotion.mjs';
import { recoverPromotion, verifiedPromotion } from './migration-receipt.mjs';

const [command, ...args] = process.argv.slice(2);
const read = path => JSON.parse(readFileSync(path, 'utf8'));
const save = (path, value) => { mkdirSync(dirname(path), { recursive: true }); writeFileSync(path, JSON.stringify(value, null, 2) + '\n'); };
function docker(args) { return execFileSync('docker', args, { encoding: 'utf8', timeout: 180_000, stdio: ['ignore', 'pipe', 'pipe'] }).trim(); }
const registry = {
  async digest(ref) {
    try { return JSON.parse(docker(['buildx', 'imagetools', 'inspect', ref, '--format', '{{json .Manifest}}'])).digest; }
    catch (error) {
      if (missingManifest(ref, error.stderr?.toString() ?? '')) return null;
      throw error; // Authentication, network and registry errors are never treated as missing tags.
    }
  },
  async labels(ref) {
    docker(['pull', ref]);
    return JSON.parse(docker(['image', 'inspect', ref, '--format', '{{json .Config.Labels}}'])) ?? {};
  },
  async copy(source, target) { docker(['buildx', 'imagetools', 'create', '--prefer-index=false', '--tag', target, source]); }
};
if (command === 'preflight' && args.length === 2) {
  const [input, output] = args;
  save(output, await preflight(read(input), registry));
} else if (command === 'verified-promotion' && process.env.GITHUB_ACTIONS === 'true' && args.length === 1) {
  const [input] = args;
  await verifiedPromotion(read(input), registry, ledger => save(input, ledger));
} else if (command === 'recover' && !process.env.GITHUB_ACTIONS && args.length === 4) {
  const [ledger, grant, run, attempt] = args;
  await recoverPromotion(read(ledger), read(grant), run, attempt, registry, value => save(ledger, value));
} else throw new Error('Expected preflight, protected verified-promotion or local recover LEDGER GRANT RUN_ID ATTEMPT');
