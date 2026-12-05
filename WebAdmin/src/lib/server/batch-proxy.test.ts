import { auth } from '@clerk/nextjs/server';
import createClient from 'openapi-fetch';
import { proxyBatchRequest } from './batch-proxy';

jest.mock('@clerk/nextjs/server', () => ({ auth: jest.fn() }));
jest.mock('openapi-fetch', () => jest.fn());

const get = jest.fn();
const post = jest.fn();
const client = jest.mocked(createClient);
const mockedAuth = jest.mocked(auth);
const site = 'https://webadmin.example';
const originalResponse = global.Response;

function request(path: string, method = 'GET', extra: Record<string, string> = {}) {
  return { url: site + path, method, headers: new Headers(extra), signal: new AbortController().signal } as Request;
}
function user(admin: boolean, userId: string | null = 'op-17') {
  mockedAuth.mockResolvedValue({ userId, sessionClaims: { metadata: { siteadmin: admin } } } as unknown as Awaited<ReturnType<typeof auth>>);
}

describe('batch management proxy', () => {
  beforeAll(() => {
    global.Response = class {
      readonly body: unknown;
      readonly status: number;
      readonly headers: Headers;
      constructor(body: unknown, init: ResponseInit) {
        this.body = body; this.status = init.status ?? 200; this.headers = new Headers(init.headers);
      }
    } as unknown as typeof Response;
  });
  const oldKey = process.env.CONDUIT_API_TO_API_BACKEND_AUTH_KEY;
  afterAll(() => {
    global.Response = originalResponse;
    if (oldKey === undefined) delete process.env.CONDUIT_API_TO_API_BACKEND_AUTH_KEY;
    else process.env.CONDUIT_API_TO_API_BACKEND_AUTH_KEY = oldKey;
  });
  beforeEach(() => {
    jest.clearAllMocks();
    process.env.CONDUIT_API_TO_API_BACKEND_AUTH_KEY = 'server-credential';
    client.mockReturnValue({ GET: get, POST: post } as unknown as ReturnType<typeof createClient>);
    user(true);
  });

  it.each([['GET', []], ['GET', ['job']], ['POST', ['job', 'cancel']], ['GET', ['job', 'files', 'input']]] as const)(
    'requires a signed-in site admin for %s %j', async (method, parts) => {
      user(false, null);
      expect((await proxyBatchRequest(request('/', method), [...parts])).status).toBe(401);
      user(false);
      expect((await proxyBatchRequest(request('/', method), [...parts])).status).toBe(403);
      expect(client).not.toHaveBeenCalled();
    });

  it('forwards allowed list filters and page numbers using generated Admin operations', async () => {
    get.mockResolvedValue({ response: { ok: true, status: 200, body: null } });
    await proxyBatchRequest(request('/?page=2&pageSize=25&status=Polling&model=alias&providerId=7&virtualKeyId=9&needsAttention=true'), []);
    expect(get).toHaveBeenCalledWith('/v1/admin/batches', expect.objectContaining({ params: { query: {
      page: 2, pageSize: 25, status: 'Polling', model: 'alias', providerId: 7, virtualKeyId: 9, needsAttention: true,
    } } }));
    expect((await proxyBatchRequest(request('/?providerId=1&providerId=2'), [])).status).toBe(400);
    expect((await proxyBatchRequest(request('/?virtualKeyId=nope'), [])).status).toBe(400);
  });

  it('streams only a job-scoped file and derives the audit identity from the session', async () => {
    const bytes = { getReader: jest.fn() };
    get.mockResolvedValue({ response: { ok: true, status: 200, body: bytes,
      headers: new Headers({ Location: 'https://private-storage.example/object' }) } });
    const req = request('/', 'GET', Object.fromEntries([['X-Admin-User-Id', 'spoofed'], ['X-Master-Key', 'spoofed']]));
    const response = await proxyBatchRequest(req, ['job123', 'files', 'output']);
    expect(response.body).toBe(bytes);
    expect(response.headers.get('content-disposition')).toBe('attachment; filename="job123-output.jsonl"');
    expect(response.headers.get('location')).toBeNull();
    expect(response.headers.get('cache-control')).toContain('no-store');
    const options = client.mock.lastCall?.[0];
    expect(options?.redirect).toBe('error');
    const headers = options?.headers as Headers;
    expect(headers.get('X-Master-Key')).toBe('server-credential');
    expect(headers.get('X-Admin-User-Id')).toBe('op-17');
    expect(get).toHaveBeenCalledWith('/v1/admin/batches/{id}/files/{kind}', expect.objectContaining({
      params: { path: { id: 'job123', kind: 'output' } }, parseAs: 'stream',
    }));
    expect((await proxyBatchRequest(req, ['..', 'files', 'input'])).status).toBe(404);
    expect((await proxyBatchRequest(req, ['job123', 'files', 'some-other-file'])).status).toBe(404);
  });

  it('propagates expired-file errors without forwarding private upstream details', async () => {
    get.mockResolvedValue({ response: { ok: false, status: 404, body: 'secret' } });
    const response = await proxyBatchRequest(request('/'), ['job123', 'files', 'error']);
    expect(response.status).toBe(404);
    expect(response.body).not.toBe('secret');
  });

  it('checks same-origin intent on cancellation and sends no caller-supplied body', async () => {
    const parts = ['job123', 'cancel'];
    expect((await proxyBatchRequest(request('/', 'POST', { origin: site }), parts)).status).toBe(403);
    const cancelHeaders = (origin: string) => Object.fromEntries([['origin', origin], ['x-conduit-batch-action', 'cancel']]);
    expect((await proxyBatchRequest(request('/', 'POST', cancelHeaders('https://other.example')), parts)).status).toBe(403);
    expect(post).not.toHaveBeenCalled();
    const release = jest.fn().mockResolvedValue(undefined);
    post.mockResolvedValue({ response: { ok: true, status: 202, body: { cancel: release } } });
    const response = await proxyBatchRequest(request('/', 'POST', cancelHeaders(site)), parts);
    expect(response.status).toBe(202);
    expect(release).toHaveBeenCalled();
    expect(post).toHaveBeenCalledWith('/v1/admin/batches/{id}/cancel', expect.objectContaining({ params: { path: { id: 'job123' } } }));
  });
});
