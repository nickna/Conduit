import { readAllPages, type PageQuery } from '../client/pagination';
import type { FetchBaseApiClient } from '../client/FetchBaseApiClient';
import type { components } from '@/generated/admin-api';
import type { RequestConfig } from '../client/types';
import { HttpMethod } from '../client/HttpMethod';
import {
  type FunctionConfigurationDto, type CreateFunctionConfigurationDto, type UpdateFunctionConfigurationDto,
  type FunctionCredentialDto, type CreateFunctionCredentialDto, type UpdateFunctionCredentialDto,
  type TestCredentialRequestDto, type TestCredentialResponseDto, type FunctionCostDto,
  type CreateFunctionCostDto, type UpdateFunctionCostDto, type FunctionExecutionDto,
  FunctionProviderType, ExecutionState,
} from '../models/functions';
import { ValidationError } from '../utils/errors';
import { validateRequired, validateStringLength } from '../utils/validation';

type ConfigurationWire = components['schemas']['FunctionConfigurationDto'];
type CreateConfigurationWire = components['schemas']['CreateFunctionConfigurationRequest'];
type UpdateConfigurationWire = components['schemas']['UpdateFunctionConfigurationRequest'];
type CredentialWire = components['schemas']['FunctionCredentialDto'];
type CostWire = components['schemas']['FunctionCostDto'];
type CreateCostWire = components['schemas']['CreateFunctionCostDto'];
type UpdateCostWire = components['schemas']['UpdateFunctionCostDto'];
type ExecutionWire = components['schemas']['AdminFunctionExecutionDto'];

const stringifyStructuredJson = (value: Record<string, unknown> | null | undefined): string | null =>
  value === null || value === undefined ? null : JSON.stringify(value);

const parseStructuredJson = (value: string | null | undefined, field: string): Record<string, unknown> | undefined => {
  if (value === null || value === undefined || value.trim() === '') return undefined;
  try {
    const parsed: unknown = JSON.parse(value);
    if (typeof parsed !== 'object' || parsed === null || Array.isArray(parsed)) {
      throw new Error('must be an object');
    }
    return parsed as Record<string, unknown>;
  } catch {
    throw new ValidationError(`${field} must be a valid JSON object`);
  }
};

function configurationFromWire(value: ConfigurationWire): FunctionConfigurationDto {
  if (!value.id || !value.providerType || !value.purpose || !value.defaultExecutionMode) {
    throw new ValidationError('Incomplete function configuration returned by Admin');
  }
  return {
    ...value,
    id: value.id,
    providerType: value.providerType,
    purpose: value.purpose,
    defaultExecutionMode: value.defaultExecutionMode,
    description: value.description ?? undefined,
    isEnabled: value.isEnabled ?? false,
    providerSettings: stringifyStructuredJson(value.providerSettings),
    parameterSchema: stringifyStructuredJson(value.parameterSchema),
    createdAt: value.createdAt ?? '',
    updatedAt: value.updatedAt ?? '',
  };
}

function credentialFromWire(value: CredentialWire): FunctionCredentialDto {
  if (!value.id || !value.providerType) {
    throw new ValidationError('Admin returned a credential without an ID or provider. Check the Admin API version.');
  }
  return {
    ...value,
    id: value.id,
    providerType: value.providerType,
    isPrimary: value.isPrimary ?? false,
    isEnabled: value.isEnabled ?? false,
    functionAccountGroup: value.functionAccountGroup ?? 0,
  };
}

const executionFromWire = (value: ExecutionWire): FunctionExecutionDto => ({
  id: value.id ?? '',
  functionId: value.functionId ?? 0,
  status: value.status ?? ExecutionState.Pending,
  input: value.input ?? undefined,
  output: value.output ?? undefined,
  error: value.error ?? undefined,
  createdAt: value.createdAt ?? '',
  startedAt: value.startedAt ?? undefined,
  completedAt: value.completedAt ?? undefined,
  durationMs: value.durationMs ?? undefined,
  cost: {
    estimated: value.cost?.estimated ?? undefined,
    actual: value.cost?.actual ?? undefined,
    currency: value.cost?.currency ?? 'USD',
    breakdown: value.cost?.breakdown ?? undefined,
  },
  admin: {
    virtualKeyId: value.admin?.virtualKeyId ?? 0,
    executionMode: value.admin?.executionMode ?? 'synchronous',
    retryCount: value.admin?.retryCount ?? 0,
    nextRetryAt: value.admin?.nextRetryAt,
    leasedBy: value.admin?.leasedBy,
    leaseExpiresAt: value.admin?.leaseExpiresAt,
    version: value.admin?.version ?? 0,
    webhookUrl: value.admin?.webhookUrl,
    webhookDelivered: value.admin?.webhookDelivered ?? false,
    progressPercentage: value.admin?.progressPercentage,
    statusMessage: value.admin?.statusMessage,
  },
});
function costFromWire(value: CostWire): FunctionCostDto {
  if (!value.id || !value.providerType || !value.pricingModel || !value.effectiveDate) {
    throw new ValidationError('Incomplete function price returned by Admin');
  }
  return {
    ...value,
    id: value.id,
    providerType: value.providerType,
    pricingModel: value.pricingModel,
    purpose: value.purpose ?? undefined,
    isActive: value.isActive ?? false,
    priority: value.priority ?? 0,
    effectiveDate: value.effectiveDate,
    functionConfigurationIds: value.functionConfigurationIds ?? [],
    tieredPricing: stringifyStructuredJson(value.tieredPricing) ?? undefined,
    pricingConfiguration: JSON.stringify(value.pricingConfiguration ?? {}),
    expiryDate: value.expiryDate ?? undefined,
    description: value.description ?? undefined,
    createdAt: value.createdAt ?? '',
    updatedAt: value.updatedAt ?? '',
  };
}

