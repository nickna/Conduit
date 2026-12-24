import { MantineProvider } from '@mantine/core';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, fireEvent, render, renderHook, screen, waitFor } from '@testing-library/react';
import { withAdminClient } from '@/lib/client/adminClient';
import { notify } from '@/lib/notifications';
import { useMediaAssets } from '../hooks/useMediaAssets';
import MediaAssetsContent from './MediaAssetsContent';

beforeAll(() => { HTMLElement.prototype.scrollIntoView = jest.fn(); });

jest.mock('@/lib/client/adminClient', () => ({ withAdminClient: jest.fn() }));
jest.mock('@/lib/notifications', () => ({ notify: { success: jest.fn(), error: jest.fn(), warning: jest.fn() } }));

const key = { id: 7, virtualKeyGroupId: 1, keyName: 'Original' };
const media = { id: 'file', virtualKeyId: 7, storageKey: 'clip.mp4', mediaType: 'video', prompt: 'Original clip',
  storageUrl: '/clip.mp4', createdAt: new Date(2026, 5, 15, 14).toISOString() };

async function setup() {
  const listAll = jest.fn().mockResolvedValue([key]);
  const getMediaByVirtualKey = jest.fn().mockResolvedValue([media]);
  const deleteMedia = jest.fn();
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  jest.mocked(withAdminClient).mockImplementation(callback => callback({
    virtualKeyGroups: { listAll: async () => [{ id: 2, groupName: 'Other' }, { id: 3, groupName: 'Last' }] },
    virtualKeys: { listAll },
    media: { getMediaByVirtualKey, deleteMedia,
      getMediaStats: async () => ({ totalFiles: 1, totalSizeBytes: 0, byMediaType: {}, groupQuotaUsage: [] }) },
  } as never));
  render(<QueryClientProvider client={queryClient}><MantineProvider env="test">
    <MediaAssetsContent />
  </MantineProvider></QueryClientProvider>);
  await screen.findByText('Original clip');
  return { queryClient, listAll, getMediaByVirtualKey, deleteMedia };
}

function changeGroup(group: string) {
  fireEvent.click(screen.getByPlaceholderText('All Key Groups'));
  fireEvent.click(screen.getByText(group));
}

it('drops selections immediately and never restores them after a failed group lookup', async () => {
  const { listAll, deleteMedia } = await setup();
  fireEvent.click(screen.getByRole('checkbox', { name: 'Select clip.mp4' }));
  expect(screen.getByRole('button', { name: 'Delete Selected' })).toBeEnabled();
  listAll.mockRejectedValueOnce(new Error('forbidden'));
  changeGroup('Other');
  expect(screen.queryByText('Delete Selected')).toBeNull();
  expect(screen.queryByText('Original clip')).toBeNull();
  expect(await screen.findByText(/Failed to load virtual keys/)).toBeVisible();
  expect(screen.getByRole('button', { name: 'Cleanup Tools' })).toBeDisabled();
  expect(deleteMedia).not.toHaveBeenCalled();
});

it('rejects an apparently successful key lookup that contains keys from another group', async () => {
  const { getMediaByVirtualKey } = await setup();
  changeGroup('Other');
  expect(await screen.findByText(/Failed to load virtual keys/)).toBeVisible();
  expect(screen.queryByText('Original clip')).toBeNull();
  expect(getMediaByVirtualKey).toHaveBeenCalledTimes(1);
});

it('ignores late key results after another group takes over', async () => {
  const { listAll, getMediaByVirtualKey } = await setup();
  let finish = () => {};
  listAll.mockReturnValueOnce(new Promise(resolve => { finish = () => resolve([{ ...key, virtualKeyGroupId: 2 }]); }))
    .mockResolvedValueOnce([{ id: 8, virtualKeyGroupId: 3, keyName: 'Current' }]);
  getMediaByVirtualKey.mockResolvedValueOnce([{ ...media, virtualKeyId: 8, prompt: 'Latest clip' }]);
  changeGroup('Other');
  changeGroup('Last');
  await screen.findByText('Latest clip');
  await act(async () => { finish(); });
  expect(screen.getByText('Latest clip')).toBeVisible();
  expect(screen.queryByText('Original clip')).toBeNull();
});

it('starts only available downloads and surfaces a failed refresh instead of showing stale results', async () => {
  const { getMediaByVirtualKey } = await setup();
  const clicked = jest.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {});
  try {
    fireEvent.click(screen.getByRole('radio', { name: 'Videos' }));
    fireEvent.click(screen.getByRole('checkbox', { name: 'Select clip.mp4' }));
    fireEvent.click(screen.getByText('Download Selected'));
    await waitFor(() => expect(notify.success).toHaveBeenCalledWith('Started 1 of 1 downloads'));
    expect(clicked).toHaveBeenCalledTimes(1);
    expect(clicked.mock.contexts[0]).toHaveAttribute('href', '/clip.mp4');
    getMediaByVirtualKey.mockRejectedValueOnce(new Error('forbidden'));
    fireEvent.click(screen.getByText('Refresh'));
    expect(await screen.findByText(/Failed to load media/)).toBeVisible();
    expect(screen.queryByText('Original clip')).toBeNull();
    fireEvent.click(screen.getByText('Refresh'));
    await screen.findByText('Original clip');
    expect(screen.queryByText('Delete Selected')).toBeNull();
  } finally {
    clicked.mockRestore();
  }
});

it('includes the entire local end date and excludes the next day', async () => {
  const { queryClient } = await setup();
  const { result } = renderHook(() => useMediaAssets(7), {
    wrapper: ({ children }) => <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>,
  });
  act(() => result.current.applyFilters({ fromDate: '2026-06-15', toDate: '2026-06-15' }));
  expect(result.current.media).toEqual([media]);
  act(() => result.current.applyFilters({ fromDate: '2026-06-14', toDate: '2026-06-14' }));
  expect(result.current.media).toEqual([]);
});

it('reports skipped files when no download URL is present', async () => {
  const { getMediaByVirtualKey } = await setup();
  getMediaByVirtualKey.mockResolvedValueOnce([{ ...media, storageUrl: null, prompt: 'No source' }]);
  fireEvent.click(screen.getByText('Refresh'));
  await screen.findByText('No source');
  expect(screen.getByRole('button', { name: 'Download media' })).toBeDisabled();
  fireEvent.click(screen.getByRole('checkbox', { name: 'Select clip.mp4' }));
  fireEvent.click(screen.getByText('Download Selected'));
  expect(notify.warning).toHaveBeenCalledWith('Started 0 of 1 downloads. Some files have no download URL.');
});
