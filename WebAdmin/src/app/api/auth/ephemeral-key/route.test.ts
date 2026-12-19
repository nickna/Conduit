/** @jest-environment node */
import { NextRequest } from 'next/server';
import { webAdminOperator } from '@/lib/server/site-admin-auth';
import { getServerAdminClient, getServerGatewayClient } from '@/lib/server/api-client-config';
import { GET, POST } from './route';

jest.mock('@/lib/server/site-admin-auth', () => ({ webAdminOperator: jest.fn() }));
jest.mock('@/lib/server/api-client-config', () => ({
  getServerAdminClient: jest.fn(),
  getServerGatewayClient: jest.fn(),
}));

const getWebAdminVirtualKeyId = jest.fn();
const getWebAdminVirtualKey = jest.fn();
const generateEphemeralKey = jest.fn();
const request = () => new NextRequest('https://web.test/api/auth/ephemeral-key', {
  method: 'POST', body: JSON.stringify({ purpose: 'chat' }),
});

beforeEach(() => {
  jest.resetAllMocks();
  jest.mocked(webAdminOperator).mockResolvedValue({ kind: 'authenticated', actor: 'operator' });
  jest.mocked(getServerAdminClient).mockReturnValue({
    system: { getWebAdminVirtualKeyId, getWebAdminVirtualKey },
  } as unknown as ReturnType<typeof getServerAdminClient>);
  jest.mocked(getServerGatewayClient).mockReturnValue({
    auth: { generateEphemeralKey },
  } as unknown as ReturnType<typeof getServerGatewayClient>);
});

it.each([401, 403] as const)('denies ID reads and token issuance with %i before backend access', async status => {
  jest.mocked(webAdminOperator).mockResolvedValue({ kind: 'denied', status });
  expect((await GET()).status).toBe(status);
  expect((await POST(request())).status).toBe(status);
  expect(getServerAdminClient).not.toHaveBeenCalled();
  expect(getServerGatewayClient).not.toHaveBeenCalled();
});

it('returns only the ID without issuing a token', async () => {
  getWebAdminVirtualKeyId.mockResolvedValue(42);
  const response = await GET();
  expect(response.headers.get('cache-control')).toContain('no-store');
  expect(await response.json()).toEqual({ virtualKeyId: 42 });
  expect(getWebAdminVirtualKey).not.toHaveBeenCalled();
  expect(getServerGatewayClient).not.toHaveBeenCalled();
});

it('uses one parent lookup per issuance and never sends its value to the browser', async () => {
  getWebAdminVirtualKey.mockResolvedValue('parent-secret');
  generateEphemeralKey.mockResolvedValue({ ephemeralKey: 'temporary', expiresAt: '2026-12-31T00:00:00Z' });
  const response = await POST(request());
  expect(response.headers.get('cache-control')).toContain('no-store');
  expect(await response.json()).toEqual({
    ephemeralKey: 'temporary', expiresAt: '2026-12-31T00:00:00Z',
    coreApiUrl: process.env.CONDUIT_API_EXTERNAL_URL ?? 'http://localhost:5000',
  });
  expect(getWebAdminVirtualKey).toHaveBeenCalledTimes(1);
  expect(getServerGatewayClient).toHaveBeenCalledWith('parent-secret');
  expect(generateEphemeralKey).toHaveBeenCalledWith('parent-secret', {
    metadata: { purpose: 'chat', sourceIP: 'unknown', userAgent: 'unknown' },
  });
});
