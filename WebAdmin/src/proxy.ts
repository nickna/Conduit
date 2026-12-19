import { clerkMiddleware, createRouteMatcher } from '@clerk/nextjs/server';
import { NextResponse, type NextRequest, type NextFetchEvent } from 'next/server';
import { isLocalAdminAccess } from '@/lib/server/site-admin-auth';

const isPublicRoute = createRouteMatcher([
  '/access-denied',
  '/api/auth/grafana', // Returns explicit status codes for the Nginx auth subrequest
]);
const requiresApiStatus = createRouteMatcher([
  '/api/batches', '/api/batches/(.*)', '/api/auth/ephemeral-key', '/api/auth/ephemeral-master-key',
]);

const authenticatedProxy = clerkMiddleware(async (auth, req) => {
  if (!isPublicRoute(req)) {
    // Get auth state
    const { userId, sessionClaims, redirectToSignIn } = await auth();
    
    // If not authenticated, redirect to sign-in
    if (!userId) {
      if (requiresApiStatus(req)) return new NextResponse(null, { status: 401 });
      return redirectToSignIn();
    }
    
    // Check if user has admin access
    const metadata = sessionClaims?.metadata as { siteadmin?: boolean } | undefined;
    const isAdmin = metadata?.siteadmin === true;
    
    // If not admin, redirect to access-denied
    if (!isAdmin) {
      if (requiresApiStatus(req)) return new NextResponse(null, { status: 403 });
      return NextResponse.redirect(new URL('/access-denied', req.url));
    }
  }
}, { jwtKey: process.env.CLERK_JWT_KEY });

export default function proxy(req: NextRequest, event: NextFetchEvent) {
  // Container liveness must work independently of identity-provider availability.
  if (req.nextUrl.pathname === '/api/health' || isLocalAdminAccess()) return NextResponse.next();
  return authenticatedProxy(req, event);
}

export const config = {
  matcher: ['/((?!.*\\..*|_next).*)', '/', '/(api|trpc)(.*)'],
};
