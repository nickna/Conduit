/** @jest-environment node */
import { ConduitAdminClient } from '@/lib/admin-api';
import { EphemeralKeyClient } from '@/lib/client/ephemeralKeyClient';
import { GatewayClient } from '@/lib/gateway-api';
import { RetryStrategyType } from '@/lib/conduit-common';

function clients() {
  const gateway = new GatewayClient({
    apiKey: 'test', baseURL: 'https://gateway.test',
    retryStrategy: { type: RetryStrategyType.FIXED_DELAY, maxRetries: 2, delayMs: 0 },
  });
  const admin = new ConduitAdminClient({
    masterKey: 'test', baseUrl: 'https://admin.test', retries: { maxRetries: 2, retryDelay: 0 },
  });
  return { gateway, admin };
}

beforeEach(() => jest.resetAllMocks());

it('only treats a confirmed Admin setting miss as absence', async () => {
  const send = jest.spyOn(global, 'fetch')
    .mockResolvedValueOnce(new Response('missing route', { status: 404 }))
    .mockResolvedValueOnce(Response.json({ code: 'not_found', detail: 'Global setting not found' }, {
      status: 404, headers: { 'Content-Type': 'application/problem+json' },
    }));
  const { admin } = clients();
  await expect(admin.system.getWebAdminVirtualKey()).rejects.toMatchObject({ statusCode: 404 });
  await expect(admin.system.getWebAdminVirtualKeyId()).resolves.toBeNull();
  expect(send).toHaveBeenCalledTimes(2);
});

it.each(['', '{', '{"detail":{"unexpected":true}}'])('keeps the status on a malformed problem response (%s)', async body => {
  jest.spyOn(global, 'fetch').mockResolvedValue(new Response(body, {
    status: 412, headers: { 'Content-Type': 'application/problem+json' },
  }));
  await expect(clients().admin.models.get(5)).rejects.toMatchObject({ statusCode: 412, message: 'HTTP 412: ' });
});

it('recovers a transient GET without resubmitting a rejected streaming POST', async () => {
  const send = jest.spyOn(global, 'fetch')
    .mockResolvedValueOnce(Response.json({}, { status: 503 }))
    .mockResolvedValueOnce(Response.json({ id: 5 }))
    .mockResolvedValueOnce(Response.json({}, { status: 401 }));
  await expect(clients().admin.models.get(5)).resolves.toMatchObject({ id: 5 });
  const browser = new EphemeralKeyClient();
  jest.spyOn(browser, 'getKey').mockResolvedValue({ key: 'test', gatewayApiUrl: 'https://gateway.test' });
  await expect(browser.createStreamingRequest('/chat', {})).resolves.toMatchObject({ status: 401 });
  expect(send).toHaveBeenCalledTimes(3);
});

it.each(['network', '503', 'abort'])('never resubmits unprotected writes on %s', async failure => {
  const send = jest.spyOn(global, 'fetch').mockImplementation(async () => {
    if (failure === 'network') throw new TypeError('fetch failed');
    if (failure === 'abort') throw new DOMException('Aborted', 'AbortError');
    return Response.json({ error: 'unavailable' }, { status: 503 });
  });
  const { gateway, admin } = clients();
  await expect(gateway.images.generate({})).rejects.toThrow();
  await expect(gateway.videos.generateWithProgress({})).rejects.toThrow();
  await expect(gateway.functions.execute({})).rejects.toThrow();
  await expect(admin.virtualKeyGroups.create({ groupName: 'test' })).rejects.toThrow();
  expect(send).toHaveBeenCalledTimes(4);
});

it('replays the same keyed function request and stops on a pending execution', async () => {
  const send = jest.spyOn(global, 'fetch')
    .mockRejectedValueOnce(new TypeError('fetch failed'))
    .mockResolvedValueOnce(Response.json({ error: { message: 'Pending' } }, {
      status: 409, headers: [['Function-Execution-Id', 'abc']],
    }));
  const { gateway } = clients();
  await expect(gateway.functions.execute({ parameters: { query: 'a' } }, 'stable'))
    .rejects.toMatchObject({ statusCode: 409, context: { executionId: 'abc' } });
  expect(send).toHaveBeenCalledTimes(2);
  const requests = send.mock.calls.map(([input]) => input as Request);
  expect(requests.map(req => req.headers.get('Idempotency-Key'))).toEqual(['stable', 'stable']);
  expect(await requests[0].text()).toBe(await requests[1].text());
});

it.each([409, 502, 503])('preserves problem details and HTTP %i', async status => {
  const problem = { code: 'catalog_error', detail: 'Check the preview.', traceId: 'trace', errors: { name: ['Missing'] } };
  jest.spyOn(global, 'fetch').mockResolvedValue(Response.json(problem, {
    status, headers: { 'Content-Type': 'application/problem+json; charset=utf-8' },
  }));
  const { admin } = clients();
  await expect(admin.models.applyCatalog({ token: 'old', providers: [], selections: [], mode: 'all' }))
    .rejects.toMatchObject({
      message: problem.detail, statusCode: status,
      context: { traceId: 'trace', details: problem, code: problem.code },
    });
});

it('cancels a pending read during backoff without another request', async () => {
  const send = jest.spyOn(global, 'fetch').mockImplementation(async () => Response.json({}, { status: 503 }));
  const controller = new AbortController();
  const client = new ConduitAdminClient({ masterKey: 'test', baseUrl: 'https://admin.test' });
  const request = client.models.get(1, { signal: controller.signal });
  await new Promise(resolve => setTimeout(resolve, 10));
  controller.abort();
  await expect(request).rejects.toMatchObject({ name: 'AbortError' });
  expect(send).toHaveBeenCalledTimes(1);
});
