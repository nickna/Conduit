'use client';

import {
  Modal,
  TextInput,
  Button,
  Text,
  JsonInput,
  Alert,
  MultiSelect,
  Divider,
  Stack,
  Group,
  Select,
  Anchor,
  CopyButton,
} from '@mantine/core';
import { useForm } from '@mantine/form';
import { IconInfoCircle } from '@tabler/icons-react';
import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { validators } from '@/lib/utils/form-validators';
import { notify } from '@/lib/notifications';
import { withAdminClient } from '@/lib/client/adminClient';
import { RateLimitFields } from './RateLimitFields';
import { FunctionGrants } from './FunctionGrants';

interface CreateVirtualKeyModalProps {
  opened: boolean;
  onClose: () => void;
  onSuccess?: () => void;
}

interface CreateVirtualKeyForm {
  keyName: string;
  virtualKeyGroupId?: number;
  rateLimitRpm?: number;
  rateLimitRpd?: number;
  rateLimitTpm?: number;
  maxParallelRequests?: number;
  allowedModels: string[];
  functionConfigurationIds: number[];
  metadata?: string;
}

export function CreateVirtualKeyModal(props: CreateVirtualKeyModalProps) {
  // Unmount the one-time secret even if the parent closes the dialog externally.
  return props.opened ? <CreateKeyForm {...props} /> : null;
}

