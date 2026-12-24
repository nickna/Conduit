'use client';

import { useState, useEffect, use } from 'react';
import { useRouter } from 'next/navigation';
import { 
  Container, 
  Title, 
  Paper, 
  TextInput, 
  Select, 
  NumberInput, 
  Switch, 
  Button, 
  Group, 
  Stack, 
  LoadingOverlay, 
  Alert, 
  Badge,
  Text,
  Card,
  Divider
} from '@mantine/core';
import { IconAlertCircle, IconRobot, IconBolt, IconStar } from '@tabler/icons-react';
import { notify } from '@/lib/notifications';
import { withAdminClient } from '@/lib/client/adminClient';
import { formatScore, formatTokenLimit } from '@/utils/modelHelpers';
import type { 
  ModelProviderMappingDto, 
  ConduitAdminClient,
  ModelProviderAvailabilityDto,
} from '@/lib/admin-api';

import { findMappingAssociation, mappingChanges } from '../mappingEdit';
import { parseJsonObject } from '@/lib/utils/jsonMergePatch';
import { ProviderOptionsInput, supportsProviderOptions, validateProviderOptions } from '@/components/modelmappings/ProviderOptionsInput';
import { createMappingFormValidation } from '@/components/modelmappings/mappingFormValidation';
import { useUpdateModelMapping } from '@/hooks/useModelMappingsApi';

interface AssociationDetails extends ModelProviderAvailabilityDto {
  modelId: number;
  modelName: string;
}

