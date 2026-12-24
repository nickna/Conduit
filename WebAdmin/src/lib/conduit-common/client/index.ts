// Client configuration types
export type {
  Logger,
  CacheProvider,
  RetryConfig,
  RequestConfigInfo,
  ResponseInfo,
  ClientLifecycleCallbacks,
  BaseClientOptions,
} from "./types";

// Base API client
export { BaseApiClient, type BaseRequestOptions } from "./BaseApiClient";
export {
  ContractApiClient,
  recreateContractErrorResponse,
  type ContractOperation,
  type ContractOperationOptions,
  type ContractRequestOptions,
  type ContractResult,
} from "./ContractApiClient";

// Base client configuration types
export type { BaseApiClientConfig } from "./base-client-config";

// Retry strategy types and utilities
export {
  RetryStrategyType,
  calculateRetryDelay,
  getMaxRetries,
  shouldRetryWithStrategy,
  DEFAULT_RETRY_STRATEGIES,
} from "./retry-strategy";

export type {
  RetryStrategy,
  FixedDelayConfig,
  ExponentialBackoffConfig,
  CustomDelaysConfig,
} from "./retry-strategy";
