import type { paths } from '@/generated/admin-api';

export type BatchHistory = paths['/v1/admin/batches']['get']['responses'][200]['content']['application/json'];
export type BatchDetail = paths['/v1/admin/batches/{id}']['get']['responses'][200]['content']['application/json'];
type ListQuery = NonNullable<paths['/v1/admin/batches']['get']['parameters']['query']>;

export const batchStates = ['Ready', 'Submitting', 'Polling', 'Finalizing', 'Completed', 'Failed', 'Cancelled', 'Expired', 'NeedsReconciliation'];
export function stateLabel(status: string) {
  return status === 'NeedsReconciliation' ? 'Needs reconciliation' : status;
}
export function when(value?: string | null) {
  return value ? new Date(value).toLocaleString() : '—';
}

export function cost(value: string | null | undefined, fallback = 'Unavailable') {
  if (value === null || value === undefined) return fallback;
  // The ledger uses eight decimal places. Converting a large total to a JS number loses cents or fractions.
  const negative = value.startsWith('-');
  const [whole, fraction = ''] = (negative ? value.slice(1) : value).split('.');
  const formatted = whole.replace(/\B(?=(\d{3})+(?!\d))/g, ',');
  return `${negative ? '-' : ''}$${formatted}.${fraction.replace(/0+$/, '').padEnd(2, '0')}`;
}

function explain(status: number) {
  switch (status) {
    case 401: return 'Your session has expired. Sign in to continue.';
    case 403: return 'Site administrator access is required.';
    case 404: return 'This batch or retained file is no longer available.';
    case 400: return 'The batch filter or request is invalid.';
    case 409: return 'This batch can no longer be cancelled. Refresh its status.';
    case 503: return 'The batch service or private file storage is unavailable.';
    default: return 'The batch service could not complete the request. Try refreshing.';
  }
}

async function read<T>(path: string, signal: AbortSignal): Promise<T> {
  const response = await fetch(path, { cache: 'no-store', signal });
  if (!response.ok) throw new Error(explain(response.status));
  if (!response.headers.get('content-type')?.includes('application/json')) throw new Error('Unable to read the batch. Check your session and refresh.');
  return await response.json() as T;
}
export function batchHistory(filters: ListQuery, signal: AbortSignal): Promise<BatchHistory> {
  const params = new URLSearchParams();
  Object.entries(filters).forEach(([key, value]) => {
    if (typeof value === 'number' || typeof value === 'boolean' || (typeof value === 'string' && value !== '')) params.set(key, String(value));
  });
  return read<BatchHistory>(`/api/batches?${params}`, signal);
}
export function batchDetail(id: string, signal: AbortSignal): Promise<BatchDetail> {
  return read<BatchDetail>(`/api/batches/${encodeURIComponent(id)}`, signal);
}
export async function requestCancellation(id: string): Promise<void> {
  const response = await fetch(`/api/batches/${encodeURIComponent(id)}/cancel`, {
    method: 'POST', headers: new Headers([['X-Conduit-Batch-Action', 'cancel']]), redirect: 'error', cache: 'no-store',
  });
  if (response.status !== 202) throw new Error(explain(response.status));
}
