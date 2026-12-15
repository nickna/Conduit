'use client';

import { useState } from 'react';
import {
  Alert, Button, Checkbox, Group, Loader, Modal, Radio, SimpleGrid, Stack, Text,
} from '@mantine/core';
import { IconDatabaseImport } from '@tabler/icons-react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';

import type { components } from '@/generated/admin-api';
import { withAdminClient } from '@/lib/client/adminClient';
import { notify } from '@/lib/notifications';
import { CatalogReview } from './CatalogReview';

type CatalogProps = {
  initialMode: 'all' | 'pricing';
  onApplied?: () => void;
};

export function CatalogUpdateButton(props: CatalogProps) {
  const [opened, setOpened] = useState(false);

  return (
    <>
      <Button variant="light" leftSection={<IconDatabaseImport size={16} />} onClick={() => setOpened(true)}>
        {props.initialMode === 'all' ? 'Check for catalog updates' : 'Check for pricing updates'}
      </Button>
      {opened && <CatalogModal {...props} onClose={() => setOpened(false)} />}
    </>
  );
}

function CatalogModal({ initialMode, onApplied, onClose }: CatalogProps & { onClose: () => void }) {
  const queryClient = useQueryClient();
  const [mode, setMode] = useState<string>(initialMode);
  const [selected, setSelected] = useState<string[]>();
  // Only mount this query after an explicit request. Never poll or fetch on window focus.
  const manifest = useQuery({
    queryKey: ['catalog-manifest'],
    queryFn: ({ signal }) => withAdminClient(client => client.models.getCatalogManifest({ signal })),
    staleTime: Infinity,
    gcTime: 0,
    retry: false,
  });
  const providers = manifest.data?.providers ?? [];
  const allIds = providers.map(provider => provider.id);
  const providerIds = selected ?? allIds;

  const preview = useMutation({
    mutationFn: (request: components['schemas']['CatalogPreviewRequest']) =>
      withAdminClient(client => client.models.previewCatalog(request)),
    retry: false,
  });
  const apply = useMutation({
    mutationFn: (request: components['schemas']['CatalogApplyRequest']) =>
      withAdminClient(client => client.models.applyCatalog(request)),
    retry: false,
    onError: () => preview.reset(),
    onSuccess: result => {
      notify.success(
        `Models created ${result.modelsCreated}, updated ${result.modelsUpdated}. ` +
        `Prices created ${result.pricesCreated}, updated ${result.pricesUpdated}. Skipped ${result.skipped}.`,
        'Catalog changes applied',
      );
      for (const key of ['models', 'model-costs', 'model-mappings']) {
        void queryClient.invalidateQueries({ queryKey: [key] });
      }
      onApplied?.();
      onClose();
    },
  });
  const busy = preview.isPending || apply.isPending;
  const error = manifest.error ?? preview.error ?? apply.error;
  const review = preview.data;

  return (
    <Modal
      opened
      onClose={() => { if (!apply.isPending) onClose(); }}
      withCloseButton={!apply.isPending}
      size={review ? '72rem' : 'lg'}
      title={review ? 'Review catalog changes' : 'Conduit model catalog'}
    >
      <Stack gap="md">
        {error && (
          <Alert color="red" title={apply.error ? 'Check the latest preview before trying again' : 'Could not load the catalog'}>
            {error.message}
            {manifest.error && (
              <Button mt="sm" display="block" size="xs" onClick={() => void manifest.refetch()}>Retry</Button>
            )}
          </Alert>
        )}
        {manifest.isPending && <Group><Loader size="sm" /><Text size="sm">Checking oss.conduit.im…</Text></Group>}
        {manifest.data && !review && (
          <>
            <Text size="sm" c="dimmed">
              Catalog {manifest.data.catalogVersion} from oss.conduit.im, published{' '}
              {new Date(manifest.data.publishedAt).toLocaleDateString()}. Review changes before applying them.
            </Text>
            <Radio.Group label="What to import" value={mode} onChange={setMode}>
              <Stack gap="xs" mt="xs">
                <Radio disabled={busy} value="all" label="Models and pricing" />
                <Radio disabled={busy} value="models" label="Models only" />
                <Radio disabled={busy} value="pricing" label="Pricing for existing models only" />
              </Stack>
            </Radio.Group>
            <Group justify="space-between">
              <Text size="sm" fw={500}>Providers</Text>
              <Button
                variant="subtle" size="compact-xs" disabled={busy}
                onClick={() => setSelected(providerIds.length === allIds.length ? [] : allIds)}
              >
                {providerIds.length === allIds.length ? 'Clear selection' : 'Select all'}
              </Button>
            </Group>
            <Checkbox.Group value={providerIds} onChange={setSelected}>
              <SimpleGrid cols={{ base: 1, xs: 2 }}>
                {providers.map(provider => (
                  <Checkbox
                    disabled={busy} key={provider.id} value={provider.id}
                    label={`${provider.name} (${provider.modelCount})`}
                  />
                ))}
              </SimpleGrid>
            </Checkbox.Group>
            <Group justify="flex-end" mt="xs">
              <Button variant="default" onClick={onClose}>Cancel</Button>
              <Button
                loading={preview.isPending}
                disabled={!providerIds.length}
                onClick={() => {
                  apply.reset();
                  preview.mutate({ mode, providers: providerIds });
                }}
              >
                Preview changes
              </Button>
            </Group>
          </>
        )}
        {review && (
          <CatalogReview
            preview={review}
            mode={mode}
            applying={apply.isPending}
            onBack={() => preview.reset()}
            onApply={selections => apply.mutate({ providers: providerIds, mode, token: review.token, selections })}
          />
        )}
      </Stack>
    </Modal>
  );
}
