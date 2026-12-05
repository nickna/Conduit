import { isBatchTokenRate, isChatPriceType } from './batchTokenRate';
import {
  ModelType,
  PricingModel,
  type CreateModelCostDto,
  type ModelCostDto,
  type UpdateModelCostDto,
} from '@/lib/admin-api';

export interface ModelCostFormValues {
  costName: string;
  modelProviderTypeAssociationIds: number[];
  pricingModel: PricingModel;
  pricingConfiguration: string;
  modelType: ModelType;
  inputCostPerMillion: number;
  outputCostPerMillion: number;
  cachedInputCostPerMillion: number | '';
  cachedInputWriteCostPerMillion: number | '';
  reasoningCostPerMillion: number | '';
  embeddingCostPerMillion: number;
  audioCostPerMinute: number;
  audioCostPerKCharacters: number;
  supportsBatchProcessing: boolean;
  batchProcessingMultiplier: number | '';
  priority: number;
  description: string;
  isActive: boolean;
}

export function createModelCostFormValues(): ModelCostFormValues {
  return {
    costName: '',
    modelProviderTypeAssociationIds: [],
    pricingModel: PricingModel.Standard,
    pricingConfiguration: '',
    modelType: ModelType.Chat,
    inputCostPerMillion: 0,
    outputCostPerMillion: 0,
    cachedInputCostPerMillion: '',
    cachedInputWriteCostPerMillion: '',
    reasoningCostPerMillion: '',
    embeddingCostPerMillion: 0,
    audioCostPerMinute: 0,
    audioCostPerKCharacters: 0,
    supportsBatchProcessing: false,
    batchProcessingMultiplier: '',
    priority: 0,
    description: '',
    isActive: true,
  };
}

export function modelCostToFormValues(modelCost: ModelCostDto): ModelCostFormValues {
  return {
    ...createModelCostFormValues(),
    costName: modelCost.costName,
    modelProviderTypeAssociationIds: modelCost.modelProviderTypeAssociationIds,
    pricingModel: modelCost.pricingModel ?? PricingModel.Standard,
    pricingConfiguration: modelCost.pricingConfiguration ?? '',
    modelType: isChatPriceType(modelCost.modelType) ? ModelType.Chat : modelCost.modelType,
    inputCostPerMillion: modelCost.inputCostPerMillionTokens ?? 0,
    outputCostPerMillion: modelCost.outputCostPerMillionTokens ?? 0,
    cachedInputCostPerMillion: modelCost.cachedInputCostPerMillionTokens ?? '',
    cachedInputWriteCostPerMillion: modelCost.cachedInputWriteCostPerMillionTokens ?? '',
    reasoningCostPerMillion: modelCost.reasoningCostPerMillionTokens ?? '',
    embeddingCostPerMillion: modelCost.embeddingCostPerMillionTokens ?? 0,
    audioCostPerMinute: modelCost.audioCostPerMinute ?? 0,
    audioCostPerKCharacters: modelCost.audioCostPerThousandCharacters ?? 0,
    supportsBatchProcessing: modelCost.supportsBatchProcessing ?? false,
    batchProcessingMultiplier: modelCost.batchProcessingMultiplier ?? '',
    priority: modelCost.priority,
    description: modelCost.description ?? '',
    isActive: modelCost.isActive,
  };
}

export const modelCostFormValidation = {
  batchProcessingMultiplier: (v: number | '') => v === '' ||
    (Number.isFinite(v) && v > 0 && v < 1 && Number(v.toFixed(4)) === v)
    ? null : 'Enter a multiplier strictly between 0 and 1 with at most four decimals.',
  supportsBatchProcessing: (enabled: boolean, v: ModelCostFormValues) => enabled &&
    v.modelType === ModelType.Chat && v.pricingModel === PricingModel.Standard &&
    (!(v.inputCostPerMillion > 0) || !(v.outputCostPerMillion > 0) ||
      ![v.inputCostPerMillion, v.outputCostPerMillion, v.cachedInputCostPerMillion, v.cachedInputWriteCostPerMillion,
        v.reasoningCostPerMillion].every(n => n === '' || isBatchTokenRate(n)))
    ? 'Batch input and output rates must be positive. All token rates must be nonnegative, below 100,000,000 and have at most ten decimals.' : null,
  costName: (value: string) => (!value.trim() ? 'Cost name is required' : null),
  modelProviderTypeAssociationIds: (value: number[]) =>
    value.length === 0 ? 'At least one model must be selected' : null,
  priority: (value: number) => (value < 0 ? 'Priority must be non-negative' : null),
  pricingConfiguration: (value: string, values: ModelCostFormValues) => {
    if (values.pricingModel !== PricingModel.Standard && !value) {
      return 'Configuration is required for this pricing model';
    }
    if (value) {
      try {
        JSON.parse(value);
      } catch {
        return 'Invalid JSON format';
      }
    }
    return null;
  },
};

