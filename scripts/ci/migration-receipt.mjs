import { createHash, createPublicKey, randomBytes, verify } from 'node:crypto';
import { setTimeout as sleep } from 'node:timers/promises';
import { imageSet, promote } from './image-promotion.mjs';

const repository = 'nickna/Conduit';
const positive = value => typeof value === 'string' && /^[1-9][0-9]{0,18}$/.test(value);
const fingerprint = ({operatorId,key,tag,sha,targetHash,expires}) =>
  createHash('sha256').update(JSON.stringify([operatorId,key,tag,sha,targetHash,expires])).digest('hex');
const lifetime = 20 * 60_000;

export function validateGrant(grant, now) {
  if (!positive(grant.operatorId) || !/^[a-f0-9]{40}$/.test(grant.sha) ||
      typeof grant.key !== 'string' || typeof grant.targetHash !== 'string' ||
      !/^[a-f0-9]{64}$/.test(grant.targetHash) || !Number.isSafeInteger(grant.expires) ||
      grant.expires <= now || grant.expires > now + 6 * 3600_000) throw new Error('Invalid or expired production grant');
  const key = createPublicKey({format: 'der', type: 'spki', key: Buffer.from(grant.key, 'base64url')});
  if (key.asymmetricKeyType !== 'ed25519' || key.export({format:'der',type:'spki'}).toString('base64url') !== grant.key)
    throw new Error('Expected one Ed25519 verification key');
  return key;
}

// Only public release coordinates and a salted commitment go to the job log.
export function challengeFor(ledger, env, grant, now = Date.now()) {
  validateGrant(grant, now);
  const set = imageSet(ledger.images);
  const tag = 'v' + set.version;
  if (ledger.state !== 'preflight' || ledger.migrationSucceeded !== false ||
      set.sha !== ledger.sha || set.channel !== ledger.channel || set.version !== ledger.version ||
      set.sha !== grant.sha || tag !== grant.tag || set.sha !== env.RELEASE_SHA ||
      env.GITHUB_REF !== 'refs/tags/' + tag || env.GITHUB_REPOSITORY !== repository ||
      env.GITHUB_EVENT_NAME !== 'push' || !positive(env.GITHUB_RUN_ID) || !positive(env.GITHUB_RUN_ATTEMPT))
    throw new Error('Wrong release, source or run');
  return {
    purpose: 'conduit-private-migration-v1', repository, tag, sha: set.sha,
    run: env.GITHUB_RUN_ID, attempt: env.GITHUB_RUN_ATTEMPT,
    issued: now, expires: Math.min(now + lifetime, grant.expires),
    nonce: randomBytes(32).toString('hex'), grantHash: fingerprint(grant),
    images: set.images.map(i => i.image + '@' + i.digest),
  };
}

export const contextFor = c => 'conduit/migration/' + c.run + '/' + c.attempt + '/' + c.nonce;
export const statement = c => Buffer.from(JSON.stringify({
  challenge: c, migrator: '/app/migrator/ConduitLLM.Migrator.dll', exit: 0,
  targetVerified: true, seedVerified: true, schemaVerified: true, guardsVerified: true,
}));

export function checkStatus(status, challenge, grant, now) {
  const key = validateGrant(grant, now);
  const issued = Date.parse(status.created_at);
  const text = status.description;
  if (now < challenge.issued || now >= challenge.expires || challenge.grantHash !== fingerprint(grant) ||
      !Number.isSafeInteger(status.id) || status.id <= 0 || status.context !== contextFor(challenge) || status.state !== 'success' ||
      !Number.isSafeInteger(status.creator?.id) || String(status.creator.id) !== grant.operatorId ||
      !Number.isFinite(issued) || issued + 2000 < challenge.issued || issued > now + 5000 ||
      typeof text !== 'string' || !/^[A-Za-z0-9_-]{86}$/.test(text)) throw new Error('Invalid migration receipt');
  const signature = Buffer.from(text, 'base64url');
  if (signature.toString('base64url') !== text || !verify(null, statement(challenge), key, signature))
    throw new Error('Migration signature rejected');
}

async function readStatuses(sha, token) {
  const response = await fetch('https://api.github.com/repos/' + repository + '/commits/' + sha + '/statuses?per_page=100', {
    headers: {Authorization: 'Bearer ' + token, Accept: 'application/vnd.github+json'},
    signal: AbortSignal.timeout(10_000), redirect: 'error',
  });
  if (!response.ok) throw new Error('Cannot verify operator status');
  return response.json();
}

// Keep one nonce and one in-memory ledger until verification and promotion.
// No receipt file, workflow input or manual success bit can authorize this job.
export async function verifiedPromotion(ledger, registry, save, {
  env = process.env, clock = Date.now, list = readStatuses, announce = console.log, wait = sleep,
} = {}) {
  if (!env.GH_TOKEN) throw new Error('Missing status read token');
  let grant;
  try { grant = JSON.parse(env.MIGRATION_GRANT); } catch { throw new Error('Missing production grant'); }
  const challenge = challengeFor(ledger, env, grant, clock());
  announce('Public migration challenge ' + JSON.stringify(challenge));
  while (clock() < challenge.expires) {
    const matches = (await list(challenge.sha, env.GH_TOKEN)).filter(s => s.context === contextFor(challenge));
    if (matches.length > 1) throw new Error('Ambiguous migration receipts');
    if (!matches.length) { await wait(15_000); continue; }
    const status = matches[0];
    checkStatus(status, challenge, grant, clock());
    ledger.migrationReceipt = {challenge, signature: status.description, statusId: status.id};
    ledger.migrationSucceeded = true;
    save(ledger);
    return promote(ledger, registry, save);
  }
  throw new Error('No verified operator receipt during the release window');
}
