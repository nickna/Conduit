import type { Metadata, Viewport } from 'next';
import { isLocalAdminAccess } from '@/lib/server/site-admin-auth';
import { ColorSchemeScript } from '@mantine/core';
import { ClerkProvider } from '@clerk/nextjs';
import { MantineProvider } from '@/lib/providers/MantineProvider';
import { QueryProvider } from '@/lib/providers/QueryProvider';
import { ThemeProvider } from '@/contexts/ThemeContext';
import { AuthProvider } from '@/contexts/AuthContext';
import { ErrorBoundary } from '@/components/error/ErrorBoundary';
import { ErrorHandlerInitializer } from '@/components/error/ErrorHandlerInitializer';
import { ConditionalLayout } from '@/components/layout/ConditionalLayout';
import './globals.css';

// Force dynamic rendering for all pages since we use authentication
export const dynamic = 'force-dynamic';

export const metadata: Metadata = {
  title: 'Conduit WebAdmin',
  description: 'Next.js WebAdmin for Conduit LLM Platform',
};

export const viewport: Viewport = {
  width: 'device-width',
  initialScale: 1,
};

export default function RootLayout({
  children,
}: {
  children: React.ReactNode;
}) {
  // Server-side check - secure and not accessible to client
  const isAuthDisabled = isLocalAdminAccess();
  
  const content = (
    <AuthProvider isAuthDisabled={isAuthDisabled}>
      <QueryProvider>
        <ThemeProvider>
          <MantineProvider>
            <ErrorBoundary>
              <ErrorHandlerInitializer />
              <ConditionalLayout>
                {children}
              </ConditionalLayout>
            </ErrorBoundary>
          </MantineProvider>
        </ThemeProvider>
      </QueryProvider>
    </AuthProvider>
  );

  return (
    <html lang="en" suppressHydrationWarning>
      <head>
        <ColorSchemeScript defaultColorScheme="auto" />
      </head>
      <body suppressHydrationWarning>
        {isAuthDisabled ? content : <ClerkProvider>{content}</ClerkProvider>}
      </body>
    </html>
  );
}