export function modelCostEditValidation(original: ModelCostDto) {
  const baseline = modelCostToFormValues(original);
  const native = (v: ModelCostFormValues) =>
    v.supportsBatchProcessing && v.modelType === ModelType.Chat && v.pricingModel === PricingModel.Standard;
  return {
    ...modelCostFormValidation,
    batchProcessingMultiplier: (value: number | '', values: ModelCostFormValues) =>
      !native(baseline) && !native(values) && value === baseline.batchProcessingMultiplier
        ? null : modelCostFormValidation.batchProcessingMultiplier(value),
    supportsBatchProcessing: (enabled: boolean, values: ModelCostFormValues) => {
      // The server validates unchanged stored decimals at their original precision.
      if (native(values) && native(baseline) && (['inputCostPerMillion', 'outputCostPerMillion',
        'cachedInputCostPerMillion', 'cachedInputWriteCostPerMillion', 'reasoningCostPerMillion'] as const)
        .every(k => values[k] === baseline[k])) return null;
      return modelCostFormValidation.supportsBatchProcessing(enabled, values);
    },
  };
}

function toRequestFields(values: ModelCostFormValues) {
  return {
    costName: values.costName,
    modelProviderTypeAssociationIds: values.modelProviderTypeAssociationIds,
    pricingModel: values.pricingModel,
    pricingConfiguration: values.pricingConfiguration || undefined,
    modelType: values.modelType,
    priority: values.priority,
    description: values.description || undefined,
    isActive: values.isActive,
    inputCostPerMillionTokens: values.inputCostPerMillion,
    outputCostPerMillionTokens: values.outputCostPerMillion,
    cachedInputCostPerMillionTokens: values.cachedInputCostPerMillion === '' ? undefined : values.cachedInputCostPerMillion,
    cachedInputWriteCostPerMillionTokens: values.cachedInputWriteCostPerMillion === '' ? undefined : values.cachedInputWriteCostPerMillion,
    reasoningCostPerMillionTokens: values.reasoningCostPerMillion === '' ? undefined : values.reasoningCostPerMillion,
    embeddingCostPerMillionTokens: values.embeddingCostPerMillion || undefined,
    audioCostPerMinute: values.audioCostPerMinute || undefined,
    audioCostPerThousandCharacters: values.audioCostPerKCharacters || undefined,
    supportsBatchProcessing: values.supportsBatchProcessing,
    batchProcessingMultiplier: values.batchProcessingMultiplier === '' ? undefined : values.batchProcessingMultiplier,
  };
}

export function toCreateModelCostDto(values: ModelCostFormValues): CreateModelCostDto {
  return toRequestFields(values);
}

export function toUpdateModelCostDto(values: ModelCostFormValues, original?: ModelCostDto): UpdateModelCostDto {
  const fields = toRequestFields(values);
  const patch: UpdateModelCostDto = { ...fields,
    batchProcessingMultiplier: fields.batchProcessingMultiplier ?? null,
    cachedInputCostPerMillionTokens: fields.cachedInputCostPerMillionTokens ?? null,
    cachedInputWriteCostPerMillionTokens: fields.cachedInputWriteCostPerMillionTokens ?? null,
    reasoningCostPerMillionTokens: fields.reasoningCostPerMillionTokens ?? null,
  };
  // Preserve the database decimal on unrelated edits, even for large prices that
  // the JavaScript client cannot represent exactly as a number.
  if (original) {
    if (isChatPriceType(original.modelType) && values.modelType === ModelType.Chat) delete patch.modelType;
    for (const key of ['inputCostPerMillionTokens', 'outputCostPerMillionTokens', 'reasoningCostPerMillionTokens',
      'cachedInputCostPerMillionTokens', 'cachedInputWriteCostPerMillionTokens', 'batchProcessingMultiplier'] as const) {
      if ((patch[key] ?? null) === (original[key] ?? null)) delete patch[key];
    }
  }
  return patch;
}
