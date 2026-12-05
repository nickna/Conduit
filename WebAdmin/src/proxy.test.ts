import type { NextFetchEvent, NextRequest } from 'next/server';
import proxy from './proxy';

jest.mock('@clerk/nextjs/server', () => ({
  createRouteMatcher: () => () => false,
  clerkMiddleware: () => () => 'clerk',
}));
jest.mock('next/server', () => ({ NextResponse: { next: () => 'next' } }));

describe('WebAdmin middleware entry', () => {
  const node = process.env.NODE_ENV;
  const flag = process.env.CLERK_AUTH_ENABLED;
  afterEach(() => {
    Reflect.set(process.env, 'NODE_ENV', node);
    if (flag === undefined) delete process.env.CLERK_AUTH_ENABLED;
    else process.env.CLERK_AUTH_ENABLED = flag;
  });
  it.each([
    ['development', undefined, 'clerk'], ['development', 'true', 'clerk'], ['development', 'oops', 'clerk'],
    ['development', 'false', 'next'], ['production', 'false', 'clerk'],
  ])('dispatches %s with flag %s to %s', (environment, enabled, expected) => {
    Reflect.set(process.env, 'NODE_ENV', environment);
    if (enabled === undefined) delete process.env.CLERK_AUTH_ENABLED;
    else process.env.CLERK_AUTH_ENABLED = enabled;
    const req = { nextUrl: { pathname: '/api/auth/ephemeral-master-key' } } as NextRequest;
    expect(proxy(req, {} as NextFetchEvent)).toBe(expected);
  });
});
