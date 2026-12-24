import type { components } from '@/generated/admin-api';

/** Function provider type (e.g., Exa, Tavily) */
export const FunctionProviderType = {
  Exa: 'exa',
  Perplexity: 'perplexity',
  CustomRAG: 'customRAG',
  Tavily: 'tavily',
  Mcp: 'mcp',
  Custom: 'custom',
} as const;
export type FunctionProviderType = (typeof FunctionProviderType)[keyof typeof FunctionProviderType];

/** Function purpose category */
export const FunctionPurpose = {
  Search: 'search',
  Answer: 'answer',
  ContentRetrieval: 'contentRetrieval',
  RAG: 'rag',
} as const;
export type FunctionPurpose = (typeof FunctionPurpose)[keyof typeof FunctionPurpose];

/** Function execution mode */
export const FunctionExecutionMode = {
  Synchronous: 'synchronous',
  Asynchronous: 'asynchronous',
} as const;
export type FunctionExecutionMode = (typeof FunctionExecutionMode)[keyof typeof FunctionExecutionMode];

/** Function execution state */
export const ExecutionState = {
  Pending: 'pending',
  Running: 'running',
  Completed: 'completed',
  Failed: 'failed',
  Cancelled: 'cancelled',
  TimedOut: 'timedOut',
} as const;
export type ExecutionState = (typeof ExecutionState)[keyof typeof ExecutionState];

/** Function cost pricing model */
export const FunctionPricingModel = {
  FlatRate: 'flatRate',
  PerResult: 'perResult',
  PerToken: 'perToken',
  TimeBased: 'timeBased',
  Tiered: 'tiered',
  Hybrid: 'hybrid',
} as const;
export type FunctionPricingModel = (typeof FunctionPricingModel)[keyof typeof FunctionPricingModel];

// ============================================================================
// Function Configuration
// ============================================================================

export interface FunctionConfigurationDto {
  id: number;
  configurationName: string;
  providerType: FunctionProviderType;
  purpose: FunctionPurpose;
  description?: string;
  defaultExecutionMode: FunctionExecutionMode;
  timeoutSeconds?: number | null;
  cacheTtlMinutes?: number | null;
  maxRetries?: number | null;
  baseUrl?: string | null;
  isEnabled: boolean;
  providerSettings?: string | null; // JSON
  parameterSchema?: string | null; // JSON Schema
  createdAt: string;
  updatedAt: string;
}

export interface CreateFunctionConfigurationDto {
  configurationName: string;
  providerType: FunctionProviderType;
  purpose: FunctionPurpose;
  description?: string;
  defaultExecutionMode?: FunctionExecutionMode; // Default: Synchronous
  timeoutSeconds?: number; // Default: 30
  isEnabled?: boolean; // Default: true
  baseUrl?: string; // Server URL — required for MCP (the remote MCP server endpoint)
  providerSettings?: string; // JSON
  parameterSchema?: string; // JSON Schema
}

export interface UpdateFunctionConfigurationDto {
  configurationName?: string;
  purpose?: FunctionPurpose;
  description?: string;
  defaultExecutionMode?: FunctionExecutionMode;
  timeoutSeconds?: number;
  isEnabled?: boolean;
  baseUrl?: string; // Server URL — required for MCP
  providerSettings?: string; // JSON
  parameterSchema?: string; // JSON Schema
}

// ============================================================================
// Function Credential
// ============================================================================

type Credential = components['schemas']['FunctionCredentialDto'];
export type FunctionCredentialDto = Credential & Required<Pick<Credential,
  'id' | 'providerType' | 'isPrimary' | 'isEnabled' | 'functionAccountGroup'>>;
export type CreateFunctionCredentialDto = components['schemas']['CreateFunctionCredentialRequest'];
export type UpdateFunctionCredentialDto = components['schemas']['UpdateFunctionCredentialRequest'];
export type TestCredentialRequestDto = components['schemas']['TestFunctionCredentialRequest'];
export type TestCredentialResponseDto = components['schemas']['FunctionCredentialTestResultDto'];

// ============================================================================
// Function Cost
// ============================================================================

interface FunctionRate {
  costPerExecution?: number | null;
  costPerResult?: number | null;
  costPerToken?: number | null;
  costPerMinute?: number | null;
  tieredPricing?: string;
  pricingConfiguration?: string;
}

export interface FunctionCostDto extends FunctionRate {
  id: number;
  costName: string;
  providerType: FunctionProviderType;
  purpose?: FunctionPurpose;
  pricingModel: FunctionPricingModel;
  pricingConfiguration: string;
  functionConfigurationIds: number[];
  isActive: boolean;
  priority: number;
  effectiveDate: string;
  expiryDate?: string;
  description?: string;
  createdAt: string;
  updatedAt: string;
}

export interface CreateFunctionCostDto extends FunctionRate {
  costName: string;
  providerType: FunctionProviderType;
  purpose?: FunctionPurpose | null;
  pricingModel: FunctionPricingModel;
  functionConfigurationIds?: number[];
  isActive?: boolean;
  priority?: number;
  effectiveDate?: string;
  expiryDate?: string | null;
  description?: string | null;
}

export type UpdateFunctionCostDto = Partial<Omit<CreateFunctionCostDto, 'providerType'>>;

// ============================================================================
// Function Execution
// ============================================================================

export interface FunctionExecutionDto {
  id: string; // Guid
  functionId: number;
  status: ExecutionState;
  input?: Record<string, unknown>;
  output?: Record<string, unknown>;
  error?: string;
  createdAt: string;
  startedAt?: string;
  completedAt?: string;
  durationMs?: number;
  cost: {
    estimated?: number;
    actual?: number;
    currency: string;
    breakdown?: Record<string, unknown>;
  };
  admin: {
    virtualKeyId: number;
    executionMode: FunctionExecutionMode;
    retryCount: number;
    nextRetryAt?: string | null;
    leasedBy?: string | null;
    leaseExpiresAt?: string | null;
    version: number;
    webhookUrl?: string | null;
    webhookDelivered: boolean;
    progressPercentage?: number | null;
    statusMessage?: string | null;
  };
}
