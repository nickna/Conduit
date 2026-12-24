'use client';

import { withAdminClient } from '@/lib/client/adminClient';
import { notify } from '@/lib/notifications';
import { useAdminMutation } from '@/hooks/useAdminMutation';
import type {
  DriftItemFilter,
  DriftActionResultDto,
  BulkDriftActionResponse,
  ProviderSyncRunDto,
} from '@/lib/admin-api';

export const DRIFT_QUERY_KEY = 'provider-sync-drift';
export const RUNS_QUERY_KEY = 'provider-sync-runs';

/**
 * Fetch drift items (defaults to Pending on the server), optionally filtered.
 * Standalone async function for use inside useQuery.
 */
export async function fetchDrift(filter?: DriftItemFilter, signal?: AbortSignal) {
  return withAdminClient((client) => client.providerSync.listDrift(filter, { signal }));
}

/**
 * Fetch recent sync runs for the history panel.
 */
export async function fetchSyncRuns(page = 1, pageSize = 25, signal?: AbortSignal) {
  return withAdminClient((client) => client.providerSync.listRuns(page, pageSize, { signal }));
}

// --- Mutation hooks using useAdminMutation ---

export function reportReview(action: 'Applied' | 'Dismissed', result: DriftActionResultDto | BulkDriftActionResponse) {
  const decisions = 'results' in result ? result.results : [result];
  const failed = decisions.filter(item => item.stale || !item.success);
  const succeeded = 'results' in result ? result.succeededCount : Number(result.success && !result.stale);
  const count = Math.max('results' in result ? result.failedCount : 0, failed.length);
  if (count === 0) {
    notify.success(`${action} ${succeeded} drift item${succeeded === 1 ? '' : 's'}.`);
    return;
  }
  const reasons = failed.slice(0, 3).map(item =>
    `#${item.id} ${item.stale ? 'Values changed. Run sync again.' : item.error ?? 'Review failed.'}`);
  const message = [`${action} ${succeeded}. ${count} skipped or failed.`, ...reasons].join(' ');
  if (succeeded || failed.some(item => item.stale)) notify.warning(message);
  else notify.error(new Error(message));
}

export function useApplyDrift() {
  return useAdminMutation<DriftActionResultDto, number>({
    mutationFn: (id) => (client) => client.providerSync.apply(id),
    onSuccess: result => reportReview('Applied', result),
    invalidateKeys: [DRIFT_QUERY_KEY, 'model-mappings', 'models', 'model-costs'],
  });
}

export function useDismissDrift() {
  return useAdminMutation<DriftActionResultDto, number>({
    mutationFn: (id) => (client) => client.providerSync.dismiss(id),
    onSuccess: result => reportReview('Dismissed', result),
    invalidateKeys: [DRIFT_QUERY_KEY],
  });
}

export function useBulkApplyDrift() {
  return useAdminMutation<BulkDriftActionResponse, number[]>({
    mutationFn: (ids) => (client) => client.providerSync.applyBulk(ids),
    onSuccess: result => reportReview('Applied', result),
    invalidateKeys: [DRIFT_QUERY_KEY, 'model-mappings', 'models', 'model-costs'],
  });
}

export function useBulkDismissDrift() {
  return useAdminMutation<BulkDriftActionResponse, number[]>({
    mutationFn: (ids) => (client) => client.providerSync.dismissBulk(ids),
    onSuccess: result => reportReview('Dismissed', result),
    invalidateKeys: [DRIFT_QUERY_KEY],
  });
}

export function useRunSync() {
  return useAdminMutation<ProviderSyncRunDto, void>({
    mutationFn: () => (client) => client.providerSync.run(),
    onSuccess: run => {
      if (run.status === 'Failed') notify.error(new Error(run.errorMessage ?? 'Provider sync failed.'));
      else notify.success(`Sync ${run.status.toLowerCase()}. ${run.itemsCreated} new, ${run.itemsUpdated} updated, ${run.itemsAutoResolved} auto-resolved.`);
    },
    invalidateKeys: [DRIFT_QUERY_KEY, RUNS_QUERY_KEY],
  });
}
