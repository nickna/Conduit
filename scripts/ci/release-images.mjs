import { execFileSync } from 'node:child_process';
import { readFileSync, writeFileSync, mkdirSync } from 'node:fs';
import { dirname } from 'node:path';
import { missingManifest, preflight, promote } from './image-promotion.mjs';
import { verifiedPromotion } from './migration-receipt.mjs';

const [command, input, output] = process.argv.slice(2);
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
if (command === 'preflight') {
  save(output, await preflight(read(input), registry));
} else if (command === 'verified-promotion') {
  await verifiedPromotion(read(input), registry, ledger => save(input, ledger));
} else if (process.env.GITHUB_ACTIONS) {
  throw new Error('Manual recovery commands are unavailable in Actions');
} else if (command === 'migrated') {
  const ledger = read(input); ledger.migrationSucceeded = true; save(input, ledger);
} else if (command === 'promote' || command === 'recover') {
  await promote(read(input), registry, ledger => save(input, ledger));
} else throw new Error('Expected preflight, verified-promotion or a local recovery command');
