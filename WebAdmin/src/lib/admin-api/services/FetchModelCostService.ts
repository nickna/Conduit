import type { FetchBaseApiClient } from '../client/FetchBaseApiClient';
import type { RequestConfig } from '../client/types';
import type { components } from '@/generated/admin-api';
import { parseExactPricingJson } from '../utils/exactPricing';
import { readAllPages } from '../client/pagination';
import { HttpMethod } from '../client/HttpMethod';
import {
  ModelCostDto,
  CreateModelCostDto,
  UpdateModelCostDto,
  ModelCostImportResult,
} from '../models/modelCost';
import { PagedResult } from '../models/common-types';
import { ValidationError } from '../utils/errors';
import { validateRequired, validateStringLength, validateNonEmptyArray } from '../utils/validation';

// Type aliases for better readability
interface ModelCostListParams {
  page?: number;
  pageSize?: number;
  provider?: string;
  isActive?: boolean;
  /** Filter by model type (chat, image, video, embedding, audio) */
  modelType?: string;
}

type ContractPagedModelCosts = components['schemas']['PagedResultOfModelCostDto'];
type ContractBulkImportResult = components['schemas']['BulkImportResult'];
type ContractModelCost = components['schemas']['ModelCostDto'];
type ContractCreateModelCost = components['schemas']['CreateModelCostDto'];
type ContractUpdateModelCost = components['schemas']['UpdateModelCostDto'];

const parsePricingConfiguration = (
  value: string | undefined,
): Record<string, unknown> | undefined => {
  if (!value?.trim()) return undefined;
  const parsed = parseExactPricingJson(value);
  if (typeof parsed !== 'object' || parsed === null || Array.isArray(parsed)) {
    throw new ValidationError('pricingConfiguration must be a valid JSON object');
  }
  return parsed as Record<string, unknown>;
};

const modelCostFromWire = (value: ContractModelCost): ModelCostDto => ({
  ...value,
  pricingConfiguration: JSON.stringify(value.pricingConfiguration ?? {}),
}) as unknown as ModelCostDto;

/**
 * Validates create model cost request
 */
function validateCreateModelCostRequest(data: CreateModelCostDto): void {
  // Validate required fields
  validateRequired(data, ['costName', 'modelProviderTypeAssociationIds', 'inputCostPerMillionTokens', 'outputCostPerMillionTokens']);
  validateStringLength(data.costName, 1, 255, 'costName');
  validateNonEmptyArray(data.modelProviderTypeAssociationIds ?? [], 'modelProviderTypeAssociationIds');

  // Validate cost values are non-negative
  if (data.inputCostPerMillionTokens < 0) {
    throw new ValidationError('inputCostPerMillionTokens must be non-negative');
  }
  if (data.outputCostPerMillionTokens < 0) {
    throw new ValidationError('outputCostPerMillionTokens must be non-negative');
  }

  // Validate optional number fields if provided
  const optionalNumberFields = [
    'embeddingCostPerMillionTokens',
    'audioCostPerMinute',
    'audioCostPerThousandCharacters',
    'cachedInputCostPerMillionTokens',
    'cachedInputWriteCostPerMillionTokens',
    'costPerSearchUnit',
  ] as const;

  for (const field of optionalNumberFields) {
    const value = data[field as keyof CreateModelCostDto];
    if (value !== undefined && value !== null && typeof value === 'number' && value < 0) {
      throw new ValidationError(`${field} must be non-negative`);
    }
  }

  validateBatchMultiplier(data.batchProcessingMultiplier);
}

function validateBatchMultiplier(value: number | undefined | null): void {
  if (typeof value === 'number' && (!Number.isFinite(value) || value <= 0 || value >= 1 || Number(value.toFixed(4)) !== value)) {
    throw new ValidationError('batchProcessingMultiplier must be strictly between 0 and 1 with at most four decimals');
  }
}

/**
 * Type-safe Model Cost service using native fetch
 */
export class FetchModelCostService {
  constructor(private readonly client: FetchBaseApiClient) {}

