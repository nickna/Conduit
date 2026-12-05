import assert from 'node:assert/strict';
import { generateKeyPairSync, sign, createHash } from 'node:crypto';
import { writeFileSync } from 'node:fs';
import { join } from 'node:path';

import { chromium } from '../../../tools/ci/node_modules/playwright/index.mjs';

export function createWebAdminQualification({ output, report }) {
  const { privateKey, publicKey } = generateKeyPairSync('rsa', { modulusLength: 2048 });
  const publicPem = publicKey.export({ type: 'spki', format: 'pem' });
  const frontend = 'ci-conduit.clerk.accounts.dev';
  const hash = (value) => createHash('sha256').update(value).digest('hex');
  report.webadmin = {
    scope: 'Offline signed Clerk-compatible JWT through the packaged verifier',
    stages: [],
    sessionOriginPreserved: false,
  };
  let port = '',
    origin,
    session;
  const pending = [];
  const save = () =>
    writeFileSync(join(output, 'webadmin-progress.json'), JSON.stringify(report.webadmin, null, 2) + '\n');
  function token(url, siteadmin = true) {
    const now = Math.floor(Date.now() / 1000),
      encode = (value) => Buffer.from(JSON.stringify(value)).toString('base64url');
    const unsigned = `${encode({ alg: 'RS256', typ: 'JWT', kid: 'ci-isolated', cat: 'cl_B7d4PD111AAA' })}.${encode({ iss: `https://${frontend}`, sub: 'user_ci', sid: 'sess_phase2_rollback', azp: url, iat: now, nbf: now - 10, exp: now + 600, metadata: { siteadmin } })}`;
    return `${unsigned}.${sign('RSA-SHA256', Buffer.from(unsigned), privateKey).toString('base64url')}`;
  }
  async function request(base, path, method = 'GET', body, authorization) {
    const response = await fetch(base + path, {
      method,
      redirect: 'manual',
      headers: { ...(authorization ? { Authorization: `Bearer ${authorization}` } : {}) },
      body: body === undefined ? undefined : JSON.stringify(body),
      signal: AbortSignal.timeout(20000),
    });
    const text = await response.text();
    let data;
    try {
      data = JSON.parse(text);
    } catch {
      data = text;
    }
    return { status: response.status, data, headers: response.headers };
  }
  return {
    async execute({ stageName, image, start, admin, env, master }) {
      const web = start(
        'webadmin',
        image.id,
        3000,
        {
          ...env,
          CONDUIT_ADMIN_API_BASE_URL: 'http://admin:8080',
          CONDUIT_API_BASE_URL: 'http://gateway:8080',
          CONDUIT_ADMIN_API_EXTERNAL_URL: admin.url,
          NEXT_PUBLIC_CLERK_PUBLISHABLE_KEY: `pk_test_${Buffer.from(`${frontend}$`).toString('base64')}`,
          CLERK_SECRET_KEY: 'sk_test_Y2ktb2ZmbGluZS1pc29sYXRlZC1zaWduaW5nLW9ubHk',
          CLERK_JWT_KEY: publicPem,
          NEXT_PUBLIC_CLERK_SIGN_IN_URL: '/sign-in',
          NEXT_PUBLIC_CLERK_SIGN_UP_URL: '/sign-up',
        },
        [],
        [],
        port,
      );
      if (!origin) {
        origin = web.url;
        port = new URL(origin).port;
        session = token(origin);
      } else assert.equal(web.url, origin, 'Preserve real session azp/origin across front-end swaps');
      const deadline = Date.now() + 90000;
      for (;;) {
        try {
          if ((await request(origin, '/api/health')).status === 200) break;
        } catch {}
        assert.ok(Date.now() < deadline, 'WebAdmin readiness');
        await new Promise((r) => setTimeout(r, 500));
      }
      const stage = { name: stageName, imageId: image.id, origin, health: 200, checks: [] };
      report.webadmin.stages.push(stage);
      save();
      const unsigned = await request(origin, '/virtualkeys');
      assert.ok([302, 303, 307, 308, 401].includes(unsigned.status));
      stage.checks.push('Unsigned session rejected');
      const denied = await request(origin, '/virtualkeys', 'GET', undefined, token(origin, false));
      assert.ok([302, 303, 307, 308].includes(denied.status));
      assert.ok(denied.headers.get('location')?.includes('/access-denied'));
      stage.checks.push('Nonadmin signed session rejected');
      const parts = session.split('.');
      parts[2] = (parts[2][0] === 'A' ? 'B' : 'A') + parts[2].slice(1);
      const forged = await request(origin, '/virtualkeys', 'GET', undefined, parts.join('.'));
      assert.ok([302, 303, 307, 308, 400, 401, 403].includes(forged.status));
      stage.checks.push('Forged signed session rejected');
      for (const [label, authorization] of [
        ['unsigned', undefined],
        ['nonadmin', token(origin, false)],
        ['forged', parts.join('.')],
      ]) {
        const response = await request(
          origin,
          '/api/auth/ephemeral-master-key',
          'POST',
          undefined,
          authorization,
        );
        assert.ok(
          [302, 303, 307, 308, 400, 401, 403].includes(response.status),
          `Unauthorized BFF issuance ${label} must fail`,
        );
        assert.equal(Boolean(response.data?.ephemeralMasterKey), false);
        stage.checks.push(`BFF ${label} issuance rejected without credential`);
      }
      const page = await request(origin, '/virtualkeys', 'GET', undefined, session);
      assert.equal(page.status, 200);
      stage.checks.push('Same offline signed Clerk-compatible JWT accepted after image swap');
      for (const previous of pending) {
        const first = await fetch(`${admin.url}/v1/admin/virtual-keys`, {
          headers: { 'X-Master-Key': previous.token },
          signal: AbortSignal.timeout(20000),
        });
        assert.equal(first.status, 200);
        const replay = await fetch(`${admin.url}/v1/admin/virtual-keys`, {
          headers: { 'X-Master-Key': previous.token },
          signal: AbortSignal.timeout(20000),
        });
        assert.ok([401, 403].includes(replay.status));
        stage.checks.push(
          `Prior ${previous.stage} BFF-issued Admin credential accepted once after runtime rollback/upgrade`,
        );
        previous.used = true;
      }
      pending.splice(0, pending.length);
      const issuance = await request(origin, '/api/auth/ephemeral-master-key', 'POST', undefined, session);
      assert.equal(issuance.status, 200, JSON.stringify({ status: issuance.status, body: issuance.data }));
      assert.ok(issuance.data.ephemeralMasterKey);
      assert.notEqual(issuance.data.ephemeralMasterKey, master);
      assert.equal(issuance.data.adminApiUrl, admin.url);
      pending.push({ stage: stageName, token: issuance.data.ephemeralMasterKey });
      stage.unusedCredentialSha256 = hash(issuance.data.ephemeralMasterKey);
      stage.checks.push('Real BFF issues single-use Admin credential without exposing permanent key');
      const browser = await chromium.launch({
        headless: true,
        channel: process.env.QUALIFICATION_BROWSER_CHANNEL,
      });
      const context = await browser.newContext({
        viewport: { width: 1440, height: 900 },
        locale: 'en-US',
        timezoneId: 'UTC',
        serviceWorkers: 'block',
      });
      // Only WebAdmin receives the simulated Clerk session. Let Chromium handle
      // the cross-origin Admin requests with the application's one-use key.
      const outsideAdmin = (url) => url.origin !== admin.url;
      await context.route(outsideAdmin, (route) => {
        const request = route.request();
        if (new URL(request.url()).origin !== origin) return route.abort('blockedbyclient');
        return route.continue({ headers: { ...request.headers(), authorization: `Bearer ${session}` } });
      });
      const browserPage = await context.newPage();
      const errors = [];
      browserPage.on('pageerror', (error) => errors.push(error.message));
      // Record only known paths and status codes. Never persist tokens, response
      // bodies, query strings or browser traces in the public rehearsal report.
      stage.requests = [];
      function observe(request, status) {
        const url = new URL(request.url());
        if (![origin, admin.url].includes(url.origin)) return;
        if (
          !['/virtualkeys', '/api/auth/ephemeral-master-key', '/v1/admin/virtual-keys'].includes(url.pathname)
        )
          return;
        stage.requests.push({ method: request.method(), path: url.pathname, status });
      }
      browserPage.on('response', (response) => observe(response.request(), response.status()));
      browserPage.on('requestfailed', (request) => observe(request, 'failed'));
      try {
        const response = await browserPage.goto(`${origin}/virtualkeys`, {
          waitUntil: 'domcontentloaded',
          timeout: 30000,
        });
        assert.equal(response.status(), 200);
        await browserPage
          .getByRole('heading', { name: 'Virtual Keys', exact: true })
          .waitFor({ timeout: 30000 });
        await browserPage.getByText('Phase2 rollback key', { exact: true }).waitFor({ timeout: 30000 });
        assert.ok(
          stage.requests.some(
            ({ method, path, status }) =>
              method === 'GET' && path === '/v1/admin/virtual-keys' && status === 200,
          ),
          'The page must load the restored key from Admin before the separate credential probe',
        );
        await browserPage.getByRole('button', { name: 'Create Virtual Key', exact: true }).click();
        await browserPage.getByRole('dialog').waitFor();
        const browserIssuance = await browserPage.evaluate(async () => {
          const response = await fetch('/api/auth/ephemeral-master-key', { method: 'POST' });
          return { status: response.status, data: await response.json() };
        });
        assert.equal(browserIssuance.status, 200);
        assert.notEqual(browserIssuance.data.ephemeralMasterKey, master);
        const roundTrip = await browserPage.evaluate(
          async ({ resource, credential }) => {
            const call = () => fetch(resource, { headers: { 'X-Master-Key': credential } });
            const first = await call();
            const replay = await call();
            return { first: first.status, replay: replay.status };
          },
          {
            resource: `${browserIssuance.data.adminApiUrl}/v1/admin/virtual-keys`,
            credential: browserIssuance.data.ephemeralMasterKey,
          },
        );
        assert.equal(roundTrip.first, 200);
        assert.ok([401, 403].includes(roundTrip.replay));
        assert.deepEqual(errors, []);
        await context.unroute(outsideAdmin);
        const signedOut = await context.request.get(`${origin}/virtualkeys`, { maxRedirects: 0 });
        assert.ok([302, 303, 307, 308, 401].includes(signedOut.status()));
        stage.browser = {
          engine: 'Chromium',
          version: browser.version(),
          headless: true,
          pageErrors: errors,
          uiRenderedRealKey: true,
          creationDialog: true,
          bffCredentialAcceptedOnce: true,
          authHeaderRemovalRejected: true,
        };
        stage.checks.push(
          'Actual headless browser renders real key, opens creation flow, exercises BFF single-use credential and auth-header-removal rejection',
        );
        await browserPage.screenshot({ path: join(output, `${stageName}-webadmin.png`), fullPage: true });
      } finally {
        save();
        await browser.close();
      }
      report.webadmin.sessionOriginPreserved = true;
      stage.status = 'passed';
      save();
      console.log(`PASS ${stageName} WebAdmin real session/BFF/browser (${stage.checks.length} checks)`);
      return web;
    },
  };
}
