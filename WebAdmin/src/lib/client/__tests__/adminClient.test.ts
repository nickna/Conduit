import { withAdminClient } from '../adminClient';

const mockFetch: jest.MockedFunction<typeof fetch> = jest.fn();
global.fetch = mockFetch;

function jsonResponse(body: unknown, status = 200): Response {
  return {
    ok: status >= 200 && status < 300,
    status,
    statusText: status === 200 ? 'OK' : 'Error',
    url: 'http://example.test',
    headers: new Headers({ 'content-type': 'application/json' }),
    json: async () => body,
    text: async () => JSON.stringify(body),
  } as Response;
}

beforeEach(() => mockFetch.mockReset());

describe('browser Admin API boundary', () => {
  it('gets a fresh ephemeral credential and sends it as X-Master-Key', async () => {
    mockFetch
      .mockResolvedValueOnce(jsonResponse({
        ephemeralMasterKey: 'ephemeral-key',
        expiresAt: '2026-07-20T00:00:00Z',
        expiresInSeconds: 60,
        adminApiUrl: 'http://admin.example',
      }))
      .mockResolvedValueOnce(jsonResponse({ data: [], pagination: { page: 1, pageSize: 50, totalPages: 0, totalItems: 0 } }));

    await withAdminClient((client) => client.modelAuthors.list());

    expect(mockFetch).toHaveBeenNthCalledWith(
      1,
      '/api/auth/ephemeral-master-key',
      expect.objectContaining({ method: 'POST' }),
    );
    const secondCall = mockFetch.mock.calls[1];
    const request = secondCall?.[0] as Request;
    expect(request.url).toBe('http://admin.example/v1/admin/model-authors');
    expect(request.method).toBe('GET');
    expect(request.headers.get('X-Master-Key')).toBe('ephemeral-key');
  });

  it('uses one credential per page and per operation, including parallel calls', async () => {
    let minted = 0;
    const consumed = new Set<string>();
    mockFetch.mockImplementation(async input => {
      if (input === '/api/auth/ephemeral-master-key') {
        return jsonResponse({
          ephemeralMasterKey: `emk_${++minted}`, expiresAt: '2026-07-20T00:00:00Z',
          expiresInSeconds: 60, adminApiUrl: 'https://admin.example',
        });
      }
      const request = input as Request;
      const key = request.headers.get('X-Master-Key');
      if (!key || consumed.has(key)) return jsonResponse({ error: 'Reused credential' }, 401);
      consumed.add(key);
      if (request.method === 'POST') return jsonResponse({ successCount: 1 });
      const page = Number(new URL(request.url).searchParams.get('page') ?? 1);
      const data = Array.from({ length: page === 1 ? 100 : 1 }, (item, i) => ({
        id: (page - 1) * 100 + i + 1, filterType: 'whitelist', updatedAt: '2026-01-01T00:00:00Z',
      }));
      return jsonResponse({ data, pagination: { page, totalPages: 2, pageSize: 100, totalItems: 101 } });
    });

    await withAdminClient(async client => {
      await Promise.all([client.settings.getGlobalSettings(), client.ipFilters.list()]);
      await client.modelCosts.import([]);
    });

    expect(minted).toBe(5);
    expect(consumed.size).toBe(5);
    expect(mockFetch.mock.calls.filter(([input]) => (input as Request).method === 'POST')).toHaveLength(1);
  });

  it('does not retry a failed Admin request with a single-use credential', async () => {
    mockFetch
      .mockResolvedValueOnce(jsonResponse({
        ephemeralMasterKey: 'single-use-key',
        expiresAt: '2026-07-20T00:00:00Z',
        expiresInSeconds: 60,
        adminApiUrl: 'http://admin.example',
      }))
      .mockRejectedValueOnce(new Error('network failed'));

    await expect(
      withAdminClient((client) => client.modelAuthors.list()),
    ).rejects.toThrow('network failed');
    expect(mockFetch).toHaveBeenCalledTimes(2);
  });
});
