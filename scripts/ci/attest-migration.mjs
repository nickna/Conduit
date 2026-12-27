// Run manually on the operator host only. Signs the operator's witnessed
// result. Does not execute SQL, run a container or publish to GitHub.
import { createHash, createPrivateKey, createPublicKey, sign } from 'node:crypto';
import { closeSync, constants, fstatSync, lstatSync, openSync, readFileSync } from 'node:fs';
import { isDeepStrictEqual, stripVTControlCharacters } from 'node:util';
import { pathToFileURL } from 'node:url';
import { challengeFor, checkStatus, contextFor, statement } from './migration-receipt.mjs';
const sha256 = bytes => createHash('sha256').update(bytes).digest('hex');

function validatedAttempt({ challenge, grant, images, evidence, key }, now) {
  const expected = challengeFor({
    ...images, previous: challenge.previous, latestBefore: challenge.latestBefore,
    state:'preflight', migrationSucceeded:false,
  }, {
    GITHUB_REPOSITORY:'nickna/Conduit', GITHUB_EVENT_NAME:'push', RELEASE_SHA:grant.sha,
    GITHUB_REF:'refs/tags/' + grant.tag, GITHUB_RUN_ID:evidence.run, GITHUB_RUN_ATTEMPT:evidence.attempt,
  }, grant, challenge.issued);
  expected.nonce = evidence.nonce;
  if (typeof evidence.nonce !== 'string' || !/^[a-f0-9]{64}$/.test(evidence.nonce) || !Number.isSafeInteger(challenge.issued) ||
      !isDeepStrictEqual(challenge, expected) || !Number.isSafeInteger(now) || now < challenge.issued || now >= challenge.expires)
    throw new Error('Unapproved or expired challenge');
  if (evidence.before !== grant.targetHash || evidence.preflight !== true || evidence.admin !== expected.images[0] ||
      key.type !== 'private' || createPublicKey(key).export({format:'der', type:'spki'}).toString('base64url') !== grant.key)
    throw new Error('Operator preflight mismatch');
  return expected;
}

export function checkPreflight(request) {
  const now = request.now ?? Date.now();
  const expected = validatedAttempt(request, now);
  if (expected.expires - now < 15 * 60_000) throw new Error('Insufficient migration time remaining');
}

// The standalone migrator runs SimpleMigrationService once. Check its instance
// and milestones before accepting the final success from MigrationRunner.
function completeLog(log, hash) {
  const bytes = Buffer.from(log);
  if (hash !== sha256(bytes)) return false;
  const text = stripVTControlCharacters(new TextDecoder('utf-8', {fatal:true}).decode(bytes));
  if (/Error seeding|seed(?:ing)? failed|migration failed|failed to release migration lock|fail:|crit:|skipping bus schema|no bus schema|none is marked as default/i.test(text))
    return false;
  let instance;
  const events = [];
  for (const line of text.split(/\r?\n/)) {
    const message = line.trim();
    if (message === 'Migration completed successfully') events.push('finished');
    const match = /^\[([a-f0-9]{8})\] (.+)$/.exec(message);
    if (!match) continue;
    const [, id, event] = match;
    instance ??= id;
    if (instance !== id) return false;
    if (event === 'Starting database migration') events.push('start');
    if (/^Acquiring migration advisory lock \(.*timeout 600s\)$/.test(event)) events.push('acquiring');
    if (event === 'Acquired migration lock') events.push('locked');
    if (event === 'No pending migrations (another instance may have applied them)') events.push('current');
    if (/^Applying [1-9]\d* pending migration\(s\), starting with \S+$/.test(event)) events.push('applying');
    if (event === 'Migrations completed successfully') events.push('applied');
  }
  return ['start acquiring locked current finished', 'start acquiring locked applying applied finished'].includes(events.join(' '));
}

export function attest(request) {
  const { challenge, grant, evidence, log, key, now = Date.now() } = request;
  const expected = validatedAttempt(request, now);
  if (evidence.after !== grant.targetHash || evidence.guardsVerified !== true || evidence.seedVerified !== true ||
      evidence.verifiedHistory !== true || evidence.exit !== 0 || !completeLog(log, evidence.logHash))
    throw new Error('Insufficient migration evidence');
  const signature = sign(null, statement(expected), key).toString('base64url');
  const status = { state:'success', context:contextFor(challenge), description:signature };
  checkStatus({...status, id:1, creator:{id:Number(grant.operatorId)}, created_at:new Date(now).toISOString()}, expected, grant, now);
  return status;
}

function readOperatorKey(path) {
  // Validate and read one descriptor even if the path changes during signing.
  const flags = constants.O_RDONLY | (constants.O_NOFOLLOW ?? 0) | (constants.O_NONBLOCK ?? 0);
  const fd = openSync(path, flags);
  try {
    const file = fstatSync(fd, {bigint:true});
    if (!file.isFile() || (process.platform !== 'win32' && (file.mode & 0o077n))) throw new Error();
    if (constants.O_NOFOLLOW === undefined) {
      // Windows lacks O_NOFOLLOW. Also require a direct path to the open file.
      const entry = lstatSync(path, {bigint:true});
      if (!entry.isFile() || entry.dev !== file.dev || entry.ino !== file.ino) throw new Error();
    }
    return createPrivateKey(readFileSync(fd));
  } finally {
    closeSync(fd);
  }
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  try {
    if (process.argv.length !== 8 || process.env.GITHUB_ACTIONS) throw new Error();
    const checking = process.argv[2] === 'check';
    const [challenge, grant, images, evidence, log] = process.argv.slice(checking ? 3 : 2, -1);
    const json = file => JSON.parse(readFileSync(file,'utf8'));
    const request = {
      challenge: json(challenge), grant: json(grant), images: json(images), evidence: json(evidence),
      key: readOperatorKey(process.argv.at(-1)),
    };
    if (checking) {
      checkPreflight(request);
      console.log('PASS private migration preflight');
    } else {
      console.log(JSON.stringify(attest({ ...request, log: readFileSync(log) })));
    }
  } catch {
    console.error('Migration attestation refused. Check the protected operator inputs.');
    process.exitCode = 1;
  }
}
