import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { createHash, generateKeyPairSync } from 'node:crypto';
import { chmodSync, mkdtempSync, rmSync, symlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { attest, checkPreflight } from './attest-migration.mjs';
import { challengeFor, checkStatus } from './migration-receipt.mjs';
import { imageSet, services } from './image-promotion.mjs';

const { publicKey, privateKey: key } = generateKeyPairSync('ed25519');
const cli = fileURLToPath(new URL('./attest-migration.mjs', import.meta.url));
const log = [
  'info: ConduitLLM.Configuration.Data.SimpleMigrationService[0]',
  '      [1234abcd] Starting database migration',
  '      [1234abcd] Acquiring migration advisory lock (blocks if another instance is migrating; timeout 600s)',
  '      [1234abcd] Acquired migration lock',
  '      [1234abcd] Applying 2 pending migration(s), starting with 20261221013457_EnforceMappingAliasUniqueness',
  '      [1234abcd] Migrations completed successfully',
  'info: Conduit.Migrator[0]',
  '      Migration completed successfully',
  '',
].join('\r\n');

function fixture(output = log) {
  const now = Date.now();
  const sha = '1'.repeat(40);
  const grant = {
    operatorId:'42', key:publicKey.export({format:'der',type:'spki'}).toString('base64url'),
    tag:'v1.2.3', sha, targetHash:'b'.repeat(64), expires:now + 3600_000,
  };
  const images = imageSet(services.map((service,i) => ({
    service, sha, version:'1.2.3', image:'ghcr.io/nickna/conduit-' + service, digest:'sha256:' + String(i).repeat(64),
  })));
  const challenge = challengeFor({
    ...images, state:'preflight', migrationSucceeded:false, previous:{admin:null,http:null,webadmin:null},
  }, {
    GITHUB_REPOSITORY:'nickna/Conduit', GITHUB_EVENT_NAME:'push', GITHUB_RUN_ID:'101', GITHUB_RUN_ATTEMPT:'2',
    GITHUB_REF:'refs/tags/' + grant.tag, RELEASE_SHA:sha,
  }, grant, now);
  const before = {
    run:challenge.run, attempt:challenge.attempt, nonce:challenge.nonce,
    admin:challenge.images[0], before:grant.targetHash, preflight:true,
  };
  const evidence = {
    ...before, after:grant.targetHash, exit:0, seedVerified:true, verifiedHistory:true, guardsVerified:true,
    logHash:createHash('sha256').update(output).digest('hex'),
  };
  return { challenge, grant, images, now, before, evidence, key, log:output };
}

test('operator preflight checks the release and private key before migration without authorizing promotion', () => {
  const request = fixture();
  const check = { ...request, evidence:request.before };
  const boundary = request.challenge.expires - 15 * 60_000;
  assert.equal(checkPreflight({...check, now:boundary}), undefined);
  assert.throws(() => checkPreflight({...check, now:boundary + 1}));
  assert.throws(() => checkPreflight({...check, now:request.now - 1}));
  assert.throws(() => checkPreflight({...check, key:generateKeyPairSync('ed25519').privateKey}));
  for (const change of [{attempt:'1'}, {run:'2'}, {nonce:'0'.repeat(64)}, {admin:request.challenge.images[1]},
    {before:'a'.repeat(64)}, {preflight:false}]) {
    assert.throws(() => checkPreflight({...check, evidence:{...request.before,...change}}));
  }
  assert.throws(() => attest(check));
  assert.doesNotThrow(() => attest({...request, now:request.challenge.expires - 1}));
  assert.throws(() => attest({...request, now:request.challenge.expires}));
});

test('operator verifies exact UTF-8 log bytes and one complete ordered migrator invocation', () => {
  assert.doesNotThrow(() => attest(fixture(Buffer.from(log))));
  assert.doesNotThrow(() => attest(fixture(log.replaceAll('\r\n','\n'))));
  assert.throws(() => attest({...fixture(), log:log.replaceAll('\r\n','\n')}));
  const invalid = Buffer.concat([Buffer.of(255), Buffer.from(log)]);
  assert.throws(() => attest(fixture(invalid)));
  const reversed = log.split('\r\n');
  [reversed[1], reversed[3]] = [reversed[3], reversed[1]];
  for (const output of [
    'Migration completed successfully\n', log + log, log.replace('timeout 600s','timeout 0s'),
    log.replace('1234abcd','87654321'), log.replace('Acquired migration lock',''),
    log.replace('Migrations completed successfully',''), log.replace('Starting database migration',''),
    reversed.join('\r\n'),
    log + 'Media retention policies exist but none is marked as default.',
    log + 'Failed to release migration lock explicitly', log + 'Wolverine transport is InMemory; no bus schema to provision',
  ]) assert.throws(() => attest(fixture(output)));
});

test('operator CLI precheck prints no receipt and final signing rechecks private inputs', t => {
  const dir = mkdtempSync(join(tmpdir(),'operator-cli-'));
  t.after(() => rmSync(dir, {recursive:true, force:true}));
  const request = fixture();
  const save = (name, data) => writeFileSync(join(dir,name), data, {mode:0o600});
  for (const name of ['challenge','grant','images','before','evidence']) save(name, JSON.stringify(request[name]));
  save('key', key.export({type:'pkcs8',format:'pem'}));
  const check = ['check','challenge','grant','images','before','key'];
  const sign = ['challenge','grant','images','evidence','log','key'];
  const run = (args, actions = '') => spawnSync(process.execPath, [cli,...args], {
    env:{...process.env,GITHUB_ACTIONS:actions}, cwd:dir, encoding:'utf8', timeout:10_000,
  });
  function refused(result) {
    assert.equal(result.status, 1);
    assert.equal(result.stdout, '');
    assert.equal(result.stderr.trim(), 'Migration attestation refused. Check the protected operator inputs.');
  }
  const ready = run(check);
  assert.equal(ready.status, 0);
  assert.equal(ready.stdout.trim(), 'PASS private migration preflight');
  save('log', log);
  const signed = run(sign);
  assert.equal(signed.status, 0);
  const status = JSON.parse(signed.stdout);
  assert.deepEqual(Object.keys(status).sort(), ['context','description','state']);
  checkStatus({...status,id:1,creator:{id:42},created_at:new Date().toISOString()}, request.challenge, request.grant, Date.now());
  refused(run(check,'true'));
  refused(run(sign,'true'));
  refused(run([...check.slice(0,-1),'.']));
  if (process.platform !== 'win32') {
    symlinkSync('key', join(dir,'linked-key'));
    refused(run([...check.slice(0,-1),'linked-key']));
    refused(run([...sign.slice(0,-1),'linked-key']));
  }
  save('log', log.replaceAll('\r\n','\n'));
  refused(run(sign));
  save('log', log);
  save('evidence', JSON.stringify({...request.evidence, before:'wrong'}));
  refused(run(sign));
  if (process.platform !== 'win32') {
    chmodSync(join(dir,'key'), 0o644);
    refused(run(check));
  }
});
