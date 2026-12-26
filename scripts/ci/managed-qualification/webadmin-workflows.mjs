import assert from 'node:assert/strict';
import { verifyVideoCancellation } from './webadmin-video.mjs';

export async function runSyntheticWorkflows(context, origin, authorization) {
  const page = await context.newPage();
  const errors = [];
  page.on('pageerror', () => errors.push('WebAdmin fixture page error'));
  // Later mock handlers run first. Only WebAdmin pages and assets may reach the network.
  await page.route('**/*', route => {
    const request = route.request();
    const url = new URL(request.url());
    if (url.origin !== origin || request.method() !== 'GET' ||
        url.pathname.startsWith('/api/') || url.pathname.startsWith('/_qualification/')) {
      return route.abort();
    }
    return route.continue({ headers: { ...request.headers(), authorization } });
  });
  try {
    await exerciseKeyAndImportWorkflows(page, origin);
    await verifyVideoCancellation(page, origin);
    assert.deepEqual(errors, []);
  } finally {
    await page.close();
  }
}

function paged(url, rows) {
  const page = Number(url.searchParams.get('page') ?? 1);
  const pageSize = Math.min(100, Number(url.searchParams.get('pageSize') ?? 100));
  return {
    data: rows.slice((page - 1) * pageSize, page * pageSize),
    pagination: { page, pageSize, totalItems: rows.length, totalPages: Math.ceil(rows.length / pageSize) },
  };
}

