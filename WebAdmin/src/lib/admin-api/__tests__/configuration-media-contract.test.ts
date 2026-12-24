import { ConduitAdminClient } from '..';

const mockFetch: jest.MockedFunction<typeof fetch> = jest.fn();
global.fetch = mockFetch;
const emptyPage = { data: [], pagination: { page: 1, pageSize: 50, totalItems: 0, totalPages: 0 } };

function response(body: unknown = {}, status = 200): Response {
  return { ok: status < 400, status, statusText: 'OK', url: 'https://admin.test',
    headers: new Headers(status === 204 ? undefined : { 'content-type': 'application/json' }),
    text: async () => status === 204 ? '' : JSON.stringify(body) } as Response;
}
function client() { return new ConduitAdminClient({ baseUrl: 'https://admin.test', masterKey: 'master-key', retries: 0 }); }
function lastRequest() { return mockFetch.mock.calls.at(-1)?.[0] as Request; }
function body(request: Request) { return JSON.parse(Reflect.get(request, 'body') as unknown as string) as unknown; }

beforeEach(() => mockFetch.mockReset());

describe('Configuration and prompt-caching generated operations', () => {
  const cases: Array<[string, string, string, (api: ReturnType<typeof client>) => Promise<unknown>, unknown?]> = [
    ['defaults read', 'GET', '/v1/admin/routing-configurations/routing/defaults', a => a.configuration.getRoutingDefaults()],
    ['defaults update', 'PUT', '/v1/admin/routing-configurations/routing/defaults', a => a.configuration.updateRoutingDefaults({ costWeight: 1 }), { costWeight: 1 }],
    ['prompt config', 'GET', '/v1/admin/prompt-cache-settings/config', a => a.configuration.getPromptCachingConfig()],
    ['prompt update', 'PUT', '/v1/admin/prompt-cache-settings/config', a => a.configuration.updatePromptCachingConfig({ schemaVersion: 3, enabled: false, rules: [] }), { schemaVersion: 3, enabled: false, rules: [] }],
    ['capabilities', 'GET', '/v1/admin/prompt-cache-settings/capabilities', a => a.configuration.getPromptCachingCapabilities()],
    ['analytics filters', 'GET', '/v1/admin/prompt-cache-settings/analytics?from=2026-01-01&alias=a%2Fb&mappingId=4', a => a.configuration.getPromptCachingAnalytics({ from: '2026-01-01', alias: 'a/b', mappingId: 4 })],
  ];
  test.each(cases)('%s', async (...args) => {
    const [, method, path, invoke, expectedBody] = args;
    mockFetch.mockResolvedValueOnce(response(method === 'GET' && path.endsWith('capabilities') ? emptyPage : {}));
    await invoke(client());
    const request = lastRequest();
    expect(request.method).toBe(method); expect(request.url).toBe(`https://admin.test${path}`);
    expect(request.headers.get('X-Master-Key')).toBe('master-key');
    if (expectedBody !== undefined) expect(body(request)).toEqual(expectedBody);
  });
});