function CreateKeyForm({ opened, onClose, onSuccess }: CreateVirtualKeyModalProps) {
  const [showAdvanced, setShowAdvanced] = useState(false);
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [issuedKey, setIssuedKey] = useState<string | null>(null);
  const groupsQuery = useQuery({
    queryKey: ['virtual-key-group-options'],
    queryFn: ({ signal }) => withAdminClient(client => client.virtualKeyGroups.listAll({ signal })),
    retry: false,
  });
  const groups = groupsQuery.data ?? [];
  const isLoadingGroups = groupsQuery.isPending;
  const mappingsQuery = useQuery({
    queryKey: ['virtual-key-model-options'],
    queryFn: ({ signal }) => withAdminClient(client => client.modelMappings.list({ signal })),
    retry: false,
  });
  const aliases = [...new Set(mappingsQuery.data?.map(m => m.modelAlias))].sort();
  const modelOptions = [
    { value: '*', label: 'All Models' },
    ...aliases.filter(alias => alias !== '*').map(alias => ({ value: alias, label: alias })),
  ];

  const form = useForm<CreateVirtualKeyForm>({
    initialValues: {
      keyName: '',
      virtualKeyGroupId: undefined,
      rateLimitRpm: undefined,
      rateLimitRpd: undefined,
      rateLimitTpm: undefined,
      maxParallelRequests: undefined,
      allowedModels: ['*'], // Default to all models
      functionConfigurationIds: [],
      metadata: '',
    },
    validate: {
      keyName: (value) => {
        const requiredError = validators.required('Key name')(value);
        if (requiredError) return requiredError;
        
        const minLengthError = validators.minLength('Key name', 3)(value);
        if (minLengthError) return minLengthError;
        
        const maxLengthError = validators.maxLength('Key name', 100)(value);
        if (maxLengthError) return maxLengthError;
        
        return null;
      },
      virtualKeyGroupId: (value) => {
        if (!value) return 'Virtual Key Group is required';
        return null;
      },
      rateLimitRpm: validators.minValue('Requests per minute', 1),
      rateLimitRpd: validators.minValue('Requests per day', 1),
      rateLimitTpm: validators.minValue('Tokens per minute', 1),
      maxParallelRequests: validators.minValue('Max parallel requests', 1),
      allowedModels: validators.arrayMinLength('model', 1),
      metadata: validators.jsonObject('Metadata'),
    },
  });

  const handleSubmit = async (values: CreateVirtualKeyForm) => {
    if (isSubmitting || issuedKey || groupsQuery.isError) return;
    setIsSubmitting(true);
    try {
      // Ensure required fields are properly validated
      if (!values.virtualKeyGroupId) {
        form.setFieldError('virtualKeyGroupId', 'Virtual Key Group is required');
        return;
      }

      const payload = {
        keyName: values.keyName.trim(),
        virtualKeyGroupId: values.virtualKeyGroupId, // Now guaranteed to be number
        rateLimitRpm: values.rateLimitRpm ?? undefined,
        rateLimitRpd: values.rateLimitRpd ?? undefined,
        rateLimitTpm: values.rateLimitTpm ?? undefined,
        maxParallelRequests: values.maxParallelRequests ?? undefined,
        allowedModels: values.allowedModels.length > 0 ? values.allowedModels : undefined,
        functionConfigurationIds: values.functionConfigurationIds,
        metadata: values.metadata?.trim() ? JSON.parse(values.metadata) as Record<string, unknown> : undefined,
      };

      const response = await withAdminClient(client =>
        client.virtualKeys.create(payload)
      );
      setIssuedKey(response.virtualKey);
    } catch (error) {
      notify.error(error, 'Failed to create virtual key');
    } finally {
      setIsSubmitting(false);
    }
  };

  const handleClose = () => {
    if (isSubmitting) return;
    setIssuedKey(null);
    setShowAdvanced(false);
    form.reset();
    onClose();
    // A failed page refresh must never unmount the only copy before the operator saves it.
    if (issuedKey) onSuccess?.();
  };

  if (issuedKey) {
    return (
      <Modal opened onClose={handleClose} title="Virtual key created" size="lg" closeOnClickOutside={false}>
        <Stack>
          <Alert color="yellow">Save this key now. After you close this dialog, only its prefix will be available.</Alert>
          <TextInput label="Virtual key" value={issuedKey} readOnly onFocus={event => event.target.select()} />
          <Group justify="flex-end">
            <CopyButton value={issuedKey}>
              {({ copied, copy }) => <Button variant="light" onClick={copy}>{copied ? 'Copied' : 'Copy key'}</Button>}
            </CopyButton>
            <Button onClick={handleClose}>Done</Button>
          </Group>
        </Stack>
      </Modal>
    );
  }

  return (
    <Modal
      opened={opened}
      onClose={handleClose}
      title="Create Virtual Key"
      size="lg"
    >
      <form onSubmit={form.onSubmit(handleSubmit)}>
        <Stack gap="md">
      <TextInput
        label="Key Name"
        placeholder="Enter a unique name for this key"
        required
        {...form.getInputProps('keyName')}
      />

      {groupsQuery.isError && (
        <Alert color="red">
          Could not load virtual key groups.{' '}
          <Button variant="subtle" size="xs" onClick={() => void groupsQuery.refetch()}>Retry</Button>
        </Alert>
      )}
      {groups.length === 0 && groupsQuery.isSuccess ? (
        <Alert icon={<IconInfoCircle size={16} />} color="yellow">
          <Text size="sm">
            No Virtual Key Groups found.{' '}
            <Anchor href="/virtualkeys/groups" size="sm">
              Create a group first
            </Anchor>{' '}
            to organize your keys.
          </Text>
        </Alert>
      ) : (
        <Select
          label="Virtual Key Group"
          description="Select the group this key belongs to"
          placeholder={isLoadingGroups ? "Loading groups..." : "Select a group"}
          required
          disabled={isLoadingGroups || groupsQuery.isError}
          data={groups.map(group => ({
            value: group.id.toString(),
            label: `${group.groupName} (Balance: $${group.balance.toFixed(2)})`
          }))}
          value={form.values.virtualKeyGroupId?.toString() ?? null}
          onChange={(value) => form.setFieldValue('virtualKeyGroupId', value ? parseInt(value, 10) : undefined)}
          error={form.errors.virtualKeyGroupId}
        />
      )}

      <FunctionGrants
        value={form.values.functionConfigurationIds}
        onChange={ids => form.setFieldValue('functionConfigurationIds', ids)}
      />

      {mappingsQuery.isError && (
        <Alert color="yellow">
          Model aliases could not be loaded. The default grants access to all models.{' '}
          <Button variant="subtle" size="xs" onClick={() => void mappingsQuery.refetch()}>Retry</Button>
        </Alert>
      )}

      <Button
        variant="subtle"
        onClick={() => setShowAdvanced(!showAdvanced)}
        mb="md"
      >
        {showAdvanced ? 'Hide' : 'Show'} Advanced Settings
      </Button>

      {showAdvanced && (
        <>
          <Divider mb="md" />

          <Text size="sm" fw={500}>Rate limits</Text>
          <RateLimitFields
            values={{
              rateLimitRpm: form.values.rateLimitRpm,
              rateLimitRpd: form.values.rateLimitRpd,
              rateLimitTpm: form.values.rateLimitTpm,
              maxParallelRequests: form.values.maxParallelRequests,
            }}
            onChange={(field, value) => form.setFieldValue(field, value)}
          />

          <MultiSelect
            label="Allowed Models"
            description="Models this key can access"
            data={modelOptions}
            placeholder="Select models"
            searchable
            clearable
            required
            {...form.getInputProps('allowedModels')}
          />

          <JsonInput
            label="Metadata"
            description="Additional metadata stored as a JSON object"
            placeholder='{"team": "engineering"}'
            autosize
            minRows={3}
            formatOnBlur
            {...form.getInputProps('metadata')}
          />

          <Alert icon={<IconInfoCircle size={16} />} color="blue" mt="md">
            <Text size="sm">
              Advanced settings help you control access and usage. Leave empty for default values.
            </Text>
          </Alert>
        </>
      )}
      
      <Group justify="flex-end" mt="md">
        <Button variant="subtle" onClick={handleClose}>
          Cancel
        </Button>
        <Button 
          type="submit" 
          loading={isSubmitting}
          disabled={groups.length === 0 || groupsQuery.isError}
        >
          Create Key
        </Button>
      </Group>
      </Stack>
      </form>
    </Modal>
  );
}
