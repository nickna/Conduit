import {
  FunctionPricingModel,
  FunctionProviderType,
  type FunctionCostDto,
  type FunctionPurpose,
  type UpdateFunctionCostDto,
} from '../types';

const units = {
  flatRate: { field: 'costPerExecution', unit: 'execution' },
  perResult: { field: 'costPerResult', unit: 'result' },
  perToken: { field: 'costPerToken', unit: 'token' },
  timeBased: { field: 'costPerMinute', unit: 'minute' },
} as const;

export function rateUnit(model: FunctionPricingModel) {
  return model === 'hybrid' || model === 'tiered' ? undefined : units[model];
}

export function describeRate(cost: FunctionCostDto) {
  const rate = rateUnit(cost.pricingModel);
  if (!rate) return cost.pricingModel === 'tiered' ? 'Tiered per result' : 'Provider-specific rates';
  const value = cost[rate.field];
  return value === undefined || value === null
    ? 'Rate missing'
    : `$${value.toLocaleString('en-US', { maximumFractionDigits: 8 })} per ${rate.unit}`;
}

// Match the provider-specific schemas read by FunctionCostCalculationService.
// Null rates are intentionally incomplete until an operator supplies prices.
const hybridTemplates: Partial<Record<FunctionProviderType, object>> = {
  exa: {
    searchCosts: {
      neural: { tier1: { maxResults: 25, cost: null }, tier2: { cost: null } },
      keyword: { cost: null },
    },
    contentRetrievalCosts: { costPer1000Pages: null },
    contentExtractionCosts: { text: null, highlights: null, summary: null },
  },
  tavily: { costPerCredit: null, basicSearchCredits: 1, advancedSearchCredits: 2 },
  perplexity: { baseRequestCost: null, inputTokenCostPerMillion: null, outputTokenCostPerMillion: null },
};

export function supportsHybrid(provider: FunctionProviderType) {
  return hybridTemplates[provider] !== undefined;
}

export function template(model: FunctionPricingModel, provider: FunctionProviderType): string {
  if (model === 'tiered') {
    return JSON.stringify({
      billingUnit: 'result',
      tiers: [{ minThreshold: 1, maxThreshold: 25, costPerUnit: null }, { minThreshold: 26, costPerUnit: null }],
    }, null, 2);
  }
  if (model === 'hybrid') return JSON.stringify(hybridTemplates[provider] ?? {}, null, 2);
  return '';
}

export interface PriceForm {
  costName: string;
  providerType: FunctionProviderType;
  purpose: FunctionPurpose | null;
  pricingModel: FunctionPricingModel;
  rate: string;
  functionConfigurationIds: number[];
  priority: number;
  isActive: boolean;
  effectiveDate: string;
  expiryDate: string;
  description: string;
}

// Optional thresholds may be null, but prices must be explicit even when free.
function missingRate(value: unknown): boolean {
  if (typeof value !== 'object' || value === null) return false;
  return Object.entries(value).some(([key, item]: [string, unknown]) =>
    item === null ? !['minThreshold', 'maxThreshold', 'maxResults'].includes(key) : missingRate(item));
}

export function priceForm(cost?: FunctionCostDto): PriceForm {
  const pricingModel = cost?.pricingModel ?? FunctionPricingModel.FlatRate;
  const providerType = cost?.providerType ?? FunctionProviderType.Exa;
  const unit = rateUnit(pricingModel);
  const json = pricingModel === 'tiered' ? cost?.tieredPricing : cost?.pricingConfiguration;
  let rate = template(pricingModel, providerType);
  if (unit) rate = String(cost?.[unit.field] ?? '');
  else if (json && json !== '{}') rate = JSON.stringify(JSON.parse(json), null, 2);
  return {
    costName: cost?.costName ?? '',
    providerType,
    purpose: cost?.purpose ?? null,
    pricingModel,
    rate,
    functionConfigurationIds: cost?.functionConfigurationIds ?? [],
    priority: cost?.priority ?? 0,
    isActive: cost?.isActive ?? true,
    effectiveDate: (cost?.effectiveDate ?? new Date().toISOString()).slice(0, 19),
    expiryDate: cost?.expiryDate?.slice(0, 19) ?? '',
    description: cost?.description ?? '',
  };
}

export function priceChanges(form: PriceForm, original?: FunctionCostDto): UpdateFunctionCostDto {
  const before = original ? priceForm(original) : undefined;
  const changes: UpdateFunctionCostDto = {};
  if (!form.costName.trim()) throw new Error('Enter a cost name.');
  if (!form.effectiveDate || (form.expiryDate && form.expiryDate <= form.effectiveDate)) {
    throw new Error('Enter an effective date and, if needed, a later expiry date.');
  }

  if (form.costName !== before?.costName) changes.costName = form.costName.trim();
  if (form.purpose !== before?.purpose) changes.purpose = form.purpose;
  if (form.description !== before?.description) changes.description = form.description.trim() || null;
  if (form.priority !== before?.priority) changes.priority = form.priority;
  if (form.isActive !== before?.isActive) changes.isActive = form.isActive;
  if (form.effectiveDate !== before?.effectiveDate) changes.effectiveDate = `${form.effectiveDate}Z`;
  if (form.expiryDate !== before?.expiryDate) changes.expiryDate = form.expiryDate ? `${form.expiryDate}Z` : null;
  if (JSON.stringify(form.functionConfigurationIds) !== JSON.stringify(before?.functionConfigurationIds)) {
    changes.functionConfigurationIds = form.functionConfigurationIds;
  }
  if (form.pricingModel !== before?.pricingModel) changes.pricingModel = form.pricingModel;
  if (form.rate !== before?.rate || changes.pricingModel) {
    const unit = rateUnit(form.pricingModel);
    if (unit) {
      const amount = Number(form.rate);
      if (!form.rate.trim() || !Number.isFinite(amount) || amount < 0 || amount >= 1e10 || Number(amount.toFixed(8)) !== amount) {
        throw new Error('Enter a non-negative rate with up to eight decimal places.');
      }
      changes[unit.field] = amount;
    } else {
      if (!form.rate.trim()) throw new Error('Enter the pricing configuration.');
      const value: unknown = JSON.parse(form.rate);
      if (missingRate(value)) throw new Error('Fill in all pricing rates.');
      if (form.pricingModel === 'tiered') changes.tieredPricing = form.rate;
      else changes.pricingConfiguration = form.rate;
    }
  }
  return changes;
}