describe('Media and retention generated operations', () => {
  it('combines mixed-case media type totals for the storage cards', async () => {
    mockFetch.mockResolvedValueOnce(response({ byMediaType: {
      Video: { fileCount: 1, sizeBytes: 123 }, video: { fileCount: 2, sizeBytes: 456 },
    } }));
    await expect(client().media.getMediaStats('overall')).resolves.toEqual({
      byMediaType: { video: { fileCount: 3, sizeBytes: 579 } },
    });
  });

  it('normalizes asynchronous media types while preserving storage-only URLs', async () => {
    mockFetch.mockResolvedValueOnce(response({
      data: [{ mediaType: 'Video', publicUrl: null, storageUrl: '/sample.mp4' }],
      pagination: { page: 1, pageSize: 100, totalItems: 1, totalPages: 1 },
    }));
    await expect(client().media.getMediaByVirtualKey(7)).resolves.toEqual([
      { mediaType: 'video', publicUrl: null, storageUrl: '/sample.mp4' },
    ]);
  });

  const cases: Array<[string, string, string, (api: ReturnType<typeof client>) => Promise<unknown>, unknown?, unknown?]> = [
    ['list', 'GET', '/v1/admin/media-assets/virtual-key/7?includeDeleted=false', a => a.media.getMediaByVirtualKey(7), undefined, emptyPage],
    ['list deleted', 'GET', '/v1/admin/media-assets/virtual-key/7?includeDeleted=true', a => a.media.getMediaByVirtualKey(7, true), undefined, emptyPage],
    ['overall stats', 'GET', '/v1/admin/media-assets/stats?virtualKeyGroupId=3', a => a.media.getMediaStats('overall', undefined, 3)],
    ['key stats', 'GET', '/v1/admin/media-assets/stats/virtual-key/7', a => a.media.getMediaStats('virtual-key', 7)],
    ['provider stats', 'GET', '/v1/admin/media-assets/stats/by-provider', a => a.media.getMediaStats('by-provider')],
    ['type stats', 'GET', '/v1/admin/media-assets/stats/by-type', a => a.media.getMediaStats('by-type')],
    ['search encoding', 'GET', '/v1/admin/media-assets/search?pattern=a%2Fb%20c', a => a.media.searchMedia('a/b c'), undefined, emptyPage],
    ['delete encoding', 'DELETE', '/v1/admin/media-assets/m%2F1', a => a.media.deleteMedia('m/1')],
    ['restore encoding', 'POST', '/v1/admin/media-assets/restore/m%2F1', a => a.media.restoreMedia('m/1')],
    ['expired', 'POST', '/v1/admin/media-assets/cleanup/expired?force=false&expectedDryRun=true', a => a.media.cleanupMedia({ type: 'expired', expectedDryRun: true })],
    ['reconciliation', 'POST', '/v1/admin/media-assets/cleanup/orphaned?force=false&expectedDryRun=false', a => a.media.cleanupMedia({ type: 'reconciliation', expectedDryRun: false })],
    ['prune', 'POST', '/v1/admin/media-assets/cleanup/prune?expectedDryRun=false', a => a.media.cleanupMedia({ type: 'prune', daysToKeep: 30, expectedDryRun: false }), { daysToKeep: 30, force: false }],
    ['status', 'GET', '/v1/admin/media-cleanup-jobs/status', a => a.media.getCleanupServiceStatus()],
    ['enabled read', 'GET', '/v1/admin/media-cleanup-jobs/enabled', a => a.media.getCleanupServiceEnabled()],
    ['enabled update', 'POST', '/v1/admin/media-cleanup-jobs/enabled', a => a.media.setCleanupServiceEnabled(false), { enabled: false }],
    ['simple read', 'GET', '/v1/admin/media-cleanup-jobs/simple-retention', a => a.media.getSimpleRetentionOverride()],
    ['simple update', 'POST', '/v1/admin/media-cleanup-jobs/simple-retention', a => a.media.setSimpleRetentionOverride(null), { retentionDays: null }],
    ['policy list', 'GET', '/v1/admin/media-retention-policies', a => a.media.getRetentionPolicies(), undefined, { data: [], pagination: { page: 1, pageSize: 100, totalItems: 0, totalPages: 0 } }],
    ['policy read', 'GET', '/v1/admin/media-retention-policies/2', a => a.media.getRetentionPolicy(2)],
    ['assign group', 'POST', '/v1/admin/media-retention-policies/2/group-assignments/7', a => a.media.assignRetentionPolicyToGroup(2, 7)],
    ['policy create', 'POST', '/v1/admin/media-retention-policies', a => a.media.createRetentionPolicy({ name: 'p', positiveBalanceRetentionDays: 3, zeroBalanceRetentionDays: 2, negativeBalanceRetentionDays: 1 }), { name: 'p', positiveBalanceRetentionDays: 3, zeroBalanceRetentionDays: 2, negativeBalanceRetentionDays: 1 }],
    ['policy patch-shaped update', 'PATCH', '/v1/admin/media-retention-policies/2', a => a.media.updateRetentionPolicy(2, { description: 'only' }), { description: 'only' }],
    ['policy delete', 'DELETE', '/v1/admin/media-retention-policies/2', a => a.media.deleteRetentionPolicy(2), undefined, undefined],
    ['policy default', 'POST', '/v1/admin/media-retention-policies/2/set-default', a => a.media.setDefaultRetentionPolicy(2)],
  ];
  test.each(cases)('%s', async (...args) => {
    const [, method, path, invoke, expectedBody, suppliedResult] = args;
    const result = suppliedResult ?? {};
    mockFetch.mockResolvedValueOnce(response(result, method === 'DELETE' && path.endsWith('/2') ? 204 : 200));
    await invoke(client()); const request = lastRequest();
    expect(request.method).toBe(method); expect(request.url).toBe(`https://admin.test${path}`);
    expect(request.headers.get('X-Master-Key')).toBe('master-key');
    if (expectedBody !== undefined) expect(body(request)).toEqual(expectedBody);
  });
});
