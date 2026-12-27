import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createHash, generateKeyPairSync } from 'node:crypto';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { imageSet, services } from './image-promotion.mjs';
import { attest } from './attest-migration.mjs';
import { challengeFor, checkStatus, recoverPromotion, verifiedPromotion } from './migration-receipt.mjs';
const { privateKey: key, publicKey } = generateKeyPairSync('ed25519');
const now = 2_000_000_000_000, sha = '1'.repeat(40), version = '1.2.3';
const grant = {
  operatorId:'42', key:publicKey.export({format:'der',type:'spki'}).toString('base64url'),
  tag:'v' + version, sha, targetHash:'a'.repeat(64), expires:now + 3600_000,
};
const env = {
  GITHUB_REPOSITORY:'nickna/Conduit', GITHUB_EVENT_NAME:'push', GITHUB_RUN_ID:'101', GITHUB_RUN_ATTEMPT:'2',
  GITHUB_REF:'refs/tags/v1.2.3', RELEASE_SHA:sha, GH_TOKEN:'test', MIGRATION_GRANT:JSON.stringify(grant),
};
const images = imageSet(services.map((service,i) => ({
  service, sha, version, image:'ghcr.io/nickna/conduit-' + service, digest:'sha256:' + String(i).repeat(64),
})));
const preflight = () => ({...images, migrationSucceeded:false, state:'preflight', events:[],
  previous:{ admin:null, http:null, webadmin:null }});
const challenge = challengeFor(preflight(), env, grant, now);
const log = [
  '[1234abcd] Starting database migration',
  '[1234abcd] Acquiring migration advisory lock (blocks if another instance is migrating; timeout 600s)',
  '[1234abcd] Acquired migration lock',
  '[1234abcd] No pending migrations (another instance may have applied them)',
  'Migration completed successfully',
].join('\n') + '\n';
function witnessed(c = challenge, output = log) {
  return { challenge:c, grant, images, key, now, log:output, evidence: {
    run:'101', attempt:'2', nonce:c.nonce, admin:c.images[0], before:grant.targetHash, after:grant.targetHash,
    exit:0, seedVerified:true, preflight:true, verifiedHistory:true, guardsVerified:true,
    logHash:createHash('sha256').update(output).digest('hex'),
  }};
}
function status(c = challenge) {
  return { ...attest(witnessed(c)), creator:{id:42}, id:123, created_at:new Date(now).toISOString() };
}
test('accept the signed single-attempt operator record, reject altered identity or stale evidence', () => {
  const proof = status();
  checkStatus(proof, challenge, grant, now);
  checkStatus(status(Object.fromEntries(Object.entries(challenge).reverse())), challenge, grant, now);
  for (const change of [{attempt:'3'},{run:'100'},{nonce:'f'.repeat(64)},{sha:'e'.repeat(40)},
    {tag:'v1.2.4'},{images:[...challenge.images].reverse()},{repository:'wrong/repo'}]) {
    assert.throws(() => checkStatus(proof, {...challenge,...change}, grant, now));
  }
  const tampered = (proof.description[0] === 'A' ? 'B':'A') + proof.description.slice(1);
  for (const change of [{creator:{id:43}}, {description:tampered}, {description:''}, {state:'pending'},
    {context:'ci'}, {created_at:new Date(now-10000).toISOString()}]) {
    assert.throws(() => checkStatus({...proof,...change},challenge,grant,now));
  }
  assert.throws(() => checkStatus(proof, challenge, grant, challenge.expires));
  assert.throws(() => checkStatus(proof, challenge, {...grant,targetHash:'b'.repeat(64)}, now));
  assert.throws(() => checkStatus(proof, challenge, {...grant,expires:now}, now));
  assert.throws(() => checkStatus(proof, challengeFor(preflight(),env,grant,now), grant, now));
});
test('operator rejects changed digest, wrong target, unverified seed, failed run and mismatched signer', () => {
  for (const change of [{exit:1}, {attempt:'1'}, {run:'9'}, {nonce:'x'}, {before:'x'}, {after:'x'},
    {admin:challenge.images[1]}, {preflight:false}, {guardsVerified:false}, {verifiedHistory:false},
    {seedVerified:false}, {logHash:'x'}]) {
    assert.throws(() => attest({...witnessed(), evidence:{...witnessed().evidence, ...change}}));
  }
  for (const output of ['', 'Error seeding default data - application will continue\n' + log,
    'fail: service\n' + log, 'skipping bus schema provisioning\n' + log]) {
    assert.throws(() => attest(witnessed(challenge,output)));
  }
  const altered = structuredClone(images);
  altered.images[0].digest = 'sha256:' + 'a'.repeat(64);
  assert.throws(() => attest({...witnessed(),images:altered}));
  assert.throws(() => attest({...witnessed(),key:generateKeyPairSync('ed25519').privateKey}));
});
test('no authorization for forks, non-tags, different release, missing or long-lived grants or imported success', () => {
  for (const change of [{GITHUB_REPOSITORY:'other/repo'}, {GITHUB_REF:'refs/heads/master'},
    {GITHUB_EVENT_NAME:'workflow_dispatch'}, {RELEASE_SHA:'c'.repeat(40)}, {GITHUB_RUN_ATTEMPT:'0'}])
    assert.throws(() => challengeFor(preflight(),{...env,...change},grant,now));
  for (const change of [{key:''},{targetHash:''},{expires:now + 24*3600_000},{expires:now + 1199999},{tag:'v1.2.4'}])
    assert.throws(() => challengeFor(preflight(),env,{...grant,...change},now));
  assert.throws(() => challengeFor({...preflight(),migrationSucceeded:true},env,grant,now));
  assert.throws(() => challengeFor({...preflight(),images:[...images.images].reverse()},env,grant,now));
  assert.throws(() => challengeFor({...preflight(),previous:{...preflight().previous,extra:null}},env,grant,now));
});
test('a beta receipt binds the original stable channel even when the beta channel was empty', async () => {
  const beta = imageSet(images.images.map(i=>({...i,version:'1.2.3-beta.1'})));
  const auth = {...grant, tag:'v' + beta.version};
  const ledger = {...preflight(), ...beta, latestBefore:{...preflight().previous}};
  const c = challengeFor(ledger, {...env,GITHUB_REF:'refs/tags/' + auth.tag}, auth, now);
  const proof = attest({...witnessed(c), images:beta, grant:auth});
  ledger.state = 'promoting';
  ledger.migrationReceipt = {
    challenge:c, signature:proof.description, statusId:123, creatorId:42,
    createdAt:new Date(now).toISOString(), verifiedAt:now,
  };
  const recover = () => recoverPromotion(ledger, auth, '101', '2', {digest:async()=>null}, ()=>{});
  await assert.rejects(recover(),/No matching first publication/);
  ledger.latestBefore.http = 'sha256:' + '9'.repeat(64);
  await assert.rejects(recover(),/does not match/);
  c.latestBefore.http = ledger.latestBefore.http;
  await assert.rejects(recover(),/signature rejected/);
});
test('status access and an unexpired window are required before the operator sees the challenge', async t => {
  const notices = [];
  const records = [];
  for (const response of [new Response(null,{status:403}), Response.json({}), Response.json([null])]) {
    const mock = t.mock.method(globalThis, 'fetch', async () => response);
    await assert.rejects(verifiedPromotion(preflight(), {}, entry => records.push(entry), {
      env, clock:()=>now, announce:line=>notices.push(line),
    }), /operator status|commit status/);
    mock.mock.restore();
  }
  let current = now;
  await assert.rejects(verifiedPromotion(preflight(), {}, entry => records.push(entry), {
    env, clock:()=>current, announce:line=>notices.push(line),
    list:async()=>{ current = challenge.expires; return []; },
  }), /fresh receipt window/);
  assert.deepEqual(notices, []);
  assert.deepEqual(records, []);
});

