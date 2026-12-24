'use client';

import { useState } from 'react';
import { Alert, Stack, Group, Button, Select, Text, Modal } from '@mantine/core';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { IconRefresh, IconTrash } from '@tabler/icons-react';
import { notify } from '@/lib/notifications';
import { withAdminClient } from '@/lib/client/adminClient';
import { useMediaAssets } from '../hooks/useMediaAssets';
import { useBulkSelection } from '@/hooks/useBulkSelection';
import type { MediaRecord } from '../types';
import { startMediaDownload } from '../utils/download';
import MediaStatsCards from './MediaStatsCards';
import MediaFilterBar from './MediaFilterBar';
import MediaGallery from './MediaGallery';
import MediaDetailModal from './MediaDetailModal';
import BulkActionsBar from './BulkActionsBar';
import CleanupModal from './CleanupModal';

export default function MediaAssetsContent() {
  const [groupId, setGroupId] = useState<number>();
  const [keyId, setKeyId] = useState<number>();
  const [cleanupOpened, setCleanupOpened] = useState(false);
  const queryClient = useQueryClient();
  const groups = useQuery({
    queryKey: ['media-key-groups'],
    queryFn: ({ signal }) => withAdminClient(client => client.virtualKeyGroups.listAll({ signal })),
  });
  const keys = useQuery({
    queryKey: ['media-keys', groupId],
    queryFn: async ({ signal }) => {
      const rows = await withAdminClient(client => client.virtualKeys.listAll({ signal }, groupId));
      if (groupId !== undefined && rows.some(key => key.virtualKeyGroupId !== groupId)) {
        throw new Error('Virtual keys did not match the requested group.');
      }
      return rows;
    },
    retry: false,
    gcTime: 0,
    refetchOnWindowFocus: false,
  });
  // Never expose cached data from a previous scope during a failed or pending lookup.
  const available = keys.isSuccess && !keys.isFetching ? keys.data : [];
  const current = keyId === undefined ? available[0] : available.find(key => key.id === keyId);
  const refresh = () => {
    void queryClient.invalidateQueries({ queryKey: ['media-stats'] });
    void queryClient.invalidateQueries({ queryKey: ['media-assets'] });
  };

  return (
    <Stack gap="xl">
      <MediaStatsCards />
      <Group justify="space-between">
        <Group>
          <Select
            aria-label="Key group"
            placeholder={groups.isPending ? 'Loading groups...' : 'All Key Groups'}
            data={[
              { value: '', label: 'All Key Groups' },
              ...(groups.data ?? []).map(group => ({ value: String(group.id), label: group.groupName })),
            ]}
            value={groupId?.toString() ?? ''}
            onChange={value => {
              setCleanupOpened(false);
              setKeyId(undefined);
              setGroupId(value ? Number(value) : undefined);
            }}
            w={200}
            disabled={groups.isPending}
            clearable
          />
          <Select
            aria-label="Virtual key"
            placeholder={keys.isFetching ? 'Loading virtual keys...' : 'Select a virtual key'}
            data={available.map(key => ({
              value: String(key.id),
              label: `${key.keyName} (${(key.keyPrefix ?? `vk_${key.id}`).slice(0, 8)}...)`,
            }))}
            value={current?.id?.toString() ?? null}
            onChange={value => setKeyId(value ? Number(value) : undefined)}
            w={350}
            disabled={!available.length}
            allowDeselect={false}
          />
        </Group>
        <Group>
          <Button variant="light" leftSection={<IconRefresh size={16} />}
            loading={keys.isFetching}
            onClick={() => {
              refresh();
              if (!current || keys.isError) void keys.refetch();
              if (groups.isError) void groups.refetch();
            }}>
            Refresh
          </Button>
          <Button variant="light" color="orange" leftSection={<IconTrash size={16} />}
            disabled={!keys.isSuccess || keys.isFetching}
            onClick={() => setCleanupOpened(true)}>
            Cleanup Tools
          </Button>
        </Group>
      </Group>
      {groups.isError && <Alert color="red">Failed to load key groups. Refresh to try again.</Alert>}
      {keys.isError && <Alert color="red">Failed to load virtual keys. Refresh to try again.</Alert>}
      {keys.isSuccess && !keys.isFetching && !current && (
        <Text c="dimmed">Select an available virtual key to view media.</Text>
      )}
      {current?.id !== undefined && (
        <KeyMedia key={`${groupId}-${current.id}`} id={current.id} name={current.keyName} />
      )}
      <CleanupModal opened={cleanupOpened && keys.isSuccess && !keys.isFetching} onClose={() => setCleanupOpened(false)} onSuccess={refresh} />
    </Stack>
  );
}

