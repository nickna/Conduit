import { createHash, createPublicKey, randomBytes, verify } from 'node:crypto';
import { setTimeout as sleep } from 'node:timers/promises';
import { isDeepStrictEqual } from 'node:util';
import { imageSet, promote, services } from './image-promotion.mjs';

const repository = 'nickna/Conduit';
const positive = value => typeof value === 'string' && /^[1-9][0-9]{0,18}$/.test(value);
const fingerprint = ({operatorId,key,tag,sha,targetHash,expires}) =>
  createHash('sha256').update(JSON.stringify([operatorId,key,tag,sha,targetHash,expires])).digest('hex');
const lifetime = 20 * 60_000;

export function validateGrant(grant, now) {
  if (!positive(grant.operatorId) || !Number.isSafeInteger(Number(grant.operatorId)) ||
      typeof grant.sha !== 'string' || !/^[a-f0-9]{40}$/.test(grant.sha) ||
      typeof grant.key !== 'string' || typeof grant.targetHash !== 'string' ||
      !/^[a-f0-9]{64}$/.test(grant.targetHash) || !Number.isSafeInteger(grant.expires) ||
      grant.expires <= now || grant.expires > now + 6 * 3600_000) throw new Error('Invalid or expired production grant');
  const key = createPublicKey({format: 'der', type: 'spki', key: Buffer.from(grant.key, 'base64url')});
  if (key.asymmetricKeyType !== 'ed25519' || key.export({format:'der',type:'spki'}).toString('base64url') !== grant.key)
    throw new Error('Expected one Ed25519 verification key');
  return key;
}

// Bind rollback destinations as well as the new images. Serialize in service
// order so that reformatting a JSON file does not change the statement.
function channelDigests(values) {
  const entries = services.map(service => [service, values?.[service]]);
  if (Object.keys(values ?? {}).length !== services.length || entries.some(([, digest]) => digest !== null &&
      (typeof digest !== 'string' || !/^sha256:[a-f0-9]{64}$/.test(digest))))
    throw new Error('Incomplete channel baseline');
  return Object.fromEntries(entries);
}

