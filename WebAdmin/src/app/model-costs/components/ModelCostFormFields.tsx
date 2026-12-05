'use client';

import { Group, NumberInput, Select, Stack, Switch, Tabs, Textarea, TextInput } from '@mantine/core';
import type { UseFormReturnType } from '@mantine/form';
import { IconCurrencyDollar, IconHeadphones, IconSettings } from '@tabler/icons-react';
import { ModelType, ModelTypeUtils, PricingModel } from '@/lib/admin-api';
import type { ModelCostFormValues } from '../utils/modelCostForm';
import { ModelMappingSelector } from './ModelMappingSelector';
import { BatchPricePreview } from '@/components/models/BatchPricePreview';
import { PricingModelSelector } from './PricingModelSelector';

interface ModelCostFormFieldsProps {
  form: UseFormReturnType<ModelCostFormValues>;
}

export function ModelCostFormFields({ form }: ModelCostFormFieldsProps) {
  const showStandardFields = form.values.pricingModel === PricingModel.Standard;

  return (
    <Stack gap="md">
      <TextInput label="Cost Name" placeholder="e.g., GPT-4 Turbo Standard Pricing" required {...form.getInputProps('costName')} />
      <ModelMappingSelector
        value={form.values.modelProviderTypeAssociationIds}
        onChange={ids => form.setFieldValue('modelProviderTypeAssociationIds', ids)}
        error={form.errors.modelProviderTypeAssociationIds as string}
        required
      />
      <Select label="Model Type" data={ModelTypeUtils.getSelectOptions()} {...form.getInputProps('modelType')}
        onChange={(value: string | null) => {
          if (value && ModelTypeUtils.isValidModelType(value)) {
            form.setFieldValue('modelType', value);
            if (value !== ModelType.Chat) form.setFieldValue('supportsBatchProcessing', false);
          }
        }} />
      <PricingModelSelector
        pricingModel={form.values.pricingModel}
        pricingConfiguration={form.values.pricingConfiguration}
        onPricingModelChange={model => {
          form.setFieldValue('pricingModel', model);
          if (model !== PricingModel.Standard) form.setFieldValue('supportsBatchProcessing', false);
        }}
        onConfigurationChange={configuration => form.setFieldValue('pricingConfiguration', configuration)}
      />

      {showStandardFields && (
        <Tabs defaultValue="tokens">
          <Tabs.List>
            <Tabs.Tab value="tokens" leftSection={<IconCurrencyDollar size={16} />}>Token Costs</Tabs.Tab>
            <Tabs.Tab value="audio" leftSection={<IconHeadphones size={16} />}>Audio Costs</Tabs.Tab>
            <Tabs.Tab value="advanced" leftSection={<IconSettings size={16} />}>Advanced</Tabs.Tab>
          </Tabs.List>

          <Tabs.Panel value="tokens" pt="md">
            <Stack gap="md">
              <Group grow>
                <NumberInput label="Input Cost" description="Per million tokens (USD)" min={0} decimalScale={10} leftSection={<IconCurrencyDollar size={16} />} {...form.getInputProps('inputCostPerMillion')} />
                <NumberInput label="Output Cost" description="Per million tokens (USD)" min={0} decimalScale={10} leftSection={<IconCurrencyDollar size={16} />} {...form.getInputProps('outputCostPerMillion')} />
              </Group>
              <Group grow>
                <NumberInput label="Cached Input Cost" description="Per million tokens (USD)" min={0} decimalScale={10} leftSection={<IconCurrencyDollar size={16} />} {...form.getInputProps('cachedInputCostPerMillion')} />
                <NumberInput label="Cache Write Cost" description="Per million tokens (USD)" min={0} decimalScale={10} leftSection={<IconCurrencyDollar size={16} />} {...form.getInputProps('cachedInputWriteCostPerMillion')} />
              </Group>
              <NumberInput label="Reasoning Cost" description="Per million reasoning tokens (USD). Leave empty to use the output rate." min={0} decimalScale={10} {...form.getInputProps('reasoningCostPerMillion')} />
              <NumberInput label="Embedding Cost" description="Per million tokens (USD)" min={0} decimalScale={6} leftSection={<IconCurrencyDollar size={16} />} {...form.getInputProps('embeddingCostPerMillion')} />
            </Stack>
          </Tabs.Panel>

          <Tabs.Panel value="audio" pt="md">
            <Group grow>
              <NumberInput label="Audio Cost" description="Per minute (USD)" min={0} decimalScale={6} leftSection={<IconCurrencyDollar size={16} />} {...form.getInputProps('audioCostPerMinute')} />
              <NumberInput label="Audio Character Cost" description="Per 1,000 characters (USD)" min={0} decimalScale={6} leftSection={<IconCurrencyDollar size={16} />} {...form.getInputProps('audioCostPerKCharacters')} />
            </Group>
          </Tabs.Panel>

          <Tabs.Panel value="advanced" pt="md">
            <Stack gap="md">
              <Switch label="Supports Batch Processing" description="Eligible for native chat batches on supported provider instances." disabled={form.values.modelType !== ModelType.Chat} {...form.getInputProps('supportsBatchProcessing', { type: 'checkbox' })} />
              {form.values.supportsBatchProcessing && (
                <>
                  <NumberInput label="Batch multiplier override" description="Leave empty to use each provider’s default. Overrides apply to every associated model." placeholder="Provider default" min={0} max={1} step={0.01} decimalScale={4} {...form.getInputProps('batchProcessingMultiplier')} />
                  <BatchPricePreview associationIds={form.values.modelProviderTypeAssociationIds}
                    input={form.values.inputCostPerMillion} output={form.values.outputCostPerMillion}
                    cached={form.values.cachedInputCostPerMillion === '' ? undefined : form.values.cachedInputCostPerMillion}
                    write={form.values.cachedInputWriteCostPerMillion === '' ? undefined : form.values.cachedInputWriteCostPerMillion}
                    reasoning={form.values.reasoningCostPerMillion === '' ? undefined : form.values.reasoningCostPerMillion}
                    override={form.values.batchProcessingMultiplier === '' ? undefined : form.values.batchProcessingMultiplier} />
                </>
              )}
              <NumberInput label="Priority" description="Higher priority costs are preferred" min={0} {...form.getInputProps('priority')} />
              <Textarea label="Description" placeholder="Additional notes about this pricing configuration" {...form.getInputProps('description')} />
              <Switch label="Active" description="Enable or disable this pricing configuration" {...form.getInputProps('isActive', { type: 'checkbox' })} />
            </Stack>
          </Tabs.Panel>
        </Tabs>
      )}
    </Stack>
  );
}
