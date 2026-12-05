import { auth } from '@clerk/nextjs/server';
import createClient from 'openapi-fetch';
import { POST } from './route';

jest.mock('@clerk/nextjs/server', () => ({ auth: jest.fn() }));
jest.mock('openapi-fetch', () => jest.fn());
jest.mock('next/server', () => ({
  NextResponse: class MockNextResponse {
    constructor(readonly body: unknown, readonly init: ResponseInit = {}) {}
    get status() { return this.init.status ?? 200; }
    get headers() { return new Headers(this.init.headers); }
    json() { return Promise.resolve(this.body); }
    static json(data: unknown, init?: ResponseInit) { return new this(data, init); }
  },
}));

const client = jest.mocked(createClient);
const session = jest.mocked(auth);
const issue = jest.fn();
const original = { node: process.env.NODE_ENV, authFlag: process.env.CLERK_AUTH_ENABLED,
  key: process.env.CONDUIT_API_TO_API_BACKEND_AUTH_KEY, url: process.env.CONDUIT_ADMIN_API_EXTERNAL_URL };
function mode(node: string, flag?: string) {
  Reflect.set(process.env, 'NODE_ENV', node);
  if (flag === undefined) delete process.env.CLERK_AUTH_ENABLED;
  else process.env.CLERK_AUTH_ENABLED = flag;
}
function user(id: string | null, siteadmin: boolean) {
  session.mockResolvedValue({ userId: id, sessionClaims: { metadata: { siteadmin } } } as unknown as Awaited<ReturnType<typeof auth>>);
}

describe('Admin credential issuance', () => {
  beforeEach(() => {
    jest.clearAllMocks();
    process.env.CONDUIT_API_TO_API_BACKEND_AUTH_KEY = 'development-master';
    process.env.CONDUIT_ADMIN_API_EXTERNAL_URL = 'https://admin.example';
    client.mockReturnValue({ POST: issue } as unknown as ReturnType<typeof createClient>);
  });
  afterEach(() => {
    mode(original.node, original.authFlag);
    if (original.key === undefined) delete process.env.CONDUIT_API_TO_API_BACKEND_AUTH_KEY;
    else process.env.CONDUIT_API_TO_API_BACKEND_AUTH_KEY = original.key;
    if (original.url === undefined) delete process.env.CONDUIT_ADMIN_API_EXTERNAL_URL;
    else process.env.CONDUIT_ADMIN_API_EXTERNAL_URL = original.url;
  });
  it.each([['development', undefined], ['development', 'true'], ['development', 'flase'], ['production', 'false']] as const)(
    'requires an authenticated siteadmin in %s with flag %s', async (environment, flag) => {
      mode(environment, flag);
      user(null, false);
      expect((await POST()).status).toBe(401);
      user('someone', false);
      expect((await POST()).status).toBe(403);
      expect(client).not.toHaveBeenCalled();
    });
  it('preserves the explicit local opt-out without contacting Clerk or the Admin API', async () => {
    mode('development', 'false');
    const response = await POST();
    expect(response.status).toBe(200);
    expect(await response.json()).toMatchObject({ ephemeralMasterKey: 'development-master', adminApiUrl: 'https://admin.example' });
    expect(response.headers.get('Cache-Control')).toContain('no-store');
    expect(client).not.toHaveBeenCalled();
    expect(session).not.toHaveBeenCalled();
  });
  it('issues only the single-use credential to the signed-in administrator', async () => {
    mode('development', undefined);
    user('user_admin', true);
    issue.mockResolvedValue({ response: { ok: true, status: 200 }, data: {
      ephemeralMasterKey: 'single-use', expiresAt: new Date().toISOString(), expiresInSeconds: 60,
    } });
    const response = await POST();
    expect(response.status).toBe(200);
    expect(await response.json()).toMatchObject({ ephemeralMasterKey: 'single-use', adminApiUrl: 'https://admin.example' });
    expect((client.mock.lastCall?.[0]?.headers as Headers).get('X-Master-Key')).toBe('development-master');
    expect((client.mock.lastCall?.[0]?.headers as Headers).get('X-Admin-User-Id')).toBe('user_admin');
  });
});