test('a matching status on another page makes confirmation ambiguous', async t => {
  let c;
  const pages = [];
  t.mock.method(globalThis, 'fetch', async url => {
    const page = new URL(url).searchParams.get('page') ?? '1';
    pages.push(page);
    if (!c) return Response.json([]);
    if (page === '1') return Response.json([status(c)], {headers:{link:'<https://api.github.com/next>; rel="next"'}});
    return Response.json([{...status(c),id:124}]);
  });
  const ledger = preflight();
  await assert.rejects(verifiedPromotion(ledger, {}, () => assert.fail('unexpected write'), {
    env, clock:()=>now, announce:line=>{c=JSON.parse(line.slice(line.indexOf('{')));},
  }), /Ambiguous/);
  assert.equal(ledger.migrationSucceeded,false);
  assert.deepEqual(pages,['1','1','2']);
});

test('polling fails closed on timeouts, API failure, repeated statuses, old receipt and mid-request expiry', async () => {
  for (const mode of ['timeout','api','duplicate','old','expiry','invalid']) {
    let current = now, c;
    const ledger = preflight();
    await assert.rejects(verifiedPromotion(ledger, {}, () => {}, {
      env, clock:()=>current, announce:line=>{c=JSON.parse(line.slice(line.indexOf('{')));},
      wait:async()=>{current=c.expires;}, list:async()=>{
        if (!c) return [];
        if (mode==='timeout') return [];
        if (mode==='api') throw new Error('Unavailable');
        if (mode==='old') return [status()];
        if (mode==='duplicate') return [status(c),status(c)];
        if (mode==='expiry') current=c.expires;
        return [{...status(c),state:mode==='invalid'?'failure':'success'}];
      },
    }));
    assert.equal(ledger.migrationSucceeded,false);
  }
});
test('only a valid receipt reaches digest promotion and stale checks still run',async()=>{
  let c, copies=0;
  const registry = {
    digest:async ref=>ref.includes('@') ? ref.split('@')[1] : ref.endsWith(':latest') ? 'sha256:'+'8'.repeat(64) : null,
    labels:async()=>({'org.opencontainers.image.version':version,'org.opencontainers.image.revision':sha}),
    copy:async()=>{copies++;},
  };
  const ledger = preflight();
  await assert.rejects(verifiedPromotion(ledger,registry,()=>{},{
    env, clock:()=>now, announce:line=>{c=JSON.parse(line.slice(line.indexOf('{')));},
    list:async()=>c ? [status(c)] : [],
  }), /Stale recovery ledger/);
  assert.equal(ledger.migrationSucceeded,true);
  assert.equal(ledger.migrationReceipt.statusId,123);
  assert(!JSON.stringify(ledger).includes(grant.targetHash));
  assert.equal(copies,0);
});
test('mock GitHub status transport and promote all three immutable records and channels', async t => {
  const tags = new Map();
  let c, calls = 0;
  const ledger = preflight();
  t.mock.method(globalThis, 'fetch', async (url, options) => {
    assert.equal(url, 'https://api.github.com/repos/nickna/Conduit/commits/' + sha + '/statuses?per_page=100');
    assert.equal(options.redirect, 'error');
    assert.equal(options.headers.Authorization, 'Bearer test');
    return Response.json(++calls === 1 ? [{ context:'unrelated' }] : [status(c)]);
  });
  const registry = {
    digest:async ref => ref.includes('@') ? ref.split('@')[1] : tags.get(ref) ?? null,
    labels:async()=>({'org.opencontainers.image.version':version,'org.opencontainers.image.revision':sha}),
    copy:async (source,target)=>{
      assert.equal(ledger.migrationSucceeded,true);
      assert.equal(ledger.migrationReceipt.statusId,123);
      tags.set(target,source.split('@')[1]);
    },
  };
  await verifiedPromotion(ledger,registry,()=>{},{
    env, clock:()=>now, wait:async()=>{}, announce:line=>{c=JSON.parse(line.slice(line.indexOf('{')));},
  });
  assert.equal(calls,2);
  assert.equal(tags.size,6);
  assert.equal(ledger.state,'promoted');
});