function structuredRates(data: UpdateFunctionCostDto) {
  return {
    pricingConfiguration: parseStructuredJson(data.pricingConfiguration, 'pricingConfiguration'),
    tieredPricing: parseStructuredJson(data.tieredPricing, 'tieredPricing'),
  };
}

function validateCreateConfiguration(data: CreateFunctionConfigurationDto): void {
  validateRequired(data, ['configurationName', 'providerType', 'purpose']);
  validateStringLength(data.configurationName, 1, 255, 'configurationName');
  if (data.timeoutSeconds !== undefined && data.timeoutSeconds < 1) throw new ValidationError('timeoutSeconds must be at least 1');
}
function validateCreateCredential(data: CreateFunctionCredentialDto): void {
  validateRequired(data, ['providerType', 'keyName']);
  validateStringLength(data.keyName ?? '', 1, 255, 'keyName');
  if (data.apiKey) validateStringLength(data.apiKey, 1, 1000, 'apiKey');
}
function validateCreateCost(data: CreateFunctionCostDto): void {
  validateRequired(data, ['costName', 'providerType', 'pricingModel']);
  validateStringLength(data.costName, 1, 255, 'costName');
}

export class FetchFunctionConfigurationsService {
  constructor(private readonly client: FetchBaseApiClient) {}
  async getSupportedProviders(config?: RequestConfig) {
    return this.client.executeContractRead('/v1/admin/function-configurations/providers',
      (c, o) => c.GET('/v1/admin/function-configurations/providers', o), config);
  }
  async previewDeletion(id: number, config?: RequestConfig) {
    return this.client.executeContractRead(`/v1/admin/function-configurations/deletion-preview/${id}`,
      (c, o) => c.GET('/v1/admin/function-configurations/deletion-preview/{id}', {
        ...o, params: { path: { id } },
      }), config);
  }
  async list(config?: RequestConfig): Promise<FunctionConfigurationDto[]> {
    const rows = await readAllPages(query => this.client.executeContractRead(
      '/v1/admin/function-configurations',
      (c, o) => c.GET('/v1/admin/function-configurations', { ...o, params: { query } }), config,
    ), config?.signal);
    return rows.map(configurationFromWire);
  }
  async getById(id: number, config?: RequestConfig): Promise<FunctionConfigurationDto> {
    const data = await this.client.executeContractRead(`/v1/admin/function-configurations/${id}`, (c, o) => c.GET('/v1/admin/function-configurations/{id}', { ...o, params: { path: { id } } }), config);
    return configurationFromWire(data);
  }
  async getByProvider(providerType: FunctionProviderType, config?: RequestConfig): Promise<FunctionConfigurationDto[]> {
    const rows = await readAllPages(query => this.client.executeContractRead(
      `/v1/admin/function-configurations/provider/${encodeURIComponent(providerType)}`,
      (c, o) => c.GET('/v1/admin/function-configurations/provider/{providerType}', { ...o, params: { path: { providerType }, query } }), config,
    ), config?.signal);
    return rows.map(configurationFromWire);
  }
  async create(data: CreateFunctionConfigurationDto, config?: RequestConfig): Promise<FunctionConfigurationDto> {
    validateCreateConfiguration(data);
    const body = {
      ...data,
      providerSettings: parseStructuredJson(data.providerSettings, 'providerSettings'),
      parameterSchema: parseStructuredJson(data.parameterSchema, 'parameterSchema'),
    } satisfies CreateConfigurationWire;
    const result = await this.client.executeContractOperation<ConfigurationWire, CreateConfigurationWire>('/v1/admin/function-configurations', HttpMethod.POST, (c, o) => c.POST('/v1/admin/function-configurations', { ...o, body }), config, body);
    return configurationFromWire(result);
  }
  async update(id: number, data: UpdateFunctionConfigurationDto, config?: RequestConfig): Promise<FunctionConfigurationDto> {
    const body = {
      ...data,
      providerSettings: parseStructuredJson(data.providerSettings, 'providerSettings'),
      parameterSchema: parseStructuredJson(data.parameterSchema, 'parameterSchema'),
    } satisfies UpdateConfigurationWire;
    const result = await this.client.executeContractOperation<ConfigurationWire, UpdateConfigurationWire>(`/v1/admin/function-configurations/${id}`, HttpMethod.PATCH, (c, o) => c.PATCH('/v1/admin/function-configurations/{id}', { ...o, params: { path: { id } }, body }), config, body);
    return configurationFromWire(result);
  }
  async deleteById(id: number, config?: RequestConfig): Promise<void> {
    return this.client.executeContractOperation(`/v1/admin/function-configurations/${id}`, HttpMethod.DELETE, (c, o) => c.DELETE('/v1/admin/function-configurations/{id}', { ...o, params: { path: { id } } }), config);
  }
}

