/**
 * Base client configuration types for SDK HTTP clients
 */

import type { Logger, CacheProvider, ClientLifecycleCallbacks } from "./types";
import type { RetryStrategy } from "./retry-strategy";

/**
 * Base configuration shared by all API clients
 */
export interface BaseApiClientConfig extends ClientLifecycleCallbacks {
  /** Base URL for API requests (trailing slash will be removed) */
  baseUrl: string;

  /** Request timeout in milliseconds (default: 60000) */
  timeout?: number;

  /** Default headers included with all requests */
  defaultHeaders?: Record<string, string>;

  /** Retry strategy configuration */
  retryStrategy?: RetryStrategy;

  /** Enable debug logging (default: false) */
  debug?: boolean;

  /** Optional logger for structured logging */
  logger?: Logger;

  /** Optional cache provider for response caching */
  cache?: CacheProvider;
}
