import { Card, Group, Stack, Text } from '@mantine/core';
import { z } from 'zod';
import { ModelType, PricingModel, type CreateModelCostDto } from '@/lib/admin-api';
import { parseExactPricingJson } from '@/lib/admin-api/utils/exactPricing';
import { readPricingRules } from '../utils/pricingRules';

type PriceLine = { label: string; value: string };

const positiveRates = z.record(z.string(), z.number().positive());
const perVideo = z.object({ rates: positiveRates });
const media = z.object({
  baseRate: z.number().positive(),
  resolutionMultipliers: positiveRates.nullish(),
  qualityMultipliers: positiveRates.nullish(),
});
const steps = z.object({ costPerStep: z.number().positive(), defaultSteps: z.int().positive() });
const tiered = z.object({
  tiers: z.array(z.object({
    maxContext: z.int().positive().nullish(),
    inputCost: z.number().nonnegative(),
    outputCost: z.number().nonnegative(),
  })).min(1),
});

function rate(value: number, unit: string) {
  // Avoid rounding small charges to $0 or switching to exponential notation.
  return `$${value.toLocaleString('en-US', { maximumSignificantDigits: 17 })}/${unit}`;
}

function tokenExtras(price: CreateModelCostDto) {
  const rows: PriceLine[] = [];
  const add = (label: string, amount: number | undefined, unit = '1M tokens') => {
    if (typeof amount === 'number') rows.push({ label, value: rate(amount, unit) });
  };
  add('Reasoning', price.reasoningCostPerMillionTokens);
  add('Cache read', price.cachedInputCostPerMillionTokens);
  add('Cache write', price.cachedInputWriteCostPerMillionTokens);
  add('Search', price.costPerSearchUnit, '1K units');
  return rows;
}

function standardLines(price: CreateModelCostDto) {
  const rows: PriceLine[] = [];
  const { modelType, audioCostPerMinute, audioCostPerThousandCharacters, embeddingCostPerMillionTokens } = price;
  if (typeof audioCostPerMinute === 'number') rows.push({ label: 'Audio', value: rate(audioCostPerMinute, 'min') });
  if (typeof audioCostPerThousandCharacters === 'number') rows.push({ label: 'Speech', value: rate(audioCostPerThousandCharacters, '1K characters') });
  if (typeof embeddingCostPerMillionTokens === 'number') rows.push({ label: 'Embedding', value: rate(embeddingCostPerMillionTokens, '1M tokens') });
  if (modelType === ModelType.Embedding && typeof embeddingCostPerMillionTokens !== 'number') {
    rows.push({ label: 'Embedding (input)', value: rate(price.inputCostPerMillionTokens, '1M tokens') });
  }
  const tokens = [
    { label: 'Input', value: rate(price.inputCostPerMillionTokens, '1M tokens') },
    { label: 'Output', value: rate(price.outputCostPerMillionTokens, '1M tokens') },
  ];
  const extras = tokenExtras(price);
  if (modelType === ModelType.Chat && (price.inputCostPerMillionTokens || price.outputCostPerMillionTokens)) {
    return [...tokens, ...extras, ...rows];
  }
  rows.push(...extras);
  if (modelType !== ModelType.Embedding && (modelType === ModelType.Chat ||
    price.inputCostPerMillionTokens || price.outputCostPerMillionTokens)) rows.push(...tokens);
  return rows;
}