export class FetchFunctionCredentialsService {
  constructor(private readonly client: FetchBaseApiClient) {}
  async list(config?: RequestConfig): Promise<FunctionCredentialDto[]> {
    return readAllPages(query => this.listPage(query, config), config?.signal);
  }
  async listPage(query: PageQuery, config?: RequestConfig) {
    const result = await this.client.executeContractRead(
      '/v1/admin/function-credentials',
      (c, o) => c.GET('/v1/admin/function-credentials', { ...o, params: { query } }), config,
    );
    return { ...result, data: result.data.map(credentialFromWire) };
  }
  async getById(id: number, config?: RequestConfig): Promise<FunctionCredentialDto> { const data = await this.client.executeContractRead(`/v1/admin/function-credentials/${id}`, (c, o) => c.GET('/v1/admin/function-credentials/{id}', { ...o, params: { path: { id } } }), config); return credentialFromWire(data); }
  async getByConfiguration(functionConfigurationId: number, config?: RequestConfig): Promise<FunctionCredentialDto[]> {
    const rows = await readAllPages(query => this.client.executeContractRead(
      `/v1/admin/function-credentials/configuration/${functionConfigurationId}`,
      (c, o) => c.GET('/v1/admin/function-credentials/configuration/{functionConfigurationId}', { ...o, params: { path: { functionConfigurationId }, query } }), config,
    ), config?.signal);
    return rows.map(credentialFromWire);
  }
  async create(body: CreateFunctionCredentialDto, config?: RequestConfig): Promise<FunctionCredentialDto> {
    validateCreateCredential(body);
    const saved = await this.client.executeContractOperation<CredentialWire, CreateFunctionCredentialDto>(
      '/v1/admin/function-credentials', HttpMethod.POST,
      (c, o) => c.POST('/v1/admin/function-credentials', { ...o, body }), config, body);
    return credentialFromWire(saved);
  }
  async update(id: number, body: UpdateFunctionCredentialDto, config?: RequestConfig): Promise<FunctionCredentialDto> {
    const saved = await this.client.executeContractOperation<CredentialWire, UpdateFunctionCredentialDto>(
      `/v1/admin/function-credentials/${id}`, HttpMethod.PATCH,
      (c, o) => c.PATCH('/v1/admin/function-credentials/{id}', { ...o, params: { path: { id } }, body }), config, body);
    return credentialFromWire(saved);
  }
  async deleteById(id: number, config?: RequestConfig): Promise<void> { return this.client.executeContractOperation(`/v1/admin/function-credentials/${id}`, HttpMethod.DELETE, (c, o) => c.DELETE('/v1/admin/function-credentials/{id}', { ...o, params: { path: { id } } }), config); }
  async testCredential(data: TestCredentialRequestDto, config?: RequestConfig): Promise<TestCredentialResponseDto> { return this.client.executeContractOperation('/v1/admin/function-credentials/test', HttpMethod.POST, (c, o) => c.POST('/v1/admin/function-credentials/test', { ...o, body: data }), config, data); }
}