  /**
   * Get all model costs with optional pagination and filtering
   */
  async list(
    params?: ModelCostListParams,
    config?: RequestConfig
  ): Promise<PagedResult<ModelCostDto>> {
    const providerId = params?.provider === undefined ? undefined : Number(params.provider);
    if (providerId !== undefined && (!Number.isInteger(providerId) || providerId < 1))
      throw new ValidationError('provider must be a positive numeric provider ID');
    const query = { page: params?.page, pageSize: params?.pageSize, providerId,
      isActive: params?.isActive, modelType: params?.modelType };
    const queryString = new URLSearchParams(Object.entries(query).filter(([, value]) => value !== undefined).map(([key, value]) => [key, String(value)])).toString();
    const result: ContractPagedModelCosts = await this.client.executeContractRead(
      `/v1/admin/model-costs${queryString ? `?${queryString}` : ''}`,
      (contractClient, options) => contractClient.GET('/v1/admin/model-costs', { ...options, params: { query } }), config);
    if (!result.pagination) throw new Error('Missing pagination for model costs. Please refresh.');
    return {
      items: result.data.map(modelCostFromWire),
      totalCount: result.pagination.totalItems,
      page: result.pagination.page,
      pageSize: result.pagination.pageSize,
      totalPages: result.pagination.totalPages,
    };
  }

  /** Inspect the original decimal tokens before exporting any rows. */
  async listForExport(config?: RequestConfig): Promise<ModelCostDto[]> {
    return readAllPages(async query => {
      const raw = await this.client.executeContractRead<string>('/v1/admin/model-costs',
        (client, options) => client.GET('/v1/admin/model-costs', { ...options, params: { query }, parseAs: 'text' }),
        config);
      const page = parseExactPricingJson(raw) as ContractPagedModelCosts;
      if (!page?.pagination || !Array.isArray(page.data)) throw new Error('Incomplete model pricing export.');
      return { data: page.data.map(modelCostFromWire), pagination: page.pagination };
    }, config?.signal);
  }

  /**
   * Get a specific model cost by ID
   */
  async getById(id: number, config?: RequestConfig): Promise<ModelCostDto> {
    const result = await this.client.executeContractRead(`/v1/admin/model-costs/${id}`,
      (contractClient, options) => contractClient.GET('/v1/admin/model-costs/{id}', { ...options, params: { path: { id } } }), config);
    return modelCostFromWire(result);
  }


  /**
   * Create a new model cost configuration
   */
  async create(
    data: CreateModelCostDto,
    config?: RequestConfig
  ): Promise<ModelCostDto> {
    validateCreateModelCostRequest(data);

    const body = {
      ...data,
      pricingConfiguration: parsePricingConfiguration(data.pricingConfiguration) ?? {},
    } as unknown as ContractCreateModelCost;
    const result = await this.client.executeContractOperation<ContractModelCost, ContractCreateModelCost>('/v1/admin/model-costs', HttpMethod.POST,
      (contractClient, options) => contractClient.POST('/v1/admin/model-costs', { ...options, body }), config, body);
    return modelCostFromWire(result);
  }

  /**
   * Update an existing model cost configuration
   */
  async update(
    id: number,
    data: UpdateModelCostDto,
    config?: RequestConfig
  ): Promise<ModelCostDto> {
    validateBatchMultiplier(data.batchProcessingMultiplier);
    const body: ContractUpdateModelCost = {
      ...data,
      pricingConfiguration: parsePricingConfiguration(data.pricingConfiguration),
    };
    const result = await this.client.executeContractOperation<ContractModelCost, ContractUpdateModelCost>(`/v1/admin/model-costs/${id}`, HttpMethod.PATCH,
      (contractClient, options) => contractClient.PATCH('/v1/admin/model-costs/{id}', { ...options, params: { path: { id } }, body }), config, body);
    return modelCostFromWire(result);
  }

  /**
   * Delete a model cost configuration
   */
  async deleteById(id: number, config?: RequestConfig): Promise<void> {
    return this.client.executeContractOperation<void>(`/v1/admin/model-costs/${id}`, HttpMethod.DELETE,
      (contractClient, options) => contractClient.DELETE('/v1/admin/model-costs/{id}', { ...options, params: { path: { id } } }), config);
  }

  /**
   * Import multiple model costs at once
   */
  async import(
    modelCosts: CreateModelCostDto[],
    config?: RequestConfig & { snapshot?: boolean }
  ): Promise<ModelCostImportResult> {
    const body: ContractCreateModelCost[] = modelCosts.map(cost => ({
      ...cost,
      pricingModel: cost.pricingModel ?? 'standard',
      modelType: cost.modelType ?? 'chat',
      pricingConfiguration: parsePricingConfiguration(cost.pricingConfiguration),
    }));
    const query = config?.snapshot ? { snapshot: true } : {};
    const result: ContractBulkImportResult = await this.client.executeContractOperation('/v1/admin/model-costs/import', HttpMethod.POST,
      (contractClient, options) => contractClient.POST('/v1/admin/model-costs/import', {
        ...options, params: { query }, body,
      }), config, body);
    return { success: result.successCount ?? 0, failed: result.failureCount ?? 0, errors: result.errors ?? [] };
  }

}