function KeyMedia({ id, name }: { id: number; name: string }) {
  const assets = useMediaAssets(id);
  if (assets.error) return <Alert color="red">Failed to load media for {name}. Refresh to try again.</Alert>;
  return <MediaResults id={id} name={name} assets={assets} />;
}

function MediaResults({ id, name, assets }: { id: number; name: string; assets: ReturnType<typeof useMediaAssets> }) {
  const [selectedMedia, setSelectedMedia] = useState<MediaRecord | null>(null);
  const [targets, setTargets] = useState<MediaRecord[]>([]);
  const [deleting, setDeleting] = useState(false);
  const { media, providers, isLoading, filters, applyFilters, deleteMedia, restoreMedia } = assets;

  const {
    selectedKeys: selectedIds,
    selectedCount,
    toggleOne: toggleSelection,
    clearSelection: deselectAll,
    getSelectedItems: getSelectedMedia,
  } = useBulkSelection({
    items: isLoading ? [] : media,
    isSelectable: item => !item.deletedAt,
    getKey: (item) => item.id,
  });

  const confirmDelete = async () => {
    setDeleting(true);
    let deleted = 0;
    for (const target of targets) {
      if (await deleteMedia(target.id, targets.length === 1)) deleted++;
    }
    if (targets.length > 1) {
      if (deleted === targets.length) notify.success(`Deleted ${deleted} media items`);
      else notify.error(`Deleted ${deleted} of ${targets.length} media items. Check the remaining selection.`);
    }
    setDeleting(false);
    setTargets([]);
  };

  const handleBulkDownload = async () => {
    const selected = getSelectedMedia();
    let started = 0;
    for (const item of selected) {
      if (startMediaDownload(item)) {
        started++;
        await new Promise(resolve => setTimeout(resolve, 100));
      }
    }
    const summary = `Started ${started} of ${selected.length} downloads`;
    if (started === selected.length) notify.success(summary);
    else notify.warning(`${summary}. Some files have no download URL.`);
  };

  return (
    <>
      <MediaFilterBar filters={filters} onFiltersChange={applyFilters} providers={providers} />
      <BulkActionsBar
        selectedCount={selectedCount}
        onDeleteSelected={() => setTargets(getSelectedMedia())}
        onDownloadSelected={() => void handleBulkDownload()}
        onClearSelection={deselectAll}
      />
      <div>
        {!isLoading && <Text mb="md" c="dimmed">
          {media.length} media item{media.length !== 1 ? 's' : ''} found
        </Text>}
        <MediaGallery
          media={media}
          loading={isLoading}
          selectedIds={selectedIds}
          onSelectMedia={toggleSelection}
          onViewMedia={setSelectedMedia}
          onDeleteMedia={mediaId => setTargets(media.filter(item => item.id === mediaId))}
          onRestoreMedia={mediaId => void restoreMedia(mediaId)}
        />
      </div>
      <MediaDetailModal
        media={selectedMedia}
        opened={!!selectedMedia}
        onClose={() => setSelectedMedia(null)}
        onDelete={mediaId => setTargets(media.filter(item => item.id === mediaId))}
      />
      <Modal opened={targets.length > 0} onClose={() => { if (!deleting) setTargets([]); }}
        title="Delete media" withCloseButton={!deleting}>
        <Text>Delete {targets.length} selected {targets.length === 1 ? 'item' : 'items'} for {name} (key #{id})?
          With soft delete enabled, you can restore them during the recovery window.
          Otherwise deletion is permanent.</Text>
        <Group justify="flex-end" mt="md">
          <Button variant="default" disabled={deleting} onClick={() => setTargets([])}>Cancel</Button>
          <Button color="red" loading={deleting} onClick={() => void confirmDelete()}>Delete</Button>
        </Group>
      </Modal>
    </>
  );
}