export class FetchFunctionCostsService {
  constructor(private readonly client: FetchBaseApiClient) {}
  async list(config?: RequestConfig): Promise<FunctionCostDto[]> {
    const rows = await readAllPages(query => this.client.executeContractRead(
      '/v1/admin/function-costs',
      (c, o) => c.GET('/v1/admin/function-costs', { ...o, params: { query } }), config,
    ), config?.signal);
    return rows.map(costFromWire);
  }
  async getById(id: number, config?: RequestConfig): Promise<FunctionCostDto> { const data = await this.client.executeContractRead(`/v1/admin/function-costs/${id}`, (c, o) => c.GET('/v1/admin/function-costs/{id}', { ...o, params: { path: { id } } }), config); return costFromWire(data); }
  async getByConfiguration(functionConfigurationId: number, config?: RequestConfig): Promise<FunctionCostDto> { const data = await this.client.executeContractRead(`/v1/admin/function-costs/configuration/${functionConfigurationId}`, (c, o) => c.GET('/v1/admin/function-costs/configuration/{functionConfigurationId}', { ...o, params: { path: { functionConfigurationId } } }), config); return costFromWire(data); }
  async create(data: CreateFunctionCostDto, config?: RequestConfig): Promise<FunctionCostDto> {
    validateCreateCost(data);
    const body: CreateCostWire = { ...data, ...structuredRates(data) };
    const result = await this.client.executeContractOperation<CostWire, CreateCostWire>(
      '/v1/admin/function-costs', HttpMethod.POST,
      (c, o) => c.POST('/v1/admin/function-costs', { ...o, body }), config, body,
    );
    return costFromWire(result);
  }
  async update(id: number, data: UpdateFunctionCostDto, config?: RequestConfig): Promise<FunctionCostDto> {
    const body: UpdateCostWire = { ...data, ...structuredRates(data) };
    const result = await this.client.executeContractOperation<CostWire, UpdateCostWire>(
      `/v1/admin/function-costs/${id}`, HttpMethod.PATCH,
      (c, o) => c.PATCH('/v1/admin/function-costs/{id}', { ...o, params: { path: { id } }, body }), config, body,
    );
    return costFromWire(result);
  }
  async deleteById(id: number, config?: RequestConfig): Promise<void> { return this.client.executeContractOperation(`/v1/admin/function-costs/${id}`, HttpMethod.DELETE, (c, o) => c.DELETE('/v1/admin/function-costs/{id}', { ...o, params: { path: { id } } }), config); }
  async clearCache(config?: RequestConfig): Promise<{ message: string }> { return this.client.executeContractOperation('/v1/admin/function-costs/cache/clear', HttpMethod.POST, (c, o) => c.POST('/v1/admin/function-costs/cache/clear', o), config); }
}

export class FetchFunctionExecutionsService {
  constructor(private readonly client: FetchBaseApiClient) {}
  async getById(id: string, config?: RequestConfig): Promise<FunctionExecutionDto> { const data = await this.client.executeContractRead(`/v1/admin/function-executions/${encodeURIComponent(id)}`, (c, o) => c.GET('/v1/admin/function-executions/{id}', { ...o, params: { path: { id } } }), config); return executionFromWire(data); }
  async getByConfiguration(functionConfigurationId: number, config?: RequestConfig): Promise<FunctionExecutionDto[]> {
    return readAllPages(query => this.getByConfigurationPage(functionConfigurationId, query, config), config?.signal);
  }
  async getByConfigurationPage(functionConfigurationId: number, query: PageQuery, config?: RequestConfig) {
    const result = await this.client.executeContractRead(
      `/v1/admin/function-executions/configuration/${functionConfigurationId}`,
      (c, o) => c.GET('/v1/admin/function-executions/configuration/{functionConfigurationId}', { ...o, params: { path: { functionConfigurationId }, query } }), config,
    );
    return { ...result, data: result.data.map(executionFromWire) };
  }
  async getByState(state: ExecutionState, config?: RequestConfig): Promise<FunctionExecutionDto[]> {
    return readAllPages(query => this.getByStatePage(state, query, config), config?.signal);
  }
  async getByStatePage(state: ExecutionState, query: PageQuery, config?: RequestConfig) {
    const result = await this.client.executeContractRead(
      `/v1/admin/function-executions/state/${encodeURIComponent(state)}`,
      (c, o) => c.GET('/v1/admin/function-executions/state/{state}', { ...o, params: { path: { state }, query } }), config,
    );
    return { ...result, data: result.data.map(executionFromWire) };
  }
  async previewCleanup(query: ExecutionCleanupScope, config?: RequestConfig) {
    return this.client.executeContractRead('/v1/admin/function-executions/cleanup',
      (c, o) => c.GET('/v1/admin/function-executions/cleanup', { ...o, params: { query } }), config);
  }
  async cleanup(query: ExecutionCleanupScope & { cutoff: string; expectedCount: number }, config?: RequestConfig) {
    return this.client.executeContractOperation('/v1/admin/function-executions/cleanup', HttpMethod.DELETE,
      (c, o) => c.DELETE('/v1/admin/function-executions/cleanup', { ...o, params: { query } }), config);
  }
}

interface ExecutionCleanupScope {
  olderThanDays: number;
  functionConfigurationId?: number;
  state?: string;
}
