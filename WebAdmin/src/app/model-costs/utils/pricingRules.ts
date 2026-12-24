import { z } from 'zod';
import { createEmptyRule, DEFAULT_UNIT_FIELDS, type PricingConstraints, type PricingRule,
  type PricingRulesConfig, type PricingType, type PricingValidationError } from '@/lib/admin-api';
import { parseExactPricingJson } from '@/lib/admin-api/utils/exactPricing';

// Keep extra fields supplied in JSON when changing an individual visual control.
export const pricingRulesSchema = z.looseObject({
  pricingType: z.enum(['per_unit', 'per_second', 'per_step']).default('per_unit'),
  version: z.string().optional(),
  unitField: z.string().nullish().transform(value => value ?? undefined),
  defaultRate: z.number(),
  rules: z.array(z.looseObject({
    conditions: z.record(z.string(), z.union([z.string(), z.number(), z.boolean()])),
    rate: z.number(),
    priority: z.int32().optional(),
    description: z.string().nullish().transform(value => value ?? undefined),
  })).default([]),
  constraints: z.looseObject({
    minDuration: z.number().optional(), maxDuration: z.number().optional(),
    minSteps: z.int32().optional(), maxSteps: z.int32().optional(),
    allowedResolutions: z.array(z.string()).optional(),
  }).nullish().transform(value => value ?? undefined),
});

export function readPricingRules(text: string) {
  const validationErrors: PricingValidationError[] = [];
  const warnings: string[] = [];
  let config: PricingRulesConfig | undefined;
  try {
    const result = pricingRulesSchema.safeParse(parseExactPricingJson(text));
    if (!result.success) {
      const issue = result.error.issues[0];
      const field = issue.path.join('.') || 'configuration';
      validationErrors.push({ field, message: `Invalid ${field}. ${issue.message}` });
    } else {
      config = result.data;
    }
  } catch (error) {
    validationErrors.push({ field: 'configuration', message: error instanceof Error && !(error instanceof SyntaxError)
      ? error.message : 'Enter a valid JSON object.' });
  }
  if (!config) return { config, validationErrors, warnings };

  if (config.defaultRate <= 0) {
    validationErrors.push({ field: 'defaultRate', message: 'Default rate must be greater than zero.' });
  }
  const conditions = new Set<string>();
  config.rules.forEach((rule, ruleIndex) => {
    if (rule.rate < 0) validationErrors.push({ field: 'rate', message: 'Rate cannot be negative.', ruleIndex });
    if (!Object.keys(rule.conditions).length) warnings.push(`Rule ${ruleIndex + 1} matches all requests.`);
    const key = JSON.stringify(Object.entries(rule.conditions).sort(([a], [b]) => a.localeCompare(b)));
    if (conditions.has(key)) warnings.push(`Rule ${ruleIndex + 1} repeats another rule’s conditions.`);
    conditions.add(key);
  });
  const { minDuration, maxDuration, minSteps, maxSteps } = config.constraints ?? {};
  if (minDuration !== undefined && (minDuration < 0 || (maxDuration !== undefined && minDuration > maxDuration))) {
    validationErrors.push({ field: 'constraints.minDuration', message: 'Minimum duration must be between zero and the maximum duration.' });
  }
  if (minSteps !== undefined && (minSteps < 0 || (maxSteps !== undefined && minSteps > maxSteps))) {
    validationErrors.push({ field: 'constraints.minSteps', message: 'Minimum steps must be between zero and the maximum steps.' });
  }
  return { config, validationErrors, warnings };
}

// Both editors use the form's JSON string. Only an explicit visual edit rewrites it.
export function pricingRuleActions(config: PricingRulesConfig, onChange: (json: string) => void) {
  const change = (fields: Partial<PricingRulesConfig>) => onChange(JSON.stringify({ ...config, ...fields }, null, 2));
  const updateRule = (index: number, updates: Partial<PricingRule>) =>
    change({ rules: config.rules.map((rule, i) => i === index ? { ...rule, ...updates } : rule) });
  return {
    setPricingType: (pricingType: PricingType) => change({ pricingType, unitField: DEFAULT_UNIT_FIELDS[pricingType] }),
    setUnitField: (unitField: string) => change({ unitField }),
    setDefaultRate: (defaultRate: number) => change({ defaultRate }),
    setConstraints: (constraints?: PricingConstraints) => change({ constraints }),
    addRule: () => change({ rules: [...config.rules, createEmptyRule()] }),
    updateRule,
    removeRule: (index: number) => change({ rules: config.rules.filter((rule, i) => i !== index) }),
    addCondition: (index: number, key: string, value: string | number | boolean) =>
      updateRule(index, { conditions: { ...config.rules[index].conditions, [key]: value } }),
    removeCondition: (index: number, key: string) => {
      const conditions = { ...config.rules[index].conditions };
      delete conditions[key];
      updateRule(index, { conditions });
    },
  };
}
