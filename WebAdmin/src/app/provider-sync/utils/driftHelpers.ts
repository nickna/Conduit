import type { DriftItemDto } from '@/lib/admin-api';

/** Mantine color for each drift type badge. */
export function driftTypeColor(driftType: string): string {
  switch (driftType) {
    case 'Pricing':
      return 'blue';
    case 'MissingCost':
      return 'orange';
    case 'ContextWindow':
      return 'cyan';
    case 'Capabilities':
      return 'grape';
    case 'ModelRemoved':
      return 'red';
    case 'ModelDeprecated':
      return 'yellow';
    default:
      return 'gray';
  }
}

/** Human-readable label for a drift type. */
export function driftTypeLabel(driftType: string): string {
  switch (driftType) {
    case 'MissingCost':
      return 'Missing cost';
    case 'ContextWindow':
      return 'Context window';
    case 'ModelRemoved':
      return 'Model removed';
    case 'ModelDeprecated':
      return 'Model deprecated';
    default:
      return driftType;
  }
}

/** Mantine color for each drift status badge. */
export function driftStatusColor(status: string): string {
  switch (status) {
    case 'Pending':
      return 'blue';
    case 'Applied':
      return 'green';
    case 'Dismissed':
      return 'gray';
    case 'AutoResolved':
      return 'teal';
    default:
      return 'gray';
  }
}

/** Friendly labels for the known drift payload fields; falls back to a de-camelCased key. */
const FIELD_LABELS: Record<string, string> = {
  inputPerMillion: 'Input ($/M tokens)',
  outputPerMillion: 'Output ($/M tokens)',
  cachedInputPerMillion: 'Cached input ($/M)',
  cachedWritePerMillion: 'Cache write ($/M)',
  maxInputTokens: 'Max input tokens',
  maxOutputTokens: 'Max output tokens',
  supportsVision: 'Vision',
  supportsFunctionCalling: 'Function calling',
  supportsImageGeneration: 'Image generation',
  supportsVideoGeneration: 'Video generation',
  inputModalities: 'Accepted inputs',
  outputModalities: 'Produced outputs',
};

export function fieldLabel(key: string): string {
  if (FIELD_LABELS[key]) return FIELD_LABELS[key];
  // De-camelCase fallback: "someKey" -> "Some key"
  const spaced = key.replace(/([A-Z])/g, ' $1').trim();
  return spaced.charAt(0).toUpperCase() + spaced.slice(1).toLowerCase();
}

/** Render a payload value for display (booleans as Yes/No, null as an em dash). */
export function formatDriftValue(value: unknown): string {
  if (value === null || value === undefined) return '—';
  if (typeof value === 'boolean') return value ? 'Yes' : 'No';
  if (typeof value === 'number') return String(value);
  if (typeof value === 'string') return value;
  // Objects/arrays — render as compact JSON rather than "[object Object]".
  return JSON.stringify(value);
}

/** Normalize a structured drift payload, accepting legacy serialized values defensively. */
export function parseDriftPayload(value: unknown): Record<string, unknown> {
  if (!value) return {};
  if (typeof value === 'object' && !Array.isArray(value)) {
    return value as Record<string, unknown>;
  }
  if (typeof value !== 'string') return {};
  try {
    const parsed: unknown = JSON.parse(value);
    if (parsed && typeof parsed === 'object' && !Array.isArray(parsed)) {
      return parsed as Record<string, unknown>;
    }
    return {};
  } catch {
    return {};
  }
}

export interface DriftWarning {
  color: string;
  message: string;
}

/** Describe what applying the proposed change does immediately. */
export function driftWarnings(item: DriftItemDto): DriftWarning[] {
  const warnings: DriftWarning[] = [];

  if (item.driftType === 'ModelRemoved' || item.driftType === 'ModelDeprecated') {
    warnings.push({
      color: 'red',
      message: `Applying immediately disables the ${item.modelAlias} mapping on ${item.providerName} (provider #${item.providerId}, mapping #${item.modelProviderMappingId}), even if the expiration date is in the future.`,
    });
  }

  if (item.driftType === 'Capabilities') {
    warnings.push({
      color: 'orange',
      message: `Applying updates the OpenRouter identifier ${item.openRouterModelId} and the routes using that identifier.`,
    });
  }

  if (item.driftType === 'Pricing' || item.driftType === 'MissingCost') {
    const proposed = parseDriftPayload(item.proposedValues);
    const priceFields = ['inputPerMillion', 'outputPerMillion'];
    const hasZeroPrice = priceFields.some((f) => {
      const v = proposed[f];
      return typeof v === 'number' && v === 0;
    });
    if (hasZeroPrice) {
      warnings.push({
        color: 'red',
        message:
          'Proposed pricing is $0 (a free variant). Applying will zero out billing for this model — confirm this is intended.',
      });
    }
  }

  return warnings;
}
