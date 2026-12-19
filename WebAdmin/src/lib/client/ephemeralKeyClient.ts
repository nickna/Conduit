/**
 * Client for managing ephemeral API keys for direct browser-to-Gateway API communication
 */
import {
  parseCriticalResponse,
  webAdminEphemeralKeySchema,
} from '@/lib/api-transport/critical-response-validation';

interface EphemeralKeyCache {
  key: string;
  expiresAt: Date;
  gatewayApiUrl: string;
}

class EphemeralKeyClient {
  private cache: EphemeralKeyCache | null = null;
  private refreshPromise: Promise<EphemeralKeyCache> | null = null;

  /**
   * Request a new ephemeral key from the WebAdmin backend
   */
  private async requestNewKey(purpose?: string): Promise<EphemeralKeyCache> {
    const response = await fetch('/api/auth/ephemeral-key', {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
      },
      body: JSON.stringify({ purpose: purpose ?? 'chat-streaming' }),
    });

    if (!response.ok) {
      if (response.status === 402) throw new Error('The WebAdmin key group needs funds.');
      if (response.status === 409) throw new Error('Check the configured WebAdmin key in Virtual Keys.');
      throw new Error(`Failed to obtain Gateway access (HTTP ${response.status}).`);
    }

    const data = parseCriticalResponse(
      webAdminEphemeralKeySchema,
      await response.json(),
      'WebAdmin ephemeral-key issuance',
    );

    return {
      key: data.ephemeralKey,
      expiresAt: new Date(data.expiresAt),
      gatewayApiUrl: data.coreApiUrl, // API returns coreApiUrl for backward compatibility
    };
  }

  /**
   * Get a valid ephemeral key, either from cache or by requesting a new one
   * Automatically handles expiration and refresh
   */
  async getKey(purpose?: string): Promise<{ key: string; gatewayApiUrl: string }> {
    // If we're already refreshing, wait for that to complete
    if (this.refreshPromise) {
      const result = await this.refreshPromise;
      return { key: result.key, gatewayApiUrl: result.gatewayApiUrl };
    }

    // Check if we have a cached key that's still valid
    // We consider it expired 30 seconds before actual expiry to avoid edge cases
    if (this.cache) {
      const now = new Date();
      const expiryBuffer = new Date(this.cache.expiresAt.getTime() - 30000); // 30 seconds buffer

      if (now < expiryBuffer) {
        return { key: this.cache.key, gatewayApiUrl: this.cache.gatewayApiUrl };
      }
    }

    // Need to refresh the key
    try {
      this.refreshPromise = this.requestNewKey(purpose);
      this.cache = await this.refreshPromise;
      return { key: this.cache.key, gatewayApiUrl: this.cache.gatewayApiUrl };
    } finally {
      this.refreshPromise = null;
    }
  }

  /** Concurrent tasks rejecting the same token must share its replacement. */
  refreshRejectedKey(rejectedKey: string) {
    if (this.cache?.key === rejectedKey) this.cache = null;
    return this.getKey('video-generation');
  }

  /**
   * Clear the cached key (useful after errors)
   */
  clearCache(): void {
    this.cache = null;
    this.refreshPromise = null;
  }

  /**
   * Make a direct request to the Gateway API using an ephemeral key
   * Only safe reads may be repeated after refreshing a rejected key.
   */
  async makeDirectRequest(
    endpoint: string,
    options: RequestInit & { retryOnAuth?: boolean } = { retryOnAuth: true }
  ): Promise<Response> {
    const { key, gatewayApiUrl } = await this.getKey();

    const headers = new Headers(options.headers);
    // Use Authorization Bearer header for ephemeral keys (unified with regular keys)
    headers.set('Authorization', `Bearer ${key}`);

    const requestOptions: RequestInit = {
      ...options,
      headers,
    };

    const response = await fetch(`${gatewayApiUrl}${endpoint}`, requestOptions);

    const method = options.method?.toUpperCase() ?? 'GET';
    if (response.status === 401 && (method === 'GET' || method === 'HEAD') &&
        options.retryOnAuth !== false && !options.signal?.aborted) {
      const { key: newKey, gatewayApiUrl: newGatewayApiUrl } = await this.refreshRejectedKey(key);
      const newHeaders = new Headers(requestOptions.headers);
      newHeaders.set('Authorization', `Bearer ${newKey}`);
      requestOptions.headers = newHeaders;

      return fetch(`${newGatewayApiUrl}${endpoint}`, requestOptions);
    }

    return response;
  }

  /**
   * Create a streaming request to the Gateway API
   * Returns the Response object for SSE streaming
   */
  async createStreamingRequest(
    endpoint: string,
    body: unknown,
    signal?: AbortSignal
  ): Promise<Response> {
    return this.makeDirectRequest(endpoint, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        'Accept': 'text/event-stream',
      },
      body: JSON.stringify(body),
      signal,
    });
  }
}

// Export singleton instance
export const ephemeralKeyClient = new EphemeralKeyClient();

// Export the class for testing
export { EphemeralKeyClient };