// The real BFF, Admin and CORS checks run on a separate page. Keep all writes
// here in memory so even a rollback stage cannot change keys, prices or billing.
async function exerciseKeyAndImportWorkflows(page, origin) {
  const admin = '/_qualification/admin';
  const timestamp = '2026-01-01T00:00:00Z';
  const keys = Array.from({ length: 101 }, (_, i) => ({
    id: i + 1,
    keyName: 'Workflow key ' + (i + 1),
    keyPrefix: 'sample',
    virtualKeyGroupId: 1,
    isEnabled: true,
    functionConfigurationIds: [],
    createdAt: timestamp,
    updatedAt: timestamp,
  }));
  const parent = keys.at(-1);
  const mappings = keys.map(({ id }) => ({
    id,
    modelAlias: 'workflow-' + id,
    providerModelId: 'provider-' + id,
    modelProviderTypeAssociationId: 1000 + id,
    providerId: 1,
    isEnabled: true,
  }));
  const resources = new Map([
    ['virtual-keys', keys],
    ['virtual-key-groups', [{ id: 1, groupName: 'Synthetic', balance: 1, createdAt: timestamp }]],
    ['function-configurations', [{
      id: 7,
      configurationName: 'Workflow search',
      providerType: 'exa',
      purpose: 'search',
      defaultExecutionMode: 'synchronous',
      isEnabled: true,
    }]],
    ['model-provider-mappings', mappings],
    ['model-costs', []],
    ['providers', [{ id: 1, providerType: 'openai', providerName: 'Synthetic', isEnabled: true }]],
  ]);
  const credentials = new Set();
  let issued = 0;
  const patches = [];
  const imports = [];
  const unexpected = [];
  async function respond(route) {
    const request = route.request();
    const url = new URL(request.url());
    const method = request.method();
    if (url.origin !== origin) return route.abort();
    if (url.pathname === '/api/auth/ephemeral-master-key' && method === 'POST') {
      const ephemeralMasterKey = 'emk_fixture_' + ++issued;
      credentials.add(ephemeralMasterKey);
      return route.fulfill({
        json: {
          ephemeralMasterKey,
          expiresAt: new Date(Date.now() + 300000).toISOString(),
          expiresInSeconds: 300,
          adminApiUrl: origin + admin,
        },
      });
    }
    if (url.pathname === '/api/auth/ephemeral-key' && method === 'GET') {
      return route.fulfill({ json: { virtualKeyId: parent.id } });
    }
    const prefix = admin + '/v1/admin/';
    if (!url.pathname.startsWith(prefix)) {
      if (method === 'GET' && !url.pathname.startsWith('/api/')) return route.fallback();
      return route.abort();
    }
    const resource = url.pathname.slice(prefix.length);
    if (!credentials.delete(request.headers()['x-master-key'])) {
      unexpected.push('Missing or reused Admin credential');
      return route.fulfill({ status: 401 });
    }
    if (method === 'GET' && resources.has(resource)) {
      return route.fulfill({ json: paged(url, resources.get(resource)) });
    }
    if (resource === 'virtual-keys/' + parent.id) {
      if (method === 'GET') return route.fulfill({ json: parent });
      if (method === 'PATCH') {
        const headers = request.headers();
        if (headers['if-match'] !== '*' || !headers['content-type']?.startsWith('application/merge-patch+json')) {
          unexpected.push('Incorrect merge-patch headers');
        }
        const patch = request.postDataJSON();
        patches.push(patch);
        parent.functionConfigurationIds = patch.functionConfigurationIds;
        return route.fulfill({ status: 204 });
      }
    }
    if (resource === 'model-costs/import' && method === 'POST') {
      imports.push(request.postDataJSON());
      return route.fulfill({ json: { successCount: 1, failureCount: 0, errors: [] } });
    }
    unexpected.push(method + ' ' + resource);
    return route.fulfill({ status: 404 });
  }

  await page.route('**/*', respond);
  try {
    await page.goto(origin + '/virtualkeys', { waitUntil: 'domcontentloaded' });
    await page.getByText('101 keys total', { exact: true }).waitFor();
    await page.getByPlaceholder(/Search by name, key prefix/).fill(parent.keyName);
    await page.getByText(parent.keyName, { exact: true }).waitFor();
    const edit = page.getByRole('button', { name: 'Edit WebAdmin key', exact: true });
    const dialog = page.getByRole('dialog', { name: 'Edit Virtual Key #101' });
    const save = dialog.getByRole('button', { name: 'Save Changes' });
    await edit.click();
    await dialog.getByPlaceholder('No functions granted').click();
    await page.getByRole('option', { name: 'Workflow search (#7)' }).click();
    await dialog.getByText('Key Prefix', { exact: true }).click();
    await save.click();
    await dialog.waitFor({ state: 'hidden' });
    await edit.click();
    await dialog.getByRole('button', { name: 'Revoke all functions' }).click();
    await save.click();
    await dialog.waitFor({ state: 'hidden' });
    assert.deepEqual(patches, [{ functionConfigurationIds: [7] }, { functionConfigurationIds: [] }]);

    await page.goto(origin + '/model-costs', { waitUntil: 'domcontentloaded' });
    await page.getByText(/No prices found/).waitFor();
    await page.getByRole('button', { name: 'Import CSV', exact: true }).click();
    const upload = page.getByRole('dialog', { name: 'Import Model Pricing from CSV' });
    await upload.locator('input[type=file]').setInputFiles({
      name: 'prices.csv',
      mimeType: 'text/csv',
      buffer: Buffer.from(
        'Cost Name,Associated Model Aliases,Model Type,Input Cost (per million tokens),Output Cost (per million tokens),Active\n' +
        'Synthetic price,workflow-101,chat,1.25,2.50,yes\n',
      ),
    });
    await upload.getByText('File Processed Successfully').waitFor();
    await upload.getByRole('button', { name: 'Import 1 item', exact: true }).click();
    await upload.waitFor({ state: 'hidden' });
    assert.equal(imports.length, 1);
    assert.equal(imports[0].length, 1);
    const [price] = imports[0];
    assert.equal(price.costName, 'Synthetic price');
    assert.deepEqual(price.modelProviderTypeAssociationIds, [1101]);
    assert.equal(price.inputCostPerMillionTokens, 1.25);
    assert.equal(price.outputCostPerMillionTokens, 2.5);
    assert.deepEqual(unexpected, []);
  } finally {
    await page.goto('about:blank');
    await page.unroute('**/*', respond);
  }
}
