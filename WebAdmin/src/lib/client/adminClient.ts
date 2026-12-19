import { ConduitAdminClient } from '@/lib/admin-api';
import { useCallback } from 'react';
import {
  parseCriticalResponse,
  webAdminEphemeralMasterKeySchema,
} from '@/lib/api-transport/critical-response-validation';

async function issueCredential(signal?: AbortSignal) {
  const response = await fetch('/api/auth/ephemeral-master-key', {
    method: 'POST',
    signal,
    headers: {
      'Content-Type': 'application/json',
    },
    body: JSON.stringify({
      purpose: 'frontend-admin-api-call'
    }),
  });

  if (!response.ok) {
    const errorText = await response.text().catch(() => 'Unknown error');
    throw new Error(`Failed to generate ephemeral master key: ${response.status} ${errorText}`);
  }

  return parseCriticalResponse(
    webAdminEphemeralMasterKeySchema,
    await response.json(),
    'WebAdmin ephemeral master-key issuance',
  );
}

export async function createAdminClient(): Promise<ConduitAdminClient> {
  // The first issuance also supplies the browser-facing Admin URL. Claim its
  // credential synchronously so concurrent calls cannot share it.
  const first = await issueCredential();
  let firstAvailable = true;
  return new ConduitAdminClient({
    baseUrl: first.adminApiUrl,
    masterKey: first.ephemeralMasterKey,
    timeout: 60000,
    retries: 0,
    onRequest: async request => {
      if (firstAvailable) {
        firstAvailable = false;
        request.headers['X-Master-Key'] = first.ephemeralMasterKey;
        return;
      }
      const next = await issueCredential(request.signal);
      if (next.adminApiUrl !== first.adminApiUrl) throw new Error('Admin API URL changed. Reload WebAdmin.');
      request.headers['X-Master-Key'] = next.ephemeralMasterKey;
    },
  });
}

/**
 * Executes an operation with a fresh local Admin client.
 * Automatically handles ephemeral key generation and client creation
 * 
 * @param operation - Function that uses the local Admin client
 * @returns Promise resolving to the operation result
 * 
 * @example
 * ```typescript
 * // Get system health
 * const health = await withAdminClient(client => client.system.getHealth());
 * 
 * // Create virtual key
 * const virtualKey = await withAdminClient(client => 
 *   client.virtualKeys.create({ keyName: 'Test Key', virtualKeyGroupId: 1 })
 * );
 * ```
 */
export async function withAdminClient<T>(
  operation: (client: ConduitAdminClient) => Promise<T>
): Promise<T> {
  const adminClient = await createAdminClient();
  return operation(adminClient);
}

/**
 * Custom hook for using the local Admin client in React components.
 * Provides a function to execute operations with fresh ephemeral keys
 */
export function useAdminClient() {
  const executeWithAdmin = useCallback(async <T>(
    operation: (client: ConduitAdminClient) => Promise<T>
  ): Promise<T> => {
    return withAdminClient(operation);
  }, []); // Empty deps - function never needs to change since it only calls withAdminClient

  return { executeWithAdmin };
}
