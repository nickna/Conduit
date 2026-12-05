'use client';

import { isBatchTokenRate } from '@/app/model-costs/utils/batchTokenRate';
import { Stack, Text } from '@mantine/core';
import { useQuery } from '@tanstack/react-query';
import { useModelMappings } from '@/hooks/useModelMappingsApi';
import { withAdminClient } from '@/lib/client/adminClient';
import type { ProviderConfigurationDefinition } from '@/lib/admin-api';

type Rates = {
  input: number;
  output: number;
  reasoning?: number | null;
  cached?: number | null;
  write?: number | null;
  override?: number | null;
};

/** Price configured rates for display. Actual job costs use the frozen rates at admission. */
export function batchPreviewRates(config: ProviderConfigurationDefinition | undefined, rates: Rates) {
  if (typeof config?.defaultBatchProcessingMultiplier !== 'number') return null;
  const m = rates.override ?? config.defaultBatchProcessingMultiplier;
  if (!(m > 0 && m < 1) || Number(m.toFixed(4)) !== m || !(rates.input > 0 && rates.output > 0) ||
      ![rates.input, rates.output, rates.cached, rates.write, rates.reasoning].every(
        r => r === undefined || r === null || isBatchTokenRate(r))) return null;
  return {
    multiplier: m, input: rates.input * m, output: rates.output * m,
    reasoning: (rates.reasoning ?? rates.output) * m,
    cached: (config.batchUsesStandardInputForCache ? rates.input : rates.cached ?? rates.input) * m,
    write: (config.batchUsesStandardInputForCache ? rates.input : rates.write ?? rates.input) * m,
  };
}

const amount = (n: number) => n.toLocaleString('en-US', { maximumFractionDigits: 12 });

export function BatchPricePreview({ associationIds, ...rates }: Rates & { associationIds: number[] }) {
  const { mappings, isLoading, error } = useModelMappings();
  const catalog = useQuery({
    queryKey: ['provider-configuration-schema'],
    queryFn: () => withAdminClient(client => client.providers.getConfigurationSchema()),
  });
  if (isLoading || catalog.isLoading) return <Text size="sm">Loading batch rates…</Text>;
  if (error ?? catalog.error) return <Text size="sm">Provider rates unavailable.</Text>;
  const selected = new Set(associationIds);
  const associated = mappings.filter(m => selected.has(m.modelProviderTypeAssociationId));
  const types = new Set(associated.map(m => m.provider?.providerType));
  return (
    <Stack gap="xs">
      {types.size === 0 && <Text size="sm">Select a mapped chat model to preview its batch rates.</Text>}
      {Array.from(types).map(type => {
        const config = Object.values(catalog.data ?? {}).find(c => c?.providerType === type);
        const preview = batchPreviewRates(config, rates);
        const name = config?.displayName ?? type ?? 'Unknown provider';
        return <div key={type ?? 'unknown'}>
          <Text size="sm" fw={600}>{name}</Text>
          {!preview ? <Text size="sm">No eligible rate. A supported provider and positive standard chat rates are required.</Text> : <>
            <Text size="sm">{amount(preview.multiplier)}× {typeof rates.override === 'number' ? 'operator override' : 'provider default'}. Estimated USD per million tokens.</Text>
            <Text size="sm">Input ${amount(preview.input)} · Output ${amount(preview.output)} · Reasoning ${amount(preview.reasoning)}</Text>
            <Text size="sm">Cache read ${amount(preview.cached)} · Cache write ${amount(preview.write)}</Text>
            {config?.batchUsesStandardInputForCache && <Text size="xs">Groq charges the batch input rate for cached tokens.</Text>}
          </>}
        </div>;
      })}
      <Text size="xs" c="dimmed">The provider instance and exact model must allow new batches. Trusted provider charges use the reported final price and configured markup.</Text>
    </Stack>
  );
}
