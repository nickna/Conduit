'use client';

import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  ActionIcon, Alert, Badge, Button, Container, Group, NumberInput, Paper,
  Select, SimpleGrid, Skeleton, Stack, Switch, Text, TextInput, Title,
} from '@mantine/core';
import { useDebouncedValue } from '@mantine/hooks';
import { modals } from '@mantine/modals';
import { useQuery } from '@tanstack/react-query';
import { getErrorStatusCode } from '@/lib/conduit-common';
import { IconPlus, IconTrash } from '@tabler/icons-react';
import { notify } from '@/lib/notifications';
import { withAdminClient } from '@/lib/client/adminClient';
import type {
  CacheInjectionPointDto,
  PromptCachingCapabilityDto,
  PromptCachingConfigDto,
  PromptCachingRuleDto,
} from '@/lib/admin-api';

const emptyConfig: PromptCachingConfigDto = { schemaVersion: 3, enabled: false, rules: [] };

export default function PromptCachingPage() {
  const [config, setConfig] = useState<PromptCachingConfigDto>(emptyConfig);
  const nextRuleId = useRef(0);
  const [ruleIds, setRuleIds] = useState<number[]>([]);
  const [capabilities, setCapabilities] = useState<PromptCachingCapabilityDto[]>([]);
  const [snapshot, setSnapshot] = useState('');
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [configurationError, setConfigurationError] = useState<string | null>(null);
  const [replacement, setReplacement] = useState(false);
  const [aliasFilter, setAliasFilter] = useState('');
  const [providerFilter, setProviderFilter] = useState('');

  const managedCapabilities = useMemo(() => capabilities.filter(c => !c.providerManaged), [capabilities]);
  const providerManaged = useMemo(() => capabilities.filter(c => c.providerManaged), [capabilities]);
  const isDirty = JSON.stringify(config) !== snapshot;

  const [alias] = useDebouncedValue(aliasFilter.trim(), 250);
  const [provider] = useDebouncedValue(providerFilter.trim(), 250);
  const { data: analytics, error: analyticsError, refetch } = useQuery({
    queryKey: ['prompt-caching-analytics', alias, provider],
    queryFn: ({ signal }) => withAdminClient(client =>
      client.configuration.getPromptCachingAnalytics(
        { alias: alias || undefined, provider: provider || undefined }, { signal },
      )),
  });

  const load = useCallback(async (signal?: AbortSignal) => {
    setLoading(true);
    try {
      const [policy, catalog] = await Promise.all([
        withAdminClient(client => client.configuration.getPromptCachingConfig({ signal }))
          .catch((error: unknown) => {
            if (getErrorStatusCode(error) === 409) return null;
            throw error;
          }),
        withAdminClient(client => client.configuration.getPromptCachingCapabilities({ signal })),
      ]);
      if (signal?.aborted) return;
      setRuleIds((policy?.rules ?? []).map(() => nextRuleId.current++));
      setConfig(policy ?? emptyConfig);
      setSnapshot(policy ? JSON.stringify(policy) : '');
      setCapabilities(catalog);
      setReplacement(policy === null);
      setConfigurationError(null);
    } catch {
      if (!signal?.aborted) setConfigurationError('Unable to load the policy and supported routes. Saving is disabled.');
    } finally {
      if (!signal?.aborted) setLoading(false);
    }
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  const updateRule = (index: number, update: Partial<PromptCachingRuleDto>) => {
    setConfig(current => ({
      ...current,
      rules: current.rules.map((rule, i) => i === index ? { ...rule, ...update } : rule),
    }));
  };

  const addRule = () => {
    const capability = managedCapabilities[0];
    if (!capability) return;
    const strategy = capability.strategies[0];
    const id = nextRuleId.current++;
    setRuleIds(ids => [...ids, id]);
    setConfig(current => ({
      ...current,
      enabled: true,
      rules: [...current.rules, {
        name: `Caching rule ${current.rules.length + 1}`,
        enabled: true,
        provider: capability.provider,
        modelPattern: capability.modelPattern,
        strategy,
        ttl: capability.ttls[0] ?? null,
        injectionPoints: strategy === 'Explicit' ? [{ role: 'system', index: 0 }] : [],
      }],
    }));
  };

  const save = async () => {
    if (configurationError || loading || saving) return;
    setSaving(true);
    try {
      const next = await withAdminClient(client => client.configuration.updatePromptCachingConfig(config));
      setConfig(next);
      setSnapshot(JSON.stringify(next));
      setReplacement(false);
      notify.success('Provider-aware prompt caching policy saved.', 'Saved');
    } catch (error) {
      notify.error(error instanceof Error ? error.message : 'Failed to save prompt caching policy.');
    } finally {
      setSaving(false);
    }
  };

  const confirmSave = () => {
    if (!replacement) {
      void save();
      return;
    }
    modals.openConfirmModal({
      title: 'Replace the stored prompt caching policy?',
      children: <Text>The existing rules cannot be read and will be overwritten with this draft.</Text>,
      labels: { confirm: 'Replace policy', cancel: 'Cancel' },
      confirmProps: { color: 'red' },
      onConfirm: () => void save(),
    });
  };

  if (loading) return <Container size="lg" py="xl"><Skeleton height={280} /></Container>;

  return (
    <Container size="lg" py="xl">
      <Stack gap="lg">
        <div>
          <Group gap="sm"><Title order={2}>Prompt Caching</Title><Badge>Policy v3</Badge></Group>
          <Text c="dimmed" size="sm">
            Admin rules fill missing provider controls. Caller-provided cache keys, modes, lifetimes, and
            content breakpoints always take precedence.
          </Text>
        </div>

        <Paper withBorder p="md">
          <Stack gap="sm">
            <Group grow><TextInput label="Alias filter" value={aliasFilter} onChange={event => setAliasFilter(event.currentTarget.value)} /><TextInput label="Provider filter" value={providerFilter} onChange={event => setProviderFilter(event.currentTarget.value)} /></Group>
            {analyticsError && (
              <Alert color="orange" title="Analytics unavailable">
                <Button variant="light" onClick={() => void refetch()}>Retry analytics</Button>
              </Alert>
            )}
            {!analyticsError && !analytics && <Skeleton height={100} />}
            {!analyticsError && analytics && (
              <SimpleGrid cols={{ base: 2, md: 4 }}>
                <div><Text size="xs" c="dimmed">Realized net savings</Text><Text fw={700}>${(analytics?.netSavings ?? 0).toFixed(4)}</Text></div>
                <div><Text size="xs" c="dimmed">Hit rate</Text><Text fw={700}>{analytics && analytics.readEvents + analytics.eligibleMisses > 0 ? `${(100 * analytics.readEvents / (analytics.readEvents + analytics.eligibleMisses)).toFixed(1)}%` : '—'}</Text></div>
                <div><Text size="xs" c="dimmed">Cached tokens</Text><Text fw={700}>{(analytics?.cachedTokens ?? 0).toLocaleString()}</Text></div>
                <div><Text size="xs" c="dimmed">Write premium</Text><Text fw={700}>${(analytics?.writePremium ?? 0).toFixed(4)}</Text></div>
                <div><Text size="xs" c="dimmed">Latency delta</Text><Text fw={700}>{analytics && typeof analytics.hitLatencyMs === 'number' && typeof analytics.missLatencyMs === 'number' ? `${(analytics.missLatencyMs - analytics.hitLatencyMs).toFixed(0)} ms` : '—'}</Text></div>
                <div><Text size="xs" c="dimmed">Affinity reuse</Text><Text fw={700}>{analytics?.affinityReuse ?? 0}</Text></div>
                <div><Text size="xs" c="dimmed">Failovers</Text><Text fw={700}>{analytics?.failovers ?? 0}</Text></div>
                <div><Text size="xs" c="dimmed">Requests</Text><Text fw={700}>{analytics?.requests ?? 0}</Text></div>
              </SimpleGrid>
            )}
          </Stack>
        </Paper>

        {configurationError ? (
          <Alert color="red" title="Policy unavailable">
            <Text>{configurationError}</Text>
            <Button onClick={() => void load()}>Retry policy</Button>
          </Alert>
        ) : (
          <Stack gap="lg">
            {replacement && <Alert color="orange" title="Invalid stored policy">Saving will replace the unreadable policy.</Alert>}

            <Switch
              size="lg"
              label="Enable managed prompt caching rules"
              checked={config.enabled}
              onChange={event => setConfig({ ...config, enabled: event.currentTarget.checked })}
            />

            <Group justify="space-between">
              <Text fw={600}>Ordered rules (first match wins)</Text>
              <Button leftSection={<IconPlus size={16} />} onClick={addRule} disabled={!managedCapabilities.length}>Add rule</Button>
            </Group>

            {config.rules.length === 0 && <Alert color="blue">No managed rules configured. Automatic provider caching is unaffected.</Alert>}

            {config.rules.map((rule, index) => {
              const capability = managedCapabilities.find(c => c.modelPattern === rule.modelPattern && c.provider === rule.provider);
              const explicit = rule.strategy === 'Explicit';
              return (
                <Paper key={ruleIds[index]} withBorder p="md">
                  <Stack gap="sm">
                    <Group justify="space-between">
                      <Switch checked={rule.enabled} label={`Rule ${index + 1}`} onChange={event => updateRule(index, { enabled: event.currentTarget.checked })} />
                      <ActionIcon color="red" variant="subtle" aria-label="Delete rule" onClick={() => {
                        setRuleIds(ids => ids.filter((id, i) => i !== index));
                        setConfig(current => ({ ...current, rules: current.rules.filter((item, i) => i !== index) }));
                      }}><IconTrash size={16} /></ActionIcon>
                    </Group>
                    <TextInput label="Name" value={rule.name} onChange={event => updateRule(index, { name: event.currentTarget.value })} />
                    <Select
                      label="Supported route"
                      data={managedCapabilities.map(c => ({ value: `${c.provider}|${c.modelPattern}`, label: `${c.provider} · ${c.modelPattern}` }))}
                      value={`${rule.provider}|${rule.modelPattern}`}
                      onChange={value => {
                        const nextCapability = managedCapabilities.find(c => `${c.provider}|${c.modelPattern}` === value);
                        if (!nextCapability) return;
                        const strategy = nextCapability.strategies[0];
                        updateRule(index, {
                          modelPattern: nextCapability.modelPattern,
                          provider: nextCapability.provider,
                          strategy,
                          ttl: nextCapability.ttls[0] ?? null,
                          injectionPoints: strategy === 'Explicit' ? [{ role: 'system', index: 0 }] : [],
                        });
                      }}
                    />
                    <Group grow align="end">
                      <Select label="Strategy" data={(capability?.strategies ?? []).map(s => ({ value: s, label: s === 'Automatic' ? 'Automatic conversation caching' : 'Explicit breakpoints' }))} value={rule.strategy} onChange={value => {
                        if (!value) return;
                        let injectionPoints: CacheInjectionPointDto[] = [];
                        if (value === 'Explicit') {
                          injectionPoints = rule.injectionPoints.length > 0
                            ? rule.injectionPoints
                            : [{ role: 'system', index: 0 }];
                        }
                        updateRule(index, { strategy: value, injectionPoints });
                      }} />
                      <Select label="Lifetime" data={(capability?.ttls ?? []).map(ttl => ({ value: ttl, label: ttl }))} value={rule.ttl ?? null} onChange={value => updateRule(index, { ttl: value })} disabled={!capability?.ttls.length} />
                    </Group>
                    {capability?.minimumTokens && <Text size="xs" c="dimmed">Prefixes shorter than approximately {capability.minimumTokens.toLocaleString()} tokens may not be cached.</Text>}
                    {explicit && (
                      <Stack gap="xs">
                        <Group justify="space-between"><Text size="sm" fw={600}>Breakpoints ({rule.injectionPoints.length}/{capability?.maxBreakpoints ?? 4})</Text><Button size="xs" variant="light" disabled={rule.injectionPoints.length >= (capability?.maxBreakpoints ?? 4)} onClick={() => updateRule(index, { injectionPoints: [...rule.injectionPoints, { role: 'user', index: -1 }] })}>Add breakpoint</Button></Group>
                        {rule.injectionPoints.map((point, pointIndex) => <Group key={pointIndex} grow>
                          <Select data={['system', 'developer', 'user', 'assistant']} value={point.role ?? null} onChange={value => updateRule(index, { injectionPoints: rule.injectionPoints.map((p, i) => i === pointIndex ? { ...p, role: value } : p) })} />
                          <NumberInput value={point.index ?? ''} placeholder="All matching" allowDecimal={false} min={-100} max={100} onChange={value => updateRule(index, { injectionPoints: rule.injectionPoints.map((p, i) => i === pointIndex ? { ...p, index: value === '' ? null : Number(value) } : p) })} />
                          <ActionIcon color="red" variant="subtle" onClick={() => updateRule(index, { injectionPoints: rule.injectionPoints.filter((pointItem, i) => pointItem && i !== pointIndex) })}><IconTrash size={16} /></ActionIcon>
                        </Group>)}
                      </Stack>
                    )}
                  </Stack>
                </Paper>
              );
            })}

            {providerManaged.length > 0 && <Alert title="Provider-managed automatic caching" color="gray">{providerManaged.map(c => `${c.provider} ${c.modelPattern}`).join(' · ')}</Alert>}
            <Group justify="flex-end">
              <Button variant="default" disabled={saving} onClick={() => void load()}>Reset</Button>
              <Button loading={saving} disabled={!isDirty} onClick={confirmSave}>Save policy</Button>
            </Group>
          </Stack>
        )}
      </Stack>
    </Container>
  );
}
