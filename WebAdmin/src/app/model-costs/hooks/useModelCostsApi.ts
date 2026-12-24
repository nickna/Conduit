'use client';

import { useMutation } from '@tanstack/react-query';
import { withAdminClient } from '@/lib/client/adminClient';
import { useAdminMutation } from '@/hooks/useAdminMutation';
import { notify } from '@/lib/notifications';
import { downloadFile, priceForImport, serializeModelCostsToCsv, type ParsedModelCost } from '../utils/csvHelpers';
import type {
  ModelCost,
  CreateModelCostDto,
  UpdateModelCostDto,
  ModelCostListResponse,
  ModelCostFilters,
} from '../types/modelCost';
import { type ModelDto, type ModelProviderMappingDto } from '@/lib/admin-api';
import { readAllPages } from '@/lib/admin-api/client/pagination';

/**
 * Fetch model costs with pagination and filters.
 * This is a standalone async function (not a hook) for use inside useQuery.
 */
export async function fetchModelCosts(page = 1, pageSize = 50, filters?: ModelCostFilters, signal?: AbortSignal): Promise<ModelCostListResponse> {
  const result = await withAdminClient(client =>
    client.modelCosts.list({
      page,
      pageSize,
      provider: filters?.providerId,
      isActive: filters?.isActive,
      modelType: filters?.modelType,
    }, { signal })
  );

  return {
    items: result.items,
    totalCount: result.totalCount,
    page: result.page,
    pageSize: result.pageSize,
    totalPages: result.totalPages ?? Math.ceil(result.totalCount / result.pageSize),
  };
}

export async function fetchModelCostById(id: number): Promise<ModelCost> {
  return withAdminClient(client => client.modelCosts.getById(id));
}

// --- Mutation hooks using useAdminMutation ---

export function useCreateModelCost() {
  return useAdminMutation<ModelCost, CreateModelCostDto>({
    mutationFn: (data) => (client) => client.modelCosts.create(data),
    successMessage: 'Model pricing created successfully',
    invalidateKeys: ['model-costs', 'models'],
  });
}

export function useUpdateModelCost() {
  return useAdminMutation<ModelCost, { id: number; data: UpdateModelCostDto }>({
    mutationFn: ({ id, data }) => (client) => client.modelCosts.update(id, data),
    successMessage: 'Model pricing updated successfully',
    invalidateKeys: ['model-costs', 'models'],
  });
}

export function useDeleteModelCost() {
  return useAdminMutation<void, number>({
    mutationFn: (id) => (client) => client.modelCosts.deleteById(id),
    successMessage: 'Model pricing deleted successfully',
    invalidateKeys: ['model-costs'],
  });
}

export function indexPricingAliases(mappings: Pick<ModelProviderMappingDto,
  'modelAlias' | 'providerModelId' | 'modelProviderTypeAssociationId'>[]) {
  const byAlias = new Map<string, number | null>();
  for (const mapping of mappings) {
    const id = mapping.modelProviderTypeAssociationId;
    if (!id) continue;
    for (const name of [mapping.modelAlias, mapping.providerModelId]) {
      const alias = name.trim().toLowerCase();
      if (alias) byAlias.set(alias, byAlias.has(alias) && byAlias.get(alias) !== id ? null : id);
    }
  }
  return byAlias;
}

function catalogIdentifiers(models: ModelDto[]) {
  return new Map(models.flatMap(model => (model.identifiers ?? []).map(link => [link.id, link.identifier] as const)));
}

type PriceLookup = { identifiers: Map<number, string> } | { aliases: Map<string, number | null> };

