import { ModelType, PricingModel, type ModelCostDto } from '@/lib/admin-api';
import { checkModelCosts } from './check-functions';

const cost: ModelCostDto = {
  id: 1,
  costName: 'chat',
  modelType: ModelType.Chat,
  pricingModel: PricingModel.Standard,
  inputCostPerMillionTokens: 0,
  outputCostPerMillionTokens: 0,
  associatedModelAliases: [],
  modelProviderTypeAssociationIds: [],
  createdAt: '2026-01-01T00:00:00Z',
  updatedAt: '2026-01-01T00:00:00Z',
  effectiveDate: '2026-01-01T00:00:00Z',
  priority: 0,
  isActive: true,
  supportsBatchProcessing: false,
};

function check(...modelCosts: ModelCostDto[]) {
  return checkModelCosts({ providers: [], allProviderKeys: [], modelMappings: [], settings: [], modelCosts });
}

it('guides new installations to the catalog and flags active chat prices without rates', () => {
  expect(check()).toMatchObject({ status: 'error', details: [expect.stringContaining('catalog')] });
  expect(check(cost)).toMatchObject({ status: 'warning', details: ['chat'] });
});

it('accepts low token prices and prices expressed in different units', () => {
  expect(check(
    { ...cost, inputCostPerMillionTokens: 0.001, outputCostPerMillionTokens: 0.003 },
    { ...cost, modelType: ModelType.Audio, audioCostPerMinute: 0.001 },
    { ...cost, modelType: ModelType.Embedding, embeddingCostPerMillionTokens: 0.01 },
    { ...cost, pricingModel: PricingModel.RulesBased },
    { ...cost, isActive: false },
  ).status).toBe('success');
});
