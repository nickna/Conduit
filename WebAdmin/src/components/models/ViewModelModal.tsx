'use client';

import { useQuery } from '@tanstack/react-query';
import { Modal, Stack, Group, Text, Badge, Divider, Loader, ScrollArea } from '@mantine/core';
import { CodeHighlight } from '@mantine/code-highlight';
import type { ModelDto } from '@/lib/admin-api';
import { withAdminClient } from '@/lib/client/adminClient';
import { getModelPrimaryType, getModelTypeBadgeColor } from '@/utils/modelHelpers';
import { useModelSeriesById } from '@/hooks/useModelSeries';
import { ParameterPreview } from '@/components/parameters/ParameterPreview';


interface ViewModelModalProps {
  isOpen: boolean;
  model: ModelDto;
  onClose: () => void;
}

export function ViewModelModal({ isOpen, model, onClose }: ViewModelModalProps) {
  const { seriesName, seriesParameters } = useModelSeriesById(model.modelSeriesId);
  const { data: providerMappings = [], isLoading: loadingProviders, error } = useQuery({
    queryKey: ['model-mappings', 'model', model.id],
    enabled: isOpen && !!model.id,
    queryFn: ({ signal }) => {
      if (!model.id) throw new Error('Missing model ID');
      const id = model.id;
      return withAdminClient(client => client.models.getProviderMappings(id, { signal }));
    },
  });
  const capabilitiesName = [
    model.supportsChat && 'Chat', model.supportsImageInput && 'Image Input',
    model.supportsVideoInput && 'Video Input', model.supportsAudioInput && 'Audio Input',
    model.supportsFileInput && 'File Input', model.supportsImageGeneration && 'Image Gen',
    model.supportsVideoGeneration && 'Video Gen', model.supportsEmbeddings && 'Embeddings',
    model.supportsFunctionCalling && 'Functions',
  ].filter(Boolean).join(', ') || 'Standard';

  return (
    <Modal
      opened={isOpen}
      onClose={onClose}
      title={model.name ?? 'Unnamed Model'}
      size="lg"
    >
      <Stack>
        <Group justify="space-between">
          <Text fw={500}>Model Name:</Text>
          <Text>{model.name ?? '-'}</Text>
        </Group>

        <Group justify="space-between">
          <Text fw={500}>Type:</Text>
          <Badge color={getModelTypeBadgeColor(getModelPrimaryType(model))} variant="light">
            {getModelPrimaryType(model)}
          </Badge>
        </Group>

        <Group justify="space-between">
          <Text fw={500}>Status:</Text>
          <Badge color={model.isActive ? 'green' : 'gray'} variant="light">
            {model.isActive ? 'Active' : 'Inactive'}
          </Badge>
        </Group>

        <Divider />

        <Group justify="space-between">
          <Text fw={500}>Series:</Text>
          <Text>{seriesName ?? (model.modelSeriesId ? `Loading...` : '-')}</Text>
        </Group>

        <Group justify="space-between">
          <Text fw={500}>Capabilities:</Text>
          <Text>{capabilitiesName}</Text>
        </Group>

        <Divider />

        <div>
          <Text fw={500} mb="xs">Configured provider mappings</Text>
          {(() => {
            if (loadingProviders) {
              return (
                <Group>
                  <Loader size="sm" />
                  <Text size="sm" c="dimmed">Loading provider information...</Text>
                </Group>
              );
            }
            
            if (error) return <Text c="red">Unable to load provider mappings.</Text>;
            if (providerMappings.length > 0) {
              return (
                <Group gap="xs">
                  {providerMappings.map((mapping) => {
                    const providerDisabled = mapping.provider?.isEnabled === false;
                    const active = mapping.isEnabled && !providerDisabled;
                    const status = mapping.isEnabled ? 'Enabled' : 'Disabled';
                    return (
                      <Badge
                        key={mapping.id}
                        color={active ? 'blue' : 'gray'}
                        variant="light"
                        title={active ? 'Active mapping' : 'Inactive mapping'}
                      >
                        {mapping.provider?.displayName ?? 'Provider'} #{mapping.providerId} · {mapping.modelAlias} · {providerDisabled ? 'Provider disabled' : status}
                      </Badge>
                    );
                  })}
                </Group>
              );
            }
            
            return <Text size="sm" c="dimmed">No provider mappings found</Text>;
          })()}
        </div>

        {(() => {
          // Use model parameters if available, otherwise fall back to series parameters
          const parametersToShow = model.modelParameters ?? seriesParameters;
          
          if (parametersToShow) {
            const parametersJson = typeof parametersToShow === 'string'
              ? parametersToShow
              : JSON.stringify(parametersToShow, null, 2);
            return (
              <>
                <Divider />
                <Stack gap="xs">
                  <Text fw={500}>UI Parameters:</Text>
                  {model.modelParameters && (
                    <Text size="xs" c="dimmed">
                      Using model-specific parameters
                    </Text>
                  )}
                  {!model.modelParameters && seriesParameters && (
                    <Text size="xs" c="dimmed">
                      Using series default parameters
                    </Text>
                  )}
                  <ParameterPreview 
                    parametersJson={parametersJson}
                    context="chat"
                    label="Preview UI Components"
                    maxHeight={300}
                  />
                  <ScrollArea h={200}>
                    <CodeHighlight
                      code={parametersJson}
                      language="json"
                      withCopyButton={false}
                    />
                  </ScrollArea>
                </Stack>
              </>
            );
          }
          return null;
        })()}

        <Divider />

        <Group justify="space-between">
          <Text fw={500} size="sm" c="dimmed">Created:</Text>
          <Text size="sm" c="dimmed">
            {model.createdAt ? new Date(model.createdAt).toLocaleString() : '-'}
          </Text>
        </Group>

        <Group justify="space-between">
          <Text fw={500} size="sm" c="dimmed">Updated:</Text>
          <Text size="sm" c="dimmed">
            {model.updatedAt ? new Date(model.updatedAt).toLocaleString() : '-'}
          </Text>
        </Group>
      </Stack>
    </Modal>
  );
}
