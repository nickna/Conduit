import { useEffect, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import type { AdminPage } from '@/lib/admin-api/client/pagination';

/** Shared server paging. Move back to the last available page after a delete or review. */
export function useAdminPage<T>(
  queryKey: readonly unknown[],
  fetchPage: (page: number, pageSize: number, signal: AbortSignal) => Promise<AdminPage<T>>,
  initialSize = 50,
  enabled = true,
) {
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(initialSize);
  const { data, isLoading, error, refetch } = useQuery({
    enabled,
    queryKey: [...queryKey, page, pageSize],
    queryFn: ({ signal }) => fetchPage(page, pageSize, signal),
  });
  const totalPages = data?.pagination.totalPages;
  useEffect(() => {
    if (totalPages !== undefined && page > Math.max(1, totalPages)) setPage(Math.max(1, totalPages));
  }, [page, totalPages]);
  const pagination = {
    page,
    pageSize: data?.pagination.pageSize ?? pageSize,
    total: data?.pagination.totalItems ?? 0,
    onPageChange: setPage,
    onPageSizeChange: (size: number) => { setPageSize(size); setPage(1); },
  };
  return { data, isLoading, error, refetch, pagination };
}