export default function EditModelMappingPage({ params }: { params: Promise<{ id: string }> }) {
  const router = useRouter();
  const resolvedParams = use(params);
  const mappingId = parseInt(resolvedParams.id, 10);
  const isValidId = !isNaN(mappingId);
  
  // Form state
  const [modelAlias, setModelAlias] = useState<string>('');
  const [providerId, setProviderId] = useState<string>('');
  const [providerOptions, setProviderOptions] = useState('');
  const [optionsError, setOptionsError] = useState<string | null>(null);
  const [priority, setPriority] = useState<number>(100);
  const [weight, setWeight] = useState<number>(1);
  const [isEnabled, setIsEnabled] = useState<boolean>(true);
  
  // Data state
  const [currentMapping, setCurrentMapping] = useState<ModelProviderMappingDto | null>(null);
  const [associationDetails, setAssociationDetails] = useState<AssociationDetails | null>(null);
  const [existingMappings, setExistingMappings] = useState<ModelProviderMappingDto[]>([]);
  
  // UI state
  const [isLoading, setIsLoading] = useState<boolean>(true);
  const updateMapping = useUpdateModelMapping();
  const [error, setError] = useState<string>('');
  const [modelAliasError, setModelAliasError] = useState<string>('');
  const showOptions = supportsProviderOptions(associationDetails ?? undefined, Number(providerId));

  useEffect(() => {
    if (!isValidId) return;
    const controller = new AbortController();
    const { signal } = controller;
    const fetchData = async () => {
      try {
        setIsLoading(true);
        setError('');

        // Fetch the current mapping
        const mappingData = await withAdminClient((client: ConduitAdminClient) =>
          client.modelMappings.getById(mappingId, { signal })
        );
        setCurrentMapping(mappingData);

        // Fetch all mappings for validation
        const mappingsData = await withAdminClient((client: ConduitAdminClient) =>
          client.modelMappings.list({ signal })
        );
        setExistingMappings(mappingsData);

        const foundAssociation = await withAdminClient(client =>
          findMappingAssociation(client, mappingData.modelProviderTypeAssociationId, signal)
        );
        if (!foundAssociation) {
          setError('Could not find the ModelProviderTypeAssociation for this mapping. The association may have been deleted.');
        } else {
          setAssociationDetails(foundAssociation);
        }

        // Set form values
        setModelAlias(mappingData.modelAlias);
        setProviderId(mappingData.providerId.toString());
        setProviderOptions(mappingData.providerOptions ? JSON.stringify(mappingData.providerOptions, null, 2) : '');
        setPriority(mappingData.priority ?? 100);
        setWeight(mappingData.weight ?? 1);
        setIsEnabled(mappingData.isEnabled);

      } catch (err) {
        if (signal.aborted) return;
        console.error('Error fetching data:', err);
        setError('Failed to load model mapping data');
      } finally {
        if (!signal.aborted) setIsLoading(false);
      }
    };
    void fetchData();
    return () => controller.abort();
  }, [isValidId, mappingId]);

  const validateModelAlias = (value: string): boolean => {
    const message = createMappingFormValidation(existingMappings, mappingId).modelAlias(value, { providerId });
    setModelAliasError(message ?? '');
    return message === null;
  };

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    
    if (!validateModelAlias(modelAlias)) return;
    
    if (!providerId) {
      notify.error('Please select a provider');
      return;
    }

    if (!currentMapping) {
      notify.error('The current model mapping is unavailable');
      return;
    }

    // Keep a disable-only PATCH possible for old mappings with reserved options.
    const originalOptions = currentMapping.providerOptions ? JSON.stringify(currentMapping.providerOptions, null, 2) : '';
    const optionsChanged = showOptions && providerOptions !== originalOptions;
    if (optionsChanged) {
      const message = validateProviderOptions(providerOptions);
      setOptionsError(message);
      if (message) return;
    }
    
    // Validate that the selected provider is valid for this association
    if (associationDetails) {
      const validProvider = associationDetails.availableProviders.find(
        p => p.providerId.toString() === providerId
      );
      
      if (!validProvider) {
        notify.error('The selected provider is not valid for this model association');
        return;
      }
    }
    
    const data = mappingChanges(currentMapping, {
      modelAlias, providerId: Number(providerId), priority, weight, isEnabled,
      providerOptions: optionsChanged ? parseJsonObject(providerOptions) : undefined,
    });
    if (Object.keys(data).length === 0) {
      router.push('/model-mappings');
      return;
    }
    updateMapping.mutate({ id: mappingId, data }, { onSuccess: () => router.push('/model-mappings') });
  };

  // Handle invalid ID case
  if (!isValidId) {
    return (
      <Container size="md" py="xl">
        <Alert icon={<IconAlertCircle size={16} />} color="red">
          Invalid model mapping ID
        </Alert>
      </Container>
    );
  }

  return (
    <Container size="md" py="xl">
      <Title order={2} mb="lg">Edit Model Mapping</Title>
      
      {error && (
        <Alert icon={<IconAlertCircle size={16} />} color="red" mb="lg">
          {error}
        </Alert>
      )}

      <Paper shadow="xs" p="md" pos="relative">
        <LoadingOverlay visible={isLoading} />
        
        {associationDetails && (
          <Card mb="lg" withBorder>
            <Stack gap="sm">
              <Group justify="space-between">
                <Text fw={600}>Model Configuration</Text>
                <Badge variant="filled">{associationDetails.modelName}</Badge>
              </Group>
              
              <Divider />
              
              <Group justify="space-between">
                <Text size="sm" c="dimmed">Provider Model ID:</Text>
                <Text size="sm" fw={500}>{associationDetails.identifier}</Text>
              </Group>
              
              {associationDetails.provider && (
                <Group justify="space-between">
                  <Text size="sm" c="dimmed">Provider Type:</Text>
                  <Badge variant="outline">{associationDetails.provider}</Badge>
                </Group>
              )}
              
              {associationDetails.providerVariation && (
                <Group justify="space-between">
                  <Text size="sm" c="dimmed">Variation:</Text>
                  <Badge variant="outline">{associationDetails.providerVariation}</Badge>
                </Group>
              )}
              
              <Group gap="xs" mt="xs">
                {associationDetails.maxInputTokens && (
                  <Badge
                    leftSection={<IconRobot size={12} />}
                    variant="light"
                    size="sm"
                  >
                    Input: {formatTokenLimit(associationDetails.maxInputTokens)}
                  </Badge>
                )}
                {associationDetails.maxOutputTokens && (
                  <Badge
                    leftSection={<IconRobot size={12} />}
                    variant="light"
                    size="sm"
                  >
                    Output: {formatTokenLimit(associationDetails.maxOutputTokens)}
                  </Badge>
                )}
                {associationDetails.speedScore && (
                  <Badge
                    leftSection={<IconBolt size={12} />}
                    variant="light"
                    color="green"
                    size="sm"
                  >
                    {formatScore(associationDetails.speedScore, 'speed')}
                  </Badge>
                )}
                {associationDetails.qualityScore && (
                  <Badge
                    leftSection={<IconStar size={12} />}
                    variant="light"
                    color={associationDetails.qualityScore >= 0.9 ? 'blue' : 'orange'}
                    size="sm"
                  >
                    {formatScore(associationDetails.qualityScore, 'quality')}
                  </Badge>
                )}
              </Group>
            </Stack>
          </Card>
        )}
        
        <form onSubmit={handleSubmit}>
          <Stack>
            <TextInput
              label="Model Alias"
              description="The alias used by clients to request this model"
              placeholder="e.g., gpt-4, claude-3"
              value={modelAlias}
              onChange={(e) => {
                setModelAlias(e.currentTarget.value);
                validateModelAlias(e.currentTarget.value);
              }}
              error={modelAliasError}
              required
            />

            <Select
              label="Provider"
              placeholder="Select a provider"
              description={associationDetails ? "Only providers that support this model configuration are shown" : "Loading available providers..."}
              value={providerId}
              onChange={(value) => setProviderId(value ?? '')}
              data={
                associationDetails?.availableProviders.map(p => ({
                  value: p.providerId.toString(),
                  label: `${p.providerName} (${p.providerType})`
                })) ?? []
              }
              disabled={!associationDetails}
              required
            />

            {showOptions && (
              <ProviderOptionsInput
                value={providerOptions}
                onChange={value => { setProviderOptions(value); setOptionsError(null); }}
                error={optionsError}
              />
            )}

            <NumberInput
              label="Priority"
              description="Lower values have higher priority (0-1000)"
              min={0}
              max={1000}
              value={priority}
              allowDecimal={false}
              onChange={val => setPriority(val === '' ? 100 : Number(val))}
            />

            <NumberInput
              label="Balanced score weight"
              description="Multiplier applied after cost, speed, and quality scoring (0.1–2.0)"
              min={0.1}
              max={2}
              step={0.1}
              decimalScale={2}
              value={weight}
              onChange={(val) => setWeight(Number(val) || 1)}
            />

            <Switch
              label="Enabled"
              checked={isEnabled}
              onChange={(e) => setIsEnabled(e.currentTarget.checked)}
            />

            <Group justify="flex-end" mt="md">
              <Button variant="subtle" onClick={() => router.push('/model-mappings')}>
                Cancel
              </Button>
              <Button type="submit" loading={updateMapping.isPending} disabled={!associationDetails}>
                Save Changes
              </Button>
            </Group>
          </Stack>
        </form>
      </Paper>
    </Container>
  );
}
