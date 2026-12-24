import { ModelType, PricingModel, type ModelCostDto } from '@/lib/admin-api';
import { withAdminClient } from '@/lib/client/adminClient';
import { checkEnabledProviderKeys, checkModelCategoriesMapping, checkModelCosts, checkS3Configuration } from './check-functions';
import { fetchConfigData } from './data-fetcher';
import type { ConfigData } from './types';

jest.mock('@/lib/client/adminClient', () => ({ withAdminClient: jest.fn() }));

const cost: ModelCostDto = {
  id: 1,
  costName: 'chat',
  modelType: ModelType.Chat,
  pricingModel: PricingModel.Standard,
  inputCostPerMillionTokens: 0,
  outputCostPerMillionTokens: 0,
  associatedModelAliases: [],
  modelProviderTypeAssociationIds: [11],
  createdAt: '2026-01-01T00:00:00Z',
  updatedAt: '2026-01-01T00:00:00Z',
  effectiveDate: '2026-01-01T00:00:00Z',
  priority: 0,
  isActive: true,
  supportsBatchProcessing: false,
};

const route = {
  id: 1, providerId: 1, modelAlias: 'sample', providerModelId: 'test',
  modelProviderTypeAssociationId: 11, isEnabled: true, priority: 0, weight: 1,
  createdAt: cost.createdAt, updatedAt: cost.updatedAt,
  capabilities: {
    supportsChat: true, supportsImageGeneration: false, supportsVideoGeneration: false,
    supportsImageInput: false, supportsVideoInput: false, supportsAudioInput: false,
    supportsFileInput: false, supportsVideoUnderstanding: false, supportsVision: false,
    supportsEmbeddings: false, supportsSpeechToText: false, supportsTextToSpeech: false,
    supportsRerank: false, supportsFunctionCalling: false, supportsStreaming: true,
    maxInputTokens: null, maxOutputTokens: null,
  }
};
const config: ConfigData = {
  providers: [], providersWithCredentials: new Set(), modelMappings: [route], modelCosts: [],
};

it('matches enabled credentials to the provider instance serving each route', () => {
  const mismatch = checkEnabledProviderKeys({ ...config, providersWithCredentials: new Set([2]) });
  expect(mismatch.status).toBe('error');
  expect(mismatch.details).toEqual([expect.stringContaining('(#1)')]);
  expect(checkEnabledProviderKeys({ ...config, providersWithCredentials: new Set([1]) }).status).toBe('success');
});

it('loads credentials once per routed provider and accepts non-API-key credentials', async () => {
  const listKeys = jest.fn().mockResolvedValue([{ providerId: 1, isEnabled: true, configuredSecretSettings: ['service_account'] }]);
  jest.mocked(withAdminClient).mockImplementation(callback => callback({
    providers: {
      listAll: async () => [{ id: 1, isEnabled: true }, { id: 2, isEnabled: false }, { id: 3, isEnabled: true }],
      listKeys,
    },
    modelMappings: { list: async () => [route, { ...route, id: 2 }, { ...route, providerId: 2 }] },
    modelCosts: { list: async () => ({ items: [cost], totalCount: 1, page: 1, pageSize: 100, totalPages: 1 }) },
  } as never));
  const data = await fetchConfigData();
  expect(listKeys).toHaveBeenCalledTimes(1);
  expect(listKeys).toHaveBeenCalledWith(1);
  expect(checkEnabledProviderKeys(data).status).toBe('success');
});

function check(...modelCosts: ModelCostDto[]) {
  return checkModelCosts({ ...config, modelCosts });
}

it('guides new installations to the catalog and flags active chat prices without rates', () => {
  expect(check()).toMatchObject({ status: 'error', details: [expect.stringContaining('catalog')] });
  expect(check(cost)).toMatchObject({ status: 'warning', details: [expect.stringContaining('sample')] });
});

it('accepts low token prices and prices expressed in different units', () => {
  for (const price of [
    { ...cost, inputCostPerMillionTokens: 0.001, outputCostPerMillionTokens: 0.003 },
    { ...cost, modelType: ModelType.Audio, audioCostPerMinute: 0.001 },
    { ...cost, modelType: ModelType.Embedding, embeddingCostPerMillionTokens: 0.01 },
    { ...cost, pricingModel: PricingModel.RulesBased },
  ]) expect(check(price).status).toBe('success');
});

it('matches only current prices on the enabled provider identifier', () => {
  const unrelated = { ...cost, modelProviderTypeAssociationIds: [17] };
  expect(check(unrelated, { ...cost, inputCostPerMillionTokens: 1 }).status).toBe('success');
  for (const price of [unrelated, { ...cost, isActive: false },
    { ...cost, expiryDate: '2000-01-01' }, { ...cost, effectiveDate: '2099-01-01' }]) {
    expect(check(price).details).toEqual(['sample has no current price']);
  }
});

it('uses generation capabilities rather than aliases, vision input or disabled routes', () => {
  const media = { ...route, capabilities: {
    ...route.capabilities, supportsChat: false, supportsImageGeneration: true, supportsVideoGeneration: true,
  } };
  const chat = { ...route, modelAlias: 'image-video', capabilities: { ...route.capabilities, supportsVision: true } };
  expect(checkModelCategoriesMapping({ ...config, modelMappings: [chat, { ...media, isEnabled: false }] })
    .message).toBe('Missing models for: Image, Video');
  expect(checkModelCategoriesMapping({ ...config, modelMappings: [chat, media] }).status).toBe('success');
});

it('checks the actual storage backend even when media statistics are available', async () => {
  const stats = { totalFiles: 1, totalSizeBytes: 68 };
  const cleanup = { isEnabled: true, isDryRunMode: true };
  const fetch = jest.mocked(withAdminClient);
  fetch.mockResolvedValueOnce([stats, { ...cleanup, storageBackend: 'InMemory' }]);
  expect(await checkS3Configuration()).toMatchObject({ status: 'warning' });
  fetch.mockResolvedValueOnce([stats, { ...cleanup, storageBackend: 'S3' }]);
  expect(await checkS3Configuration()).toMatchObject({ status: 'success', message: 'Storage backend: S3' });
});
