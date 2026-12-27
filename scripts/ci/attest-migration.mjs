// Run manually on the operator host only. Signs the operator's witnessed
// result. Does not execute SQL, run a container or publish to GitHub.
import { createHash, createPrivateKey, sign } from 'node:crypto';
import { readFileSync, statSync } from 'node:fs';
import { isDeepStrictEqual } from 'node:util';
import { pathToFileURL } from 'node:url';
import { challengeFor, checkStatus, contextFor, statement } from './migration-receipt.mjs';
const sha256 = bytes => createHash('sha256').update(bytes).digest('hex');

export function attest({ challenge, grant, images, evidence, log, key, now = Date.now() }) {
  const expected = challengeFor({ ...images, state:'preflight', migrationSucceeded:false }, {
    GITHUB_REPOSITORY:'nickna/Conduit', GITHUB_EVENT_NAME:'push', RELEASE_SHA:grant.sha,
    GITHUB_REF:'refs/tags/' + grant.tag, GITHUB_RUN_ID:evidence.run, GITHUB_RUN_ATTEMPT:evidence.attempt,
  }, grant, challenge.issued);
  expected.nonce = evidence.nonce;
  if (typeof evidence.nonce !== 'string' || !/^[a-f0-9]{64}$/.test(evidence.nonce) || !Number.isSafeInteger(challenge.issued) ||
      !isDeepStrictEqual(challenge, expected) || now < challenge.issued || now >= challenge.expires)
    throw new Error('Unapproved or expired challenge');
  if (evidence.before !== grant.targetHash || evidence.after !== grant.targetHash ||
      evidence.preflight !== true || evidence.guardsVerified !== true || evidence.seedVerified !== true ||
      evidence.verifiedHistory !== true || evidence.exit !== 0 || evidence.admin !== expected.images[0] ||
      evidence.logHash !== sha256(log) || !/Migration completed successfully/.test(log) ||
      /Error seeding|seed(?:ing)? failed|migration failed|failed to release migration lock|fail:|crit:|skipping bus schema|no bus schema/i.test(log))
    throw new Error('Insufficient migration evidence');
  const signature = sign(null, statement(expected), key).toString('base64url');
  const status = { state:'success', context:contextFor(challenge), description:signature };
  checkStatus({...status, id:1, creator:{id:Number(grant.operatorId)}, created_at:new Date(now).toISOString()}, expected, grant, now);
  return status;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  try {
    const [, , challenge, grant, images, evidence, log, key] = process.argv;
    if (process.argv.length !== 8 || process.env.GITHUB_ACTIONS ||
        (process.platform !== 'win32' && (statSync(key).mode & 0o077))) throw new Error();
    const json = file => JSON.parse(readFileSync(file,'utf8'));
    console.log(JSON.stringify(attest({
      challenge: json(challenge), grant: json(grant), images: json(images), evidence: json(evidence),
      log: readFileSync(log,'utf8'), key: createPrivateKey(readFileSync(key)),
    })));
  } catch {
    console.error('Migration attestation refused. Check the protected operator inputs.');
    process.exitCode = 1;
  }
}