function ruleLines(text: string) {
  const { config, validationErrors } = readPricingRules(text);
  if (!config || validationErrors.length) return [];
  const unit = { per_unit: 'unit', per_second: 's', per_step: 'step' }[config.pricingType];
  const rows = [{ label: 'Default rate', value: rate(config.defaultRate, unit) }];
  if (config.unitField) rows.push({ label: 'Unit field', value: config.unitField });
  for (const rule of [...config.rules].sort((a, b) => (b.priority ?? 0) - (a.priority ?? 0))) {
    const conditions = Object.entries(rule.conditions).map(([key, value]) => `${key} = ${String(value)}`).join(', ');
    const label = [rule.description, conditions || 'All requests', `Priority ${rule.priority ?? 0}`].filter(Boolean).join(' · ');
    rows.push({ label, value: rate(rule.rate, unit) });
  }
  const constraints = config.constraints;
  if (constraints) {
    const { minDuration, maxDuration, minSteps, maxSteps, allowedResolutions } = constraints;
    if (typeof minDuration === 'number' || typeof maxDuration === 'number') rows.push({ label: 'Duration (seconds)', value: `${minDuration ?? 0} – ${maxDuration ?? '∞'}` });
    if (typeof minSteps === 'number' || typeof maxSteps === 'number') rows.push({ label: 'Steps', value: `${minSteps ?? 0} – ${maxSteps ?? '∞'}` });
    if (allowedResolutions?.length) rows.push({ label: 'Resolutions', value: allowedResolutions.join(', ') });
  }
  return rows;
}

function pricingLines(price: CreateModelCostDto): PriceLine[] {
  if (price.pricingModel === PricingModel.Standard) return standardLines(price);
  const text = price.pricingConfiguration ?? '';
  if (price.pricingModel === PricingModel.RulesBased) return ruleLines(text);
  const data = parseExactPricingJson(text);
  switch (price.pricingModel) {
    case PricingModel.PerVideo:
      return Object.entries(perVideo.parse(data).rates).map(([key, amount]) => ({
        label: key.replace(/_(\d+)$/, ' · $1s'), value: rate(amount, 'video'),
      }));
    case PricingModel.PerImage:
    case PricingModel.PerSecondVideo: {
      const image = price.pricingModel === PricingModel.PerImage;
      const config = media.parse(data);
      const rows = [{ label: 'Base rate', value: rate(config.baseRate, image ? 'image' : 's') }];
      const multipliers = (group: string, factors?: Record<string, number> | null) =>
        Object.entries(factors ?? {}).map(([key, factor]) => ({ label: `${group} · ${key}`, value: `×${factor}` }));
      rows.push(...multipliers('Resolution', config.resolutionMultipliers));
      if (image) rows.push(...multipliers('Quality', config.qualityMultipliers));
      return rows;
    }
    case PricingModel.InferenceSteps: {
      const config = steps.parse(data);
      return [
        { label: 'Inference', value: rate(config.costPerStep, 'step') },
        { label: 'Default steps', value: String(config.defaultSteps) },
      ];
    }
    case PricingModel.TieredTokens: {
      const { tiers } = tiered.parse(data);
      tiers.sort((a, b) => (a.maxContext ?? Infinity) - (b.maxContext ?? Infinity));
      const rows = tiers.map(tier => ({
        label: typeof tier.maxContext !== 'number' ? 'Remaining prompts' : `Up to ${tier.maxContext.toLocaleString('en-US')} input tokens`,
        value: `In ${rate(tier.inputCost, '1M')} · Out ${rate(tier.outputCost, '1M')}`,
      }));
      return [...rows, ...tokenExtras(price)];
    }
    default:
      return [];
  }
}

export function PriceSummary({ price, compact = false }: { price: CreateModelCostDto; compact?: boolean }) {
  let rows: PriceLine[] = [];
  try {
    rows = pricingLines(price);
  } catch {
    // A legacy or malformed formula must never masquerade as free token pricing.
  }
  if (!rows.length) return <Text c="dimmed" size="sm">Pricing unavailable</Text>;
  if (compact) {
    return (
      <Stack gap={2}>
        {rows.slice(0, 2).map(({ label, value }, index) => (
          <Text size="xs" key={index}>{label} · {value}</Text>
        ))}
        {rows.length > 2 && <Text size="xs" c="dimmed">+{rows.length - 2} more</Text>}
      </Stack>
    );
  }
  return (
    <Card withBorder>
      <Stack gap="xs">
        {rows.map(({ label, value }, index) => (
          <Group justify="space-between" key={index}>
            <Text size="sm">{label}</Text>
            <Text size="sm" fw={500}>{value}</Text>
          </Group>
        ))}
      </Stack>
    </Card>
  );
}
