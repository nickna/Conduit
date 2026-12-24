import { readPricingRules } from './pricingRules';
import { parseExactPricingJson } from '@/lib/admin-api/utils/exactPricing';
import { isBatchTokenRate, isChatPriceType } from './batchTokenRate';
import { jsonMergePatch, parseJsonObject } from '@/lib/utils/jsonMergePatch';
import { validators } from '@/lib/utils/form-validators';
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
  embeddingCostPerMillion: number | '';
  audioCostPerMinute: number | '';
  audioCostPerKCharacters: number | '';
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
    embeddingCostPerMillion: '',
    audioCostPerMinute: '',
    audioCostPerKCharacters: '',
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
    embeddingCostPerMillion: modelCost.embeddingCostPerMillionTokens ?? '',
    audioCostPerMinute: modelCost.audioCostPerMinute ?? '',
    audioCostPerKCharacters: modelCost.audioCostPerThousandCharacters ?? '',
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
  pricingConfiguration: (value: string, values: Pick<ModelCostFormValues, 'pricingModel'>) => {
    if (values.pricingModel !== PricingModel.Standard && !value.trim()) {
      return 'Configuration is required for this pricing model';
    }
    const error = validators.jsonObject('Pricing configuration')(value);
    if (error || !value.trim()) return error;
    if (values.pricingModel === PricingModel.RulesBased) {
      return readPricingRules(value).validationErrors[0]?.message ?? null;
    }
    try {
      parseExactPricingJson(value);
      return null;
    } catch (reason) {
      return reason instanceof Error ? reason.message : 'Invalid pricing configuration.';
    }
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
    embeddingCostPerMillionTokens: values.embeddingCostPerMillion === '' ? undefined : values.embeddingCostPerMillion,
    audioCostPerMinute: values.audioCostPerMinute === '' ? undefined : values.audioCostPerMinute,
    audioCostPerThousandCharacters: values.audioCostPerKCharacters === '' ? undefined : values.audioCostPerKCharacters,
    supportsBatchProcessing: values.supportsBatchProcessing,
    batchProcessingMultiplier: values.batchProcessingMultiplier === '' ? undefined : values.batchProcessingMultiplier,
  };
}

export function toCreateModelCostDto(values: ModelCostFormValues): CreateModelCostDto {
  return toRequestFields(values);
}

export function toUpdateModelCostDto(values: ModelCostFormValues, original: ModelCostDto): UpdateModelCostDto {
  const fields = toRequestFields(values);
  const baseline = toRequestFields(modelCostToFormValues(original));
  const patch: UpdateModelCostDto = { ...fields };
  // Preserve the exact stored decimal and associations on unrelated edits.
  for (const key of Object.keys(fields) as (keyof typeof fields)[]) {
    if (JSON.stringify(fields[key]) === JSON.stringify(baseline[key])) delete patch[key];
  }
  for (const key of ['embeddingCostPerMillionTokens', 'audioCostPerMinute', 'audioCostPerThousandCharacters',
    'reasoningCostPerMillionTokens', 'cachedInputCostPerMillionTokens', 'cachedInputWriteCostPerMillionTokens',
    'batchProcessingMultiplier', 'description'] as const) {
    if (fields[key] === undefined && baseline[key] !== undefined) patch[key] = null;
  }
  if (values.pricingConfiguration !== (original.pricingConfiguration ?? '')) {
    const changes = jsonMergePatch(
      parseJsonObject(original.pricingConfiguration ?? ''),
      parseJsonObject(values.pricingConfiguration),
    );
    if (Object.keys(changes).length) patch.pricingConfiguration = JSON.stringify(changes);
    else delete patch.pricingConfiguration;
  }
  return patch;
}
