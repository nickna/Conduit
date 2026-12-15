'use client';

import { useState } from 'react';
import {
  Alert, Button, Checkbox, Group, NativeSelect, Pagination, ScrollArea, Stack, Table, Text, TextInput,
} from '@mantine/core';

import type { components } from '@/generated/admin-api';

type Preview = components['schemas']['CatalogPreview'];
type Item = components['schemas']['CatalogPreviewItem'];
type Rates = components['schemas']['CatalogRates'];
type Selections = components['schemas']['CatalogApplyRequest']['selections'];

const pageSize = 20;
const rateLabels: [keyof Rates, string][] = [
  ['inputPerMillionTokens', 'Input'],
  ['outputPerMillionTokens', 'Output'],
  ['cachedInputPerMillionTokens', 'Cached input'],
  ['embeddingPerMillionTokens', 'Embedding'],
  ['audioPerMinute', 'Audio / min'],
  ['audioPerThousandCharacters', 'Audio / 1k chars'],
];
const dollars = new Intl.NumberFormat('en-US', {
  style: 'currency', currency: 'USD', maximumFractionDigits: 10,
});
const percent = new Intl.NumberFormat('en-US', {
  style: 'percent', signDisplay: 'exceptZero', maximumFractionDigits: 2,
});

function RateComparison({ item }: { item: Item }) {
  const rates = rateLabels.filter(([key]) =>
    typeof item.current?.[key] === 'number' || typeof item.proposed?.[key] === 'number');
  if (!rates.length) return '—';
  return rates.map(([key, label]) => {
    const current = item.current?.[key];
    const proposed = item.proposed?.[key];
    const change = typeof current === 'number' && current > 0 && typeof proposed === 'number'
      ? percent.format((proposed - current) / current)
      : null;
    return (
      <Text key={key} size="xs" style={{ fontVariantNumeric: 'tabular-nums' }}>
        {label} {typeof current === 'number' ? dollars.format(current) : '—'} →{' '}
        {typeof proposed === 'number' ? dollars.format(proposed) : '—'}
        {change && ` (${change})`}
      </Text>
    );
  });
}

function standardChange(action: string) {
  return action === 'create' || action === 'update';
}

function needsApproval(item: Item) {
  return item.priceAction === 'local' || item.priceAction === 'shared';
}

function needsManualReview(item: Item) {
  return ['free', 'unavailable', 'dynamic'].includes(item.priceAction);
}

function defaultChoice(item: Item) {
  return {
    provider: item.provider,
    identifier: item.identifier,
    model: standardChange(item.modelAction),
    price: standardChange(item.priceAction),
  };
}

type ReviewProps = {
  preview: Preview;
  mode: string;
  applying: boolean;
  onBack: () => void;
  onApply: (selections: Selections) => void;
};

