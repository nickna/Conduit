import type { components } from '@/generated/admin-api';

export interface AdminPage<T> {
  data: T[];
  pagination: components['schemas']['PaginationMetadata'];
}

export interface PageQuery {
  page?: number;
  pageSize?: number;
}

// Sequential requests keep only one page in flight. Never present a partial
// export or an incomplete selector if a response is missing or totals change.
export async function readAllPages<T>(
  read: (query: PageQuery) => Promise<AdminPage<T>>,
  signal?: AbortSignal,
): Promise<T[]> {
  const rows: T[] = [];
  let expected: AdminPage<T>['pagination'] | undefined;
  for (let page = 1; ; page++) {
    signal?.throwIfAborted();
    const result = await read(expected ? { page, pageSize: expected.pageSize } : {});
    signal?.throwIfAborted();
    const meta = result.pagination;
    expected ??= meta;
    if (meta?.page !== page || !Number.isSafeInteger(meta.pageSize) || meta.pageSize < 1 ||
        !Number.isSafeInteger(meta.totalItems) || meta.totalItems < 0 ||
        !Number.isSafeInteger(meta.totalPages) || meta.totalPages < 0 ||
        meta.totalPages !== expected.totalPages || meta.pageSize !== expected.pageSize ||
        meta.totalItems !== expected.totalItems || !Array.isArray(result.data) ||
        result.data.length > meta.pageSize || (result.data.length === 0 && meta.totalItems > 0)) {
      throw new Error('Incomplete Admin results. Reload the list and try again.');
    }
    rows.push(...result.data);
    if (page >= meta.totalPages) {
      if (rows.length !== meta.totalItems) throw new Error('The list changed while loading. Please refresh.');
      return rows;
    }
    if (page >= 1000 || rows.length >= meta.totalItems) {
      throw new Error('Cannot load the complete list. Narrow the selection and try again.');
    }
  }
}
