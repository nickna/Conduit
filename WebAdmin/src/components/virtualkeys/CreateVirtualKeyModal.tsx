'use client';

import { expiryIso } from '@/components/virtualkeys/keyStatus';

import {
  Modal,
  TextInput,
  Button,
  Text,
  JsonInput,
  Alert,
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
import { parseJsonObject } from '@/lib/utils/jsonMergePatch';
import { notify } from '@/lib/notifications';
import { withAdminClient } from '@/lib/client/adminClient';
import { RateLimitFields } from './RateLimitFields';
import { FunctionGrants } from './FunctionGrants';
import { ModelGrants, validateModelGrants } from './ModelGrants';

interface CreateVirtualKeyModalProps {
  opened: boolean;
  onClose: () => void;
  onSuccess?: () => void;
}

interface CreateVirtualKeyForm {
  keyName: string;
  expiresAt: string;
  virtualKeyGroupId?: number;
  rateLimitRpm?: number;
  rateLimitRpd?: number;
  rateLimitTpm?: number;
  maxParallelRequests?: number;
  allowedModels: string[] | null;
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

  const form = useForm<CreateVirtualKeyForm>({
    initialValues: {
      expiresAt: '',
      keyName: '',
      virtualKeyGroupId: undefined,
      rateLimitRpm: undefined,
      rateLimitRpd: undefined,
      rateLimitTpm: undefined,
      maxParallelRequests: undefined,
      allowedModels: null,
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
      allowedModels: validateModelGrants,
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
        expiresAt: values.expiresAt ? expiryIso(values.expiresAt) : undefined,
        virtualKeyGroupId: values.virtualKeyGroupId, // Now guaranteed to be number
        rateLimitRpm: values.rateLimitRpm ?? undefined,
        rateLimitRpd: values.rateLimitRpd ?? undefined,
        rateLimitTpm: values.rateLimitTpm ?? undefined,
        maxParallelRequests: values.maxParallelRequests ?? undefined,
        ...(values.allowedModels !== null && { allowedModels: values.allowedModels }),
        functionConfigurationIds: values.functionConfigurationIds,
        metadata: values.metadata?.trim() ? parseJsonObject(values.metadata) : undefined,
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

        <TextInput type="datetime-local" step={1} label="Expires at (local time)"
          description="Leave blank for no expiration." {...form.getInputProps('expiresAt')} />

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

      <ModelGrants
        value={form.values.allowedModels}
        onChange={models => form.setFieldValue('allowedModels', models)}
        error={form.errors.allowedModels}
      />
      <FunctionGrants
        value={form.values.functionConfigurationIds}
        onChange={ids => form.setFieldValue('functionConfigurationIds', ids)}
      />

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