export function CatalogReview({ preview, mode, applying, onBack, onApply }: ReviewProps) {
  const [choices, setChoices] = useState(() => preview.items.map(defaultChoice));
  const [search, setSearch] = useState('');
  const [filter, setFilter] = useState('all');
  const [page, setPage] = useState(1);
  const showModels = mode !== 'pricing';
  const showPrices = mode !== 'models';
  const selected = choices.filter(choice => choice.model || choice.price);
  const overrides = choices.filter((choice, i) => choice.price && needsApproval(preview.items[i])).length;
  const term = search.trim().toLowerCase();

  // Keep the original row index across search, filtering and pagination. Identifiers can repeat across providers.
  const matching = preview.items.map((item, index) => ({ item, index })).filter(({ item, index }) => {
    if (!`${item.provider} ${item.identifier}`.toLowerCase().includes(term)) return false;
    switch (filter) {
      case 'changes': return standardChange(item.modelAction) || standardChange(item.priceAction);
      case 'overrides': return needsApproval(item);
      case 'conflicts': return item.modelAction === 'conflict' || item.priceAction === 'conflict';
      case 'unpriced': return needsManualReview(item);
      case 'selected': return choices[index].model || choices[index].price;
      default: return true;
    }
  });
  const pages = Math.max(1, Math.ceil(matching.length / pageSize));
  const currentPage = Math.min(page, pages);
  const visible = matching.slice((currentPage - 1) * pageSize, currentPage * pageSize);

  function toggle(index: number, field: 'model' | 'price', checked: boolean) {
    setChoices(previous => previous.map((choice, i) => {
      if (i !== index) return choice;
      if (field === 'model' && !checked && preview.items[i].modelAction === 'create') {
        return { ...choice, model: false, price: false };
      }
      return { ...choice, [field]: checked };
    }));
  }

  function setMatching(enabled: boolean) {
    const next = [...choices];
    for (const { item, index } of matching) {
      const defaults = defaultChoice(item);
      next[index] = {
        ...next[index],
        model: enabled && defaults.model,
        // Selecting a group must never opt in to replacing a local or shared price.
        price: enabled && (defaults.price || next[index].price),
      };
    }
    setChoices(next);
  }

  return (
    <Stack gap="sm">
      <Text size="sm">
        Catalog {preview.catalogVersion} · {preview.items.length} provider models.
        {showPrices && ' Rates are in USD per million tokens unless a different unit is shown.'}
      </Text>
      {showPrices && preview.items.some(needsApproval) && (
        <Alert color="yellow">
          Select local and shared prices individually. Each selected model will use a separate catalog price.
          Existing rules, discounts and schedules stay on the original price.
        </Alert>
      )}
      {showPrices && preview.items.some(needsManualReview) && (
        <Text size="sm" c="dimmed">
          Free, dynamic and unavailable entries keep any existing price active.
          Review these prices manually before routing traffic.
        </Text>
      )}
      <Group gap="xs">
        <TextInput
          aria-label="Search provider or model" placeholder="Search provider or model" style={{ flex: 1 }}
          value={search} onChange={event => { setSearch(event.currentTarget.value); setPage(1); }}
        />
        <NativeSelect
          aria-label="Filter changes" value={filter}
          onChange={event => { setFilter(event.currentTarget.value); setPage(1); }}
          data={[
            { value: 'all', label: 'All entries' },
            { value: 'changes', label: 'Creates and updates' },
            ...(showPrices ? [
              { value: 'overrides', label: 'Local and shared prices' },
              { value: 'unpriced', label: 'Free, dynamic or unavailable' },
            ] : []),
            { value: 'conflicts', label: 'Conflicts' },
            { value: 'selected', label: 'Selected' },
          ]}
        />
        <Button variant="light" size="xs" disabled={applying} onClick={() => setMatching(true)}>Select changes</Button>
        <Button variant="default" size="xs" disabled={applying} onClick={() => setMatching(false)}>Clear selection</Button>
      </Group>
      <Text size="xs" c="dimmed">Selection controls affect all {matching.length} matching entries across pages.</Text>
      <ScrollArea.Autosize mah="45vh">
        <Table stickyHeader highlightOnHover>
          <Table.Thead>
            <Table.Tr>
              <Table.Th>Provider and identifier</Table.Th>
              {showModels && <Table.Th>Model</Table.Th>}
              {showPrices && <Table.Th>Price</Table.Th>}
              {showPrices && <Table.Th>Current → Proposed</Table.Th>}
            </Table.Tr>
          </Table.Thead>
          <Table.Tbody>
            {visible.map(({ item, index }) => {
              const choice = choices[index];
              const label = `${item.provider} ${item.identifier}`;
              const needsModel = item.modelAction === 'create' && !choice.model;
              return (
                <Table.Tr key={index}>
                  <Table.Td maw={320} style={{ overflowWrap: 'anywhere' }}>
                    <Text c="dimmed" size="xs">{item.provider}</Text>
                    {item.identifier}
                    {item.detail && <Text size="xs" c="dimmed">{item.detail}</Text>}
                  </Table.Td>
                  {showModels && (
                    <Table.Td>
                      {standardChange(item.modelAction) ? (
                        <Checkbox
                          label={item.modelAction} aria-label={`Model ${label}`} checked={choice.model} disabled={applying}
                          onChange={event => toggle(index, 'model', event.currentTarget.checked)}
                        />
                      ) : item.modelAction}
                    </Table.Td>
                  )}
                  {showPrices && (
                    <>
                      <Table.Td>
                        {standardChange(item.priceAction) || needsApproval(item) ? (
                          <Checkbox
                            label={item.priceAction} aria-label={`Price ${label}`} checked={choice.price}
                            disabled={applying || needsModel}
                            onChange={event => toggle(index, 'price', event.currentTarget.checked)}
                          />
                        ) : item.priceAction}
                      </Table.Td>
                      <Table.Td><RateComparison item={item} /></Table.Td>
                    </>
                  )}
                </Table.Tr>
              );
            })}
          </Table.Tbody>
        </Table>
        {!matching.length && <Text ta="center" c="dimmed" py="md">No matching entries.</Text>}
      </ScrollArea.Autosize>
      {pages > 1 && <Pagination size="sm" value={currentPage} total={pages} onChange={setPage} />}
      <Group justify="space-between">
        <Text size="sm">
          Selected {selected.filter(choice => choice.model).length} models and {selected.filter(choice => choice.price).length} prices
          {overrides > 0 && ` including ${overrides} local or shared prices`}
        </Text>
        <Group gap="xs">
          <Button variant="default" disabled={applying} onClick={onBack}>Back</Button>
          <Button loading={applying} disabled={!selected.length} onClick={() => onApply(selected)}>Apply selected changes</Button>
        </Group>
      </Group>
    </Stack>
  );
}