export function preparePriceImport(items: ParsedModelCost[], lookup: PriceLookup) {
  const costs: CreateModelCostDto[] = [];
  const errors: { costName: string; error: string }[] = [];
  const assigned = new Set<number>();
  for (const item of items) {
    const ids = new Set<number>();
    let error: string | undefined;
    if ('identifiers' in lookup) {
      // Current exports carry provider identifiers (not necessarily routed aliases).
      // Verify the exact set of names even when providers share an identifier string.
      const expected = [...item.modelAliases].sort();
      const current = (item.associationIds ?? []).map(id => lookup.identifiers.get(id)).sort();
      for (const id of item.associationIds ?? []) ids.add(id);
      if (!ids.size || ids.size !== current.length || current.length !== expected.length ||
          current.some((name, index) => name !== expected[index])) {
        error = 'Model identifiers do not match the exported association IDs. Review the assignments first.';
      }
    } else {
      for (const alias of item.modelAliases) {
        const id = lookup.aliases.get(alias.toLowerCase());
        if (!id) {
          error = id === null ? `Multiple model associations match “${alias}”.` : `No mapping matches “${alias}”.`;
          break;
        }
        ids.add(id);
      }
    }
    if (error) {
      errors.push({ costName: item.costName, error });
      continue;
    }
    for (const id of ids) {
      if (assigned.has(id)) throw new Error(`More than one price claims provider identifier #${id}.`);
      assigned.add(id);
    }
    costs.push({ ...priceForImport(item), modelProviderTypeAssociationIds: [...ids] });
  }
  return { costs, errors };
}

export function useImportModelCostsWithAliases() {
  return useMutation({
    mutationFn: (items: ParsedModelCost[]) => withAdminClient(async client => {
      const snapshot = items[0]?.snapshot ?? false;
      const lookup = snapshot
        ? { identifiers: catalogIdentifiers(await client.models.list()) }
        : { aliases: indexPricingAliases(await client.modelMappings.list()) };
      const { costs, errors } = preparePriceImport(items, lookup);
      if (!costs.length) return { success: 0, failed: errors.length, errors };
      const result = await client.modelCosts.import(costs, { snapshot });
      return {
        success: result.success, failed: result.failed + errors.length,
        errors: [...errors, ...result.errors.map(error => ({ costName: '', error }))],
      };
    }),
    onSuccess: result => {
      const summary = `Imported ${result.success} model ${result.success === 1 ? 'price' : 'prices'}.`;
      if (result.failed) {
        const details = result.errors.map(({ costName, error }) => [costName, error].filter(Boolean).join(' – '));
        notify.warning(`${summary} ${result.failed} failed. ${details.join(' ')}`);
      } else notify.success(summary);
    },
    onError: error => notify.error(error, 'Failed to import model costs'),
  });
}

export async function fetchAllModelCosts(signal?: AbortSignal): Promise<ModelCost[]> {
  return readAllPages(async ({ page = 1, pageSize = 100 }) => {
    const { items: data, totalCount: totalItems, ...meta } = await fetchModelCosts(page, pageSize, undefined, signal);
    return { data, pagination: { ...meta, totalItems } };
  }, signal);
}

export function useExportModelCosts() {
  return useMutation<void, Error, 'csv' | 'json'>({
    mutationFn: async format => {
      const costs = await withAdminClient(async client => {
        const prices = await client.modelCosts.listForExport();
        // The normal price response omits disabled aliases but keeps their IDs.
        if (prices.some(p => p.associatedModelAliases.length !== p.modelProviderTypeAssociationIds.length)) {
          const identifiers = catalogIdentifiers(await client.models.list());
          for (const price of prices) {
            price.associatedModelAliases = price.modelProviderTypeAssociationIds.map(id => {
              const name = identifiers.get(id);
              if (!name) throw new Error(`Provider identifier #${id} is unavailable. Refresh before exporting.`);
              return name;
            });
          }
        }
        return prices;
      });
      const contents = format === 'csv'
        ? serializeModelCostsToCsv(costs)
        : JSON.stringify(costs, null, 2);
      const contentType = format === 'csv' ? 'text/csv;charset=utf-8' : 'application/json';
      const date = new Date().toISOString().slice(0, 10);
      downloadFile(new Blob([contents], { type: contentType }), `model-costs-${date}.${format}`);
    },
    onSuccess: () => notify.success('Model costs exported successfully'),
    onError: error => notify.error(error, 'Failed to export model costs'),
  });
}
