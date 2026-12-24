'use client';

import { Alert, TextInput, Select, Switch, Textarea } from '@mantine/core';
import { useForm } from '@mantine/form';
import { useQuery } from '@tanstack/react-query';
import { withAdminClient } from '@/lib/client/adminClient';
import { useFormModal } from '@/hooks/useFormModal';
import { EntityFormModal } from '@/components/common/EntityFormModal';
import { ProviderType, normalizeProviderType, type ProviderTool, type UpdateProviderTool } from '@/lib/admin-api';

interface ProviderToolFormModalProps {
  tool?: ProviderTool;
  onClose: () => void;
  onSuccess: () => void;
}

// The caller mounts a new draft on open. Fetching options never resets the draft.
export function ProviderToolFormModal({ tool, onClose, onSuccess }: ProviderToolFormModalProps) {
  const units = useQuery({
    queryKey: ['provider-tool-billing-units'],
    queryFn: () => withAdminClient(client => client.providerTools.getBillingUnits()),
    staleTime: 300_000,
  });
  const providers = useQuery({
    queryKey: ['provider-tool-providers'],
    queryFn: () => withAdminClient(client => client.providerTools.getToolProviders()),
    staleTime: 300_000,
    enabled: !tool,
  });

  const form = useForm({
    initialValues: {
      provider: tool?.provider ?? ProviderType.Unknown,
      toolName: tool?.toolName ?? '',
      isActive: tool?.isActive ?? true,
      toolParameters: tool?.toolParameters ?? '',
      costPerUnit: tool?.costPerUnit?.toString() ?? '',
      billingUnit: tool?.billingUnit ?? '',
      costDescription: tool?.costDescription ?? '',
    },
    validate: {
      provider: value => !tool && value === ProviderType.Unknown ? 'Provider is required' : null,
      toolName: value => !value.trim() ? 'Tool name is required' : null,
      // ProviderTool.CostPerUnit is decimal(10,6). Reject extra digits before storage rounds them to zero.
      costPerUnit: value => !value.trim() || /^(?:\d{1,4}(?:\.\d{0,6})?|\.\d{1,6})$/.test(value.trim())
        ? null : 'Enter a nonnegative cost below 10,000 with at most six decimal places.',
    },
  });

  const { loading, handleSubmit, handleClose } = useFormModal({
    form,
    onClose,
    onSuccess,
    submitAction: values => withAdminClient(client => {
      const fields: UpdateProviderTool = {
        toolParameters: values.toolParameters.trim() || null,
        costPerUnit: values.costPerUnit.trim() ? Number(values.costPerUnit) : null,
        costDescription: values.costDescription.trim() || null,
        billingUnit: values.billingUnit?.trim() || null,
        isActive: values.isActive,
      };
      if (!tool) {
        return client.providerTools.createProviderTool({
          ...fields, provider: values.provider, toolName: values.toolName.trim(),
        });
      }
      for (const field of Object.keys(fields) as (keyof UpdateProviderTool)[]) {
        if (!form.isDirty(field)) delete fields[field];
      }
      return client.providerTools.updateProviderTool(tool.id, fields);
    }),
    successMessage: tool ? `Successfully updated ${tool.toolName}` : 'Successfully created provider tool',
    resetOnClose: false,
  });

  const providerOptions = (providers.data ?? []).flatMap(provider => {
    const value = normalizeProviderType(provider.value);
    return value ? [{ value, label: provider.name }] : [];
  });
  const billingUnits = new Set(units.data);
  if (tool?.billingUnit) billingUnits.add(tool.billingUnit);

  return (
    <EntityFormModal
      opened
      onClose={handleClose}
      title={tool ? `Edit ${tool.toolName}` : 'Add Provider Tool'}
      size="md"
      onSubmit={form.onSubmit(handleSubmit)}
      loading={loading}
      submitLabel={tool ? 'Update Tool' : 'Create Tool'}
    >
      {(units.isError || (!tool && providers.isError)) && (
        <Alert color="red">Could not load all options. Reopen the form to try again.</Alert>
      )}
      {tool ? (
        <TextInput label="Provider" value={tool.providerName ?? tool.provider} disabled />
      ) : (
        <Select
          label="Provider"
          placeholder="Select a provider"
          data={providerOptions}
          {...form.getInputProps('provider')}
          value={form.values.provider === ProviderType.Unknown ? null : form.values.provider}
          onChange={(value: string | null) => form.setFieldValue('provider', normalizeProviderType(value ?? '') ?? ProviderType.Unknown)}
          required
        />
      )}
      <TextInput
        label="Tool Name"
        placeholder="e.g., code_execution, web_search"
        {...form.getInputProps('toolName')}
        required={!tool}
        disabled={!!tool}
      />
      <Textarea
        label="Tool Parameters"
        placeholder="Optional JSON parameters"
        minRows={2}
        {...form.getInputProps('toolParameters')}
      />
      <TextInput
        label="Cost Per Unit"
        inputMode="decimal"
        placeholder="0.0001"
        description="Leave blank for unconfigured pricing. Enter 0 for free usage."
        {...form.getInputProps('costPerUnit')}
      />
      <Select
        label="Billing Unit"
        placeholder="Select a billing unit"
        data={[...billingUnits]}
        searchable
        clearable
        {...form.getInputProps('billingUnit')}
      />
      <Textarea
        label="Cost Description"
        placeholder="Describe how the cost is calculated"
        {...form.getInputProps('costDescription')}
      />
      <Switch label="Active" {...form.getInputProps('isActive', { type: 'checkbox' })} />
    </EntityFormModal>
  );
}
