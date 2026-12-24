'use client';

import { isChatPriceType } from '@/app/model-costs/utils/batchTokenRate';
import { BatchPricePreview } from '@/components/models/BatchPricePreview';
import {
  Modal,
  Stack,
  Group,
  Text,
  Badge,
  Divider,
  Card,
  Code,
  SimpleGrid,
  ThemeIcon,
} from '@mantine/core';
import {
  IconMessageCircle,
  IconPhoto,
  IconVideo,
  IconMicrophone,
  IconVectorBezier,
  IconCurrencyDollar,
} from '@tabler/icons-react';
import { ModelCost } from '../types/modelCost';
import { ModelType, PricingModel } from '@/lib/admin-api';
import { formatters } from '@/lib/utils/formatters';
import { PriceSummary } from './PriceSummary';
import { useEnrichedModelCosts } from '../hooks/useEnrichedModelCosts';

interface ViewModelCostModalProps {
  isOpen: boolean;
  title?: string;
  modelCost: ModelCost;
  onClose: () => void;
}

const MODEL_TYPE_CONFIG: Record<ModelType, { label: string; icon: React.ReactNode; color: string }> = {
  [ModelType.Chat]: {
    label: 'Chat / Completion',
    icon: <IconMessageCircle size={18} />,
    color: 'blue'
  },
  [ModelType.Embedding]: {
    label: 'Embedding',
    icon: <IconVectorBezier size={18} />,
    color: 'violet'
  },
  [ModelType.Image]: {
    label: 'Image Generation',
    icon: <IconPhoto size={18} />,
    color: 'pink'
  },
  [ModelType.Audio]: {
    label: 'Audio (Speech/Transcription)',
    icon: <IconMicrophone size={18} />,
    color: 'cyan'
  },
  [ModelType.Video]: {
    label: 'Video Generation',
    icon: <IconVideo size={18} />,
    color: 'grape'
  },
};

export function ViewModelCostModal({ isOpen, modelCost, onClose, title = 'Model Pricing Details' }: ViewModelCostModalProps) {
  // Enrich the single model cost with provider information
  const { enrichedCosts } = useEnrichedModelCosts([modelCost]);
  const enrichedCost = enrichedCosts[0] ?? modelCost;

  const typeConfig = MODEL_TYPE_CONFIG[modelCost.modelType] ?? {
    label: modelCost.modelType,
    icon: <IconCurrencyDollar size={18} />,
    color: 'gray'
  };

  return (
    <Modal
      opened={isOpen}
      onClose={onClose}
      title={title}
      size="lg"
    >
      <Stack gap="md">
        {/* Header Card */}
        <Card withBorder>
          <Stack gap="sm">
            <Group justify="space-between" align="flex-start">
              <Stack gap={4}>
                <Text fw={600} size="lg">{modelCost.costName}</Text>
                <Group gap="xs">
                  <ThemeIcon size="sm" variant="light" color={typeConfig.color}>
                    {typeConfig.icon}
                  </ThemeIcon>
                  <Badge variant="outline" color={typeConfig.color}>
                    {typeConfig.label}
                  </Badge>
                </Group>
              </Stack>
              <Badge
                color={modelCost.isActive ? 'green' : 'gray'}
                variant="light"
                size="lg"
              >
                {modelCost.isActive ? 'Active' : 'Inactive'}
              </Badge>
            </Group>

            {modelCost.associatedModelAliases && modelCost.associatedModelAliases.length > 0 && (
              <>
                <Divider />
                <Stack gap={4}>
                  <Text size="xs" c="dimmed">Associated Models</Text>
                  <Group gap={4}>
                    {modelCost.associatedModelAliases.map((alias, index) => (
                      <Code key={index}>{alias}</Code>
                    ))}
                  </Group>
                </Stack>
              </>
            )}

            {'providers' in enrichedCost && enrichedCost.providers.length > 0 && (
              <>
                <Divider />
                <Stack gap={4}>
                  <Text size="xs" c="dimmed">Providers</Text>
                  <Group gap={8}>
                    {enrichedCost.providers.map((provider) => (
                      <Badge key={provider.providerId} variant="light" size="sm">
                        {provider.providerName}
                      </Badge>
                    ))}
                  </Group>
                </Stack>
              </>
            )}
          </Stack>
        </Card>

        <Divider label="Pricing" labelPosition="center" />
        <PriceSummary price={modelCost} />

        {/* Batch Processing */}
        {modelCost.supportsBatchProcessing && (
          <>
            <Divider label="Batch Processing" labelPosition="center" />
            <Card withBorder>
              {isChatPriceType(modelCost.modelType) && modelCost.pricingModel === PricingModel.Standard ? (
              <BatchPricePreview associationIds={modelCost.modelProviderTypeAssociationIds}
                input={modelCost.inputCostPerMillionTokens} output={modelCost.outputCostPerMillionTokens}
                reasoning={modelCost.reasoningCostPerMillionTokens} cached={modelCost.cachedInputCostPerMillionTokens}
                write={modelCost.cachedInputWriteCostPerMillionTokens} override={modelCost.batchProcessingMultiplier} />
              ) : <Text size="sm">Native batches require standard chat pricing.</Text>}
            </Card>
          </>
        )}

        {/* Metadata */}
        <Divider label="Details" labelPosition="center" />
        <Card withBorder>
          <SimpleGrid cols={2} spacing="xs">
            <Stack gap={2}>
              <Text size="xs" c="dimmed">Priority</Text>
              <Text size="sm" fw={500}>{modelCost.priority}</Text>
            </Stack>
            <Stack gap={2}>
              <Text size="xs" c="dimmed">Last Updated</Text>
              <Text size="sm">{formatters.date(modelCost.updatedAt)}</Text>
            </Stack>
            {modelCost.effectiveDate && (
              <Stack gap={2}>
                <Text size="xs" c="dimmed">Effective Date</Text>
                <Text size="sm">{formatters.date(modelCost.effectiveDate)}</Text>
              </Stack>
            )}
            {modelCost.expiryDate && (
              <Stack gap={2}>
                <Text size="xs" c="dimmed">Expiry Date</Text>
                <Text size="sm">{formatters.date(modelCost.expiryDate)}</Text>
              </Stack>
            )}
          </SimpleGrid>
        </Card>

        {modelCost.description && (
          <Card withBorder>
            <Stack gap="xs">
              <Text size="xs" c="dimmed">Description</Text>
              <Text size="sm">{modelCost.description}</Text>
            </Stack>
          </Card>
        )}
      </Stack>
    </Modal>
  );
}
