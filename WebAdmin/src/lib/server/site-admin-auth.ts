import { auth } from '@clerk/nextjs/server';

export function isLocalAdminAccess(environment = process.env): boolean {
  return environment.NODE_ENV === 'development' && environment.CLERK_AUTH_ENABLED === 'false';
}

type Operator =
  | { kind: 'local' | 'authenticated'; actor: string }
  | { kind: 'denied'; status: 401 | 403 };

export async function webAdminOperator(): Promise<Operator> {
  if (isLocalAdminAccess()) return { kind: 'local', actor: 'development-siteadmin' };
  const { userId, sessionClaims } = await auth();
  if (!userId) return { kind: 'denied', status: 401 };
  if ((sessionClaims?.metadata as { siteadmin?: boolean } | undefined)?.siteadmin !== true) {
    return { kind: 'denied', status: 403 };
  }
  return { kind: 'authenticated', actor: userId };
}
