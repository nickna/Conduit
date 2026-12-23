import { ModelType, PricingModel, type ModelCostDto } from '@/lib/admin-api';

import {
  createModelCostFormValues,
  modelCostToFormValues,
  modelCostFormValidation,
  modelCostEditValidation,
  toCreateModelCostDto,
  toUpdateModelCostDto,
} from './modelCostForm';

describe('modelCostForm', () => {
  const original: ModelCostDto = {
    id: 1, costName: 'Price', pricingModel: PricingModel.Standard, modelProviderTypeAssociationIds: [1],
    associatedModelAliases: ['alias'], inputCostPerMillionTokens: 1, outputCostPerMillionTokens: 2,
    modelType: ModelType.Chat, isActive: true, priority: 1, supportsBatchProcessing: false,
    createdAt: '', updatedAt: '', effectiveDate: '',
  };

  it('keeps provider defaults unspecified and can clear an existing override on edit', () => {
    const values = createModelCostFormValues();
    values.supportsBatchProcessing = true;
    expect(toCreateModelCostDto(values).batchProcessingMultiplier).toBeUndefined();
    expect(toUpdateModelCostDto(values, { ...original, batchProcessingMultiplier: 0.5 }).batchProcessingMultiplier).toBeNull();
    values.supportsBatchProcessing = false;
    values.batchProcessingMultiplier = 0.8137;
    values.cachedInputCostPerMillion = 0;
    expect(toUpdateModelCostDto(values, original)).toMatchObject({ batchProcessingMultiplier: 0.8137, cachedInputCostPerMillionTokens: 0 });
  });

  it.each([0, 1, -0.1, 1.2, 0.00001])('rejects invalid override %s', multiplier => {
    expect(modelCostFormValidation.batchProcessingMultiplier(multiplier)).not.toBeNull();
  });

  it('enforces database precision on every eligible rate, including reasoning', () => {
    const form = createModelCostFormValues();
    Object.assign(form, { supportsBatchProcessing: true, inputCostPerMillion: 1e-10, outputCostPerMillion: 1.2345678901 });
    expect(modelCostFormValidation.supportsBatchProcessing(true, form)).toBeNull();
    form.reasoningCostPerMillion = 1e-11;
    expect(modelCostFormValidation.supportsBatchProcessing(true, form)).not.toBeNull();
    form.reasoningCostPerMillion = 100_000_000;
    expect(modelCostFormValidation.supportsBatchProcessing(true, form)).not.toBeNull();
  });

  it('preserves inactive state in create requests', () => {
    const values = createModelCostFormValues();
    values.costName = 'Disabled pricing';
    values.modelProviderTypeAssociationIds = [12];
    values.isActive = false;

    expect(toCreateModelCostDto(values)).toMatchObject({
      costName: 'Disabled pricing',
      modelProviderTypeAssociationIds: [12],
      isActive: false,
    });
  });

  it('uses the same mapping for edit requests', () => {
    const values = createModelCostFormValues();
    values.costName = 'Updated pricing';
    values.isActive = false;
    values.supportsBatchProcessing = true;
    values.batchProcessingMultiplier = 0.4;

    expect(toUpdateModelCostDto(values, original)).toMatchObject({
      costName: 'Updated pricing',
      isActive: false,
      supportsBatchProcessing: true,
      batchProcessingMultiplier: 0.4,
    });
  });

  it('distinguishes untouched, zero and cleared embedding and audio costs on the wire', () => {
    const saved = { ...original, embeddingCostPerMillionTokens: 0.1, audioCostPerMinute: 0.2, audioCostPerThousandCharacters: 0.3 };
    const values = modelCostToFormValues(saved);
    expect(toUpdateModelCostDto(values, saved)).toEqual({});
    values.embeddingCostPerMillion = values.audioCostPerMinute = values.audioCostPerKCharacters = 0;
    const zero = { embeddingCostPerMillionTokens: 0, audioCostPerMinute: 0, audioCostPerThousandCharacters: 0 };
    expect(toCreateModelCostDto(values)).toMatchObject(zero);
    expect(JSON.parse(JSON.stringify(toUpdateModelCostDto(values, saved)))).toEqual(zero);
    expect(modelCostToFormValues({ ...saved, ...zero })).toEqual(values);
    values.embeddingCostPerMillion = values.audioCostPerMinute = values.audioCostPerKCharacters = '';
    expect(toUpdateModelCostDto(values, saved)).toEqual({
      embeddingCostPerMillionTokens: null, audioCostPerMinute: null, audioCostPerThousandCharacters: null,
    });
  });

  it('removes obsolete pricing configuration entries and keeps unedited multipliers', () => {
    const saved = { ...original, pricingModel: PricingModel.PerImage,
      pricingConfiguration: '{"baseRate":1,"qualityMultipliers":{"hd":2,"standard":1}}' };
    const values = modelCostToFormValues(saved);
    values.pricingConfiguration = '{"baseRate":1,"qualityMultipliers":{"standard":1}}';
    expect(toUpdateModelCostDto(values, saved)).toEqual({ pricingConfiguration: '{"qualityMultipliers":{"hd":null}}' });
    values.pricingConfiguration = '';
    values.pricingModel = PricingModel.Standard;
    expect(toUpdateModelCostDto(values, saved)).toEqual({
      pricingModel: PricingModel.Standard, pricingConfiguration: '{"baseRate":null,"qualityMultipliers":null}',
    });
  });

  it('sends no unchanged rates and permits unrelated edits to an ineligible historical price', () => {
    const original = {
      id: 1, costName: 'legacy', pricingModel: PricingModel.Standard, modelProviderTypeAssociationIds: [1],
      associatedModelAliases: ['old'], inputCostPerMillionTokens: 98765432.12345678, outputCostPerMillionTokens: 1,
      modelType: ModelType.Chat, isActive: true, priority: 1, supportsBatchProcessing: false,
      batchProcessingMultiplier: 1, createdAt: '', updatedAt: '', effectiveDate: '',
    };
    const values = modelCostToFormValues(original);
    values.description = 'renamed';
    const validate = modelCostEditValidation(original);
    expect(validate.batchProcessingMultiplier(1, values)).toBeNull();
    expect(toUpdateModelCostDto(values, original)).not.toHaveProperty('batchProcessingMultiplier');
    expect(toUpdateModelCostDto(values, original)).not.toHaveProperty('inputCostPerMillionTokens');
    values.supportsBatchProcessing = true;
    expect(validate.batchProcessingMultiplier(1, values)).not.toBeNull();
  });

  it('hydrates the shared form from an existing model cost', () => {
    const values = modelCostToFormValues({
      id: 1,
      costName: 'Existing pricing',
      pricingModel: PricingModel.Standard,
      associatedModelAliases: ['model-a'],
      modelProviderTypeAssociationIds: [12],
      inputCostPerMillionTokens: 1,
      outputCostPerMillionTokens: 2,
      createdAt: '2026-01-01T00:00:00Z',
      updatedAt: '2026-01-01T00:00:00Z',
      modelType: ModelType.Chat,
      isActive: false,
      effectiveDate: '2026-01-01T00:00:00Z',
      priority: 3,
      supportsBatchProcessing: false,
    });

    expect(values).toMatchObject({
      costName: 'Existing pricing',
      modelProviderTypeAssociationIds: [12],
      isActive: false,
      priority: 3,
    });
  });
});