test('recovery requires the original verified job evidence, exact baselines and a started publication',async () => {
  const ledger = preflight();
  let c, archived;
  const tags = new Map();
  const registry = {
    digest:async ref => ref.includes('@') ? ref.split('@')[1] : tags.get(ref) ?? null,
    labels:async()=>({'org.opencontainers.image.version':version,'org.opencontainers.image.revision':sha}),
    copy:async (source,target)=>{
      assert.deepEqual(archived,ledger.migrationReceipt);
      if (tags.size === 1) throw new Error('interrupted');
      tags.set(target,source.split('@')[1]);
    },
  };
  await assert.rejects(verifiedPromotion(ledger,registry,()=>{},{
    env, clock:()=>now, list:async()=>c ? [status(c)] : [],
    announce:line=>{
      const data = JSON.parse(line.slice(line.indexOf('{')));
      if (line.startsWith('Verified migration receipt ')) archived = data;
      else c = data;
    },
  }),/interrupted/);
  assert.equal(ledger.state,'recovery-required');
  assert.equal(tags.size,1);
  const recover = (copy=ledger,auth=grant,run='101',attempt='2',adapter={}) =>
    recoverPromotion(copy,auth,run,attempt,adapter,()=>{});
  for (const mutate of [
    l=>delete l.migrationReceipt, l=>l.state='preflight', l=>l.migrationReceipt.creatorId=43,
    l=>l.migrationReceipt.verifiedAt=c.expires, l=>l.migrationReceipt.createdAt='invalid',
    l=>l.migrationReceipt.signature='bad', l=>l.previous.http='sha256:'+'a'.repeat(64),
    l=>l.images[1].digest='sha256:'+'8'.repeat(64),
    l=>l.migrationReceipt.challenge.nonce='d'.repeat(64),
  ]) {
    const copy = structuredClone(ledger);
    mutate(copy);
    await assert.rejects(recover(copy), /[Rr]eceipt|[Ss]ignature/);
  }
  await assert.rejects(recover(ledger,{...grant,targetHash:'3'.repeat(64)}),/does not match/);
  await assert.rejects(recover(ledger,grant,'202'),/does not match/);
  await assert.rejects(recover(ledger,grant,'101','3'),/does not match/);
  await assert.rejects(recover(ledger,grant,'101','2',{digest:async()=>null}),/No matching first publication/);
  registry.copy = async (source,target)=>tags.set(target,source.split('@')[1]);
  await recover(ledger,grant,'101','2',registry);
  assert.equal(ledger.state,'promoted');
  assert.equal(tags.size,6);
});

test('local commands cannot mark an unverified migration successful or directly promote', () => {
  const cli = fileURLToPath(new URL('./release-images.mjs',import.meta.url));
  for (const command of ['migrated','promote','recover','verified-promotion']) {
    const result = spawnSync(process.execPath,[cli,command,'ledger.json'],{
      encoding:'utf8', env:{...process.env,GITHUB_ACTIONS:''}, timeout:10000,
    });
    assert.notEqual(result.status,0);
    assert.match(result.stderr,/Expected preflight/);
  }
});