// Only public release coordinates and a salted commitment go to the job log.
export function challengeFor(ledger, env, grant, now = Date.now()) {
  validateGrant(grant, now);
  if (!Number.isSafeInteger(now) || grant.expires < now + lifetime)
    throw new Error('Production grant must cover the full migration window');
  const set = imageSet(ledger.images);
  const tag = 'v' + set.version;
  if (ledger.state !== 'preflight' || ledger.migrationSucceeded !== false ||
      ledger.images.some((image, index) => image.service !== services[index]) ||
      set.sha !== ledger.sha || set.channel !== ledger.channel || set.version !== ledger.version ||
      set.sha !== grant.sha || tag !== grant.tag || set.sha !== env.RELEASE_SHA ||
      env.GITHUB_REF !== 'refs/tags/' + tag || env.GITHUB_REPOSITORY !== repository ||
      env.GITHUB_EVENT_NAME !== 'push' || !positive(env.GITHUB_RUN_ID) || !positive(env.GITHUB_RUN_ATTEMPT))
    throw new Error('Wrong release, source or run');
  return {
    purpose: 'conduit-private-migration-v1', repository, tag, sha: set.sha,
    run: env.GITHUB_RUN_ID, attempt: env.GITHUB_RUN_ATTEMPT,
    issued: now, expires: now + lifetime,
    nonce: randomBytes(32).toString('hex'), grantHash: fingerprint(grant),
    images: set.images.map(i => i.image + '@' + i.digest),
    previous: channelDigests(ledger.previous),
    ...(set.channel === 'beta' ? {latestBefore: channelDigests(ledger.latestBefore)} : {}),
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
  if (!Number.isSafeInteger(now) || now < challenge.issued || now >= challenge.expires || challenge.grantHash !== fingerprint(grant) ||
      !Number.isSafeInteger(status.id) || status.id <= 0 || status.context !== contextFor(challenge) || status.state !== 'success' ||
      !Number.isSafeInteger(status.creator?.id) || String(status.creator.id) !== grant.operatorId ||
      typeof status.created_at !== 'string' || !Number.isFinite(issued) ||
      issued + 2000 < challenge.issued || issued > now + 5000 || issued >= challenge.expires ||
      typeof text !== 'string' || !/^[A-Za-z0-9_-]{86}$/.test(text)) throw new Error('Invalid migration receipt');
  const signature = Buffer.from(text, 'base64url');
  if (signature.toString('base64url') !== text || !verify(null, statement(challenge), key, signature))
    throw new Error('Migration signature rejected');
}

async function readStatuses(sha, token, since) {
  const url = 'https://api.github.com/repos/' + repository + '/commits/' + sha + '/statuses?per_page=100';
  const signal = AbortSignal.timeout(10_000);
  const statuses = [];
  for (let page = 1; ; ++page) {
    const response = await fetch(page === 1 ? url : url + '&page=' + page, {
      headers: {Authorization: 'Bearer ' + token, Accept: 'application/vnd.github+json'},
      signal, redirect: 'error',
    });
    if (!response.ok) throw new Error('Cannot verify operator status');
    const rows = await response.json();
    if (!Array.isArray(rows) || rows.some(row => typeof row?.context !== 'string'))
      throw new Error('Unexpected commit status response');
    statuses.push(...rows);
    // GitHub returns newest first. Never forward the token to a Link URL.
    if (!response.headers.get('link')?.includes('rel="next"') ||
        Date.parse(rows.at(-1)?.created_at) < since - 2000) return statuses;
  }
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
  // Verify the token and API before inviting the operator to touch the database.
  const probe = await list(challenge.sha, env.GH_TOKEN, challenge.issued);
  if (!Array.isArray(probe) || clock() >= challenge.expires || probe.some(s => s.context === contextFor(challenge)))
    throw new Error('Cannot establish a fresh receipt window');
  announce('Public migration challenge ' + JSON.stringify(challenge));
  while (clock() < challenge.expires) {
    const matches = (await list(challenge.sha, env.GH_TOKEN, challenge.issued)).filter(s => s.context === contextFor(challenge));
    if (matches.length > 1) throw new Error('Ambiguous migration receipts');
    if (!matches.length) { await wait(15_000); continue; }
    const status = matches[0];
    const verifiedAt = clock();
    checkStatus(status, challenge, grant, verifiedAt);
    ledger.migrationReceipt = {
      challenge, signature: status.description, statusId: status.id,
      creatorId: status.creator.id, createdAt: status.created_at, verifiedAt,
    };
    ledger.migrationSucceeded = true;
    save(ledger);
    announce('Verified migration receipt ' + JSON.stringify(ledger.migrationReceipt));
    return promote(ledger, registry, save);
  }
  throw new Error('No verified operator receipt during the release window');
}

// Recheck the original run's signed record at its recorded verification time.
// A historical receipt can only finish a partial publication of that exact set.
export async function recoverPromotion(ledger, grant, run, attempt, registry, save) {
  if (!['promoting', 'recovery-required'].includes(ledger.state) || !ledger.migrationReceipt)
    throw new Error('Recovery requires a partial promotion and its signed receipt');
  const {challenge, signature, statusId, creatorId, createdAt, verifiedAt} = ledger.migrationReceipt;
  if (!Number.isSafeInteger(verifiedAt) || !Number.isSafeInteger(challenge.issued) ||
      typeof challenge.nonce !== 'string' || !/^[a-f0-9]{64}$/.test(challenge.nonce))
    throw new Error('Incomplete recovery evidence');
  const expected = challengeFor({...ledger, state:'preflight', migrationSucceeded:false}, {
    GITHUB_REPOSITORY:repository, GITHUB_EVENT_NAME:'push', GITHUB_REF:'refs/tags/' + grant.tag,
    RELEASE_SHA:grant.sha, GITHUB_RUN_ID:run, GITHUB_RUN_ATTEMPT:attempt,
  }, grant, challenge.issued);
  expected.nonce = challenge.nonce;
  if (!isDeepStrictEqual(challenge, expected)) throw new Error('Receipt does not match the failed release');
  checkStatus({
    state:'success', context:contextFor(expected), creator:{id:creatorId},
    created_at:createdAt, description:signature, id:statusId,
  }, expected, grant, verifiedAt);
  // Promotion writes immutable version tags before it moves any channel.
  const first = ledger.images[0];
  if (await registry.digest(first.image + ':' + ledger.version) !== first.digest)
    throw new Error('No matching first publication. Rerun the protected job.');
  ledger.migrationSucceeded = true;
  return promote(ledger, registry, save);
}
