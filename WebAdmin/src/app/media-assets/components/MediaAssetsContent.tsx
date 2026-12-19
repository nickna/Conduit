'use client';

import { useState, useEffect } from 'react';
import { Stack, Group, Button, Select, Text } from '@mantine/core';
import { IconRefresh, IconTrash } from '@tabler/icons-react';
import { notify } from '@/lib/notifications';
import { modals } from '@mantine/modals';
import { withAdminClient } from '@/lib/client/adminClient';
import { useMediaAssets } from '../hooks/useMediaAssets';
import { useBulkSelection } from '@/hooks/useBulkSelection';
import { MediaRecord, VirtualKeyInfo } from '../types';
import MediaStatsCards from './MediaStatsCards';
import MediaFilterBar from './MediaFilterBar';
import MediaGallery from './MediaGallery';
import MediaDetailModal from './MediaDetailModal';
import BulkActionsBar from './BulkActionsBar';
import CleanupModal from './CleanupModal';

export default function MediaAssetsContent() {
  const [selectedVirtualKey, setSelectedVirtualKey] = useState<number | undefined>();
  const [selectedKeyGroup, setSelectedKeyGroup] = useState<number | undefined>();
  const [virtualKeys, setVirtualKeys] = useState<VirtualKeyInfo[]>([]);
  const [keyGroups, setKeyGroups] = useState<Array<{ id: number; name: string }>>([]);
  const [loadingVirtualKeys, setLoadingVirtualKeys] = useState(true);
  const [loadingKeyGroups, setLoadingKeyGroups] = useState(true);
  const [selectedMedia, setSelectedMedia] = useState<MediaRecord | null>(null);
  const [cleanupModalOpened, setCleanupModalOpened] = useState(false);

  const {
    media,
    isLoading,
    filters,
    applyFilters,
    deleteMedia,
    restoreMedia,
    refetch,
  } = useMediaAssets(selectedVirtualKey);

  const {
    selectedKeys: selectedIds,
    selectedCount,
    toggleOne: toggleSelection,
    clearSelection: deselectAll,
    getSelectedItems: getSelectedMedia,
  } = useBulkSelection({
    items: media,
    getKey: (item) => item.id,
  });

  // Fetch key groups
  useEffect(() => {
    const controller = new AbortController();
    const { signal } = controller;
    const fetchKeyGroups = async () => {
      try {
        setLoadingKeyGroups(true);
        const result = await withAdminClient(client =>
          client.virtualKeyGroups.listAll({ signal })
        );
        const groups = result.map((group) => ({
          id: group.id,
          name: group.groupName
        }));
        setKeyGroups(groups);
      } catch (error) {
        console.error('Failed to fetch key groups:', error);
        notify.error('Failed to load key groups');
      } finally {
        if (!signal.aborted) setLoadingKeyGroups(false);
      }
    };

    void fetchKeyGroups();
    return () => controller.abort();
  }, []);

  // Fetch virtual keys based on selected group
  useEffect(() => {
    const controller = new AbortController();
    const { signal } = controller;
    const fetchVirtualKeys = async () => {
      try {
        setLoadingVirtualKeys(true);
        const items = await withAdminClient(client => client.virtualKeys.listAll({ signal }, selectedKeyGroup));
          
        const virtualKeysData: VirtualKeyInfo[] = items.map(item => ({
          id: item.id ?? 0,
          name: item.keyName,
          key: item.keyPrefix ?? `vk_${item.id ?? 'unknown'}`
        }));
        
        setVirtualKeys(virtualKeysData);
        
        // Select first virtual key by default
        if (virtualKeysData.length > 0) {
          setSelectedVirtualKey(virtualKeysData[0].id);
        } else {
          setSelectedVirtualKey(undefined);
        }
      } catch (error) {
        console.error('Failed to fetch virtual keys:', error);
        notify.error('Failed to load virtual keys');
      } finally {
        if (!signal.aborted) setLoadingVirtualKeys(false);
      }
    };

    void fetchVirtualKeys();
    return () => controller.abort();
  }, [selectedKeyGroup]);

  const handleDeleteMedia = async (id: string) => {
    modals.openConfirmModal({
      title: 'Delete Media',
      children: (
        <Text size="sm">
          Delete this media? When soft delete is enabled, it can be restored during
          the configured recovery window; otherwise deletion is permanent.
        </Text>
      ),
      labels: { confirm: 'Delete', cancel: 'Cancel' },
      confirmProps: { color: 'red' },
      onConfirm: () => {
        void deleteMedia(id);
      },
    });
  };

  const handleBulkDelete = () => {
    const count = selectedCount;
    modals.openConfirmModal({
      title: 'Delete Multiple Items',
      children: (
        <Text size="sm">
          Delete {count} media items? Items can be restored during the configured
          recovery window when soft delete is enabled.
        </Text>
      ),
      labels: { confirm: 'Delete All', cancel: 'Cancel' },
      confirmProps: { color: 'red' },
      onConfirm: () => {
        void (async () => {
          const selectedMedia = getSelectedMedia();
          let successCount = 0;
          let failCount = 0;

          for (const media of selectedMedia) {
            const success = await deleteMedia(media.id, false);
            if (success) {
              successCount++;
            } else {
              failCount++;
            }
          }

          deselectAll();

          if (failCount === 0) {
            notify.success(`Deleted ${successCount} media items`);
          } else if (successCount === 0) {
            notify.error(`Failed to delete ${failCount} media items`);
          } else {
            notify.warning(`Deleted ${successCount} of ${count} items. ${failCount} failed.`, 'Partial Success');
          }
        })();
      },
    });
  };

  const handleBulkDownload = async () => {
    const selectedMedia = getSelectedMedia();
    
    for (const media of selectedMedia) {
      if (media.publicUrl) {
        const link = document.createElement('a');
        link.href = media.publicUrl;
        link.download = `${media.mediaType}-${media.id}`;
        document.body.appendChild(link);
        link.click();
        document.body.removeChild(link);
        
        // Small delay between downloads
        await new Promise(resolve => setTimeout(resolve, 100));
      }
    }
    
    notify.success(`Downloaded ${selectedCount} files`);
  };

  // Get unique providers from media
  const providers = Array.from(new Set(media.map(m => m.provider).filter(Boolean))) as string[];

  return (
    <Stack gap="xl">
      <MediaStatsCards />

      <Group justify="space-between">
        <Group>
          <Select
            placeholder={loadingKeyGroups ? "Loading groups..." : "All Key Groups"}
            data={[
              { value: '', label: 'All Key Groups' },
              ...keyGroups.map(group => ({
                value: group.id.toString(),
                label: group.name,
              }))
            ]}
            value={selectedKeyGroup?.toString() ?? ''}
            onChange={(value) => setSelectedKeyGroup(value ? parseInt(value) : undefined)}
            w={200}
            disabled={loadingKeyGroups}
            clearable
          />
          <Select
            placeholder={loadingVirtualKeys ? "Loading virtual keys..." : "Select a virtual key"}
            data={virtualKeys.map(vk => ({
              value: vk.id.toString(),
              label: `${vk.name} (${vk.key.substring(0, 8)}...)`,
            }))}
            value={selectedVirtualKey?.toString()}
            onChange={(value) => setSelectedVirtualKey(value ? parseInt(value) : undefined)}
            w={350}
            disabled={loadingVirtualKeys || virtualKeys.length === 0}
            nothingFoundMessage="No virtual keys found"
          />
        </Group>

        <Group>
          <Button
            variant="light"
            leftSection={<IconRefresh size={16} />}
            onClick={() => void refetch()}
            loading={isLoading}
          >
            Refresh
          </Button>
          <Button
            variant="light"
            color="orange"
            leftSection={<IconTrash size={16} />}
            onClick={() => setCleanupModalOpened(true)}
          >
            Cleanup Tools
          </Button>
        </Group>
      </Group>

      <MediaFilterBar
        filters={filters}
        onFiltersChange={applyFilters}
        providers={providers}
        virtualKeyId={selectedVirtualKey}
      />

      <BulkActionsBar
        selectedCount={selectedCount}
        onDeleteSelected={() => void handleBulkDelete()}
        onDownloadSelected={() => void handleBulkDownload()}
        onClearSelection={deselectAll}
      />

      <div>
        <Group justify="space-between" mb="md">
          <Text c="dimmed">
            {media.length} media item{media.length !== 1 ? 's' : ''} found
          </Text>
        </Group>

        <MediaGallery
          media={media}
          loading={isLoading}
          selectedIds={selectedIds}
          onSelectMedia={toggleSelection}
          onViewMedia={setSelectedMedia}
          onDeleteMedia={(id) => void handleDeleteMedia(id)}
          onRestoreMedia={(id) => void restoreMedia(id)}
        />
      </div>

      <MediaDetailModal
        media={selectedMedia}
        opened={!!selectedMedia}
        onClose={() => setSelectedMedia(null)}
        onDelete={(id) => void handleDeleteMedia(id)}
      />

      <CleanupModal
        opened={cleanupModalOpened}
        onClose={() => setCleanupModalOpened(false)}
        onSuccess={() => void refetch()}
      />
    </Stack>
  );
}
