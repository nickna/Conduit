'use client';

import { expiryIso, localExpiry } from '@/components/virtualkeys/keyStatus';

import {
  Modal,
  TextInput,
  NumberInput,
  Switch,
  Stack,
  Text,
  JsonInput,
  Alert,
  Button,
  Divider,
  Group,
} from '@mantine/core';
import { useForm } from '@mantine/form';
import { IconAlertCircle } from '@tabler/icons-react';
import { validators } from '@/lib/utils/form-validators';
import { jsonMergePatch, parseJsonObject } from '@/lib/utils/jsonMergePatch';
import type { UpdateVirtualKeyRequest, VirtualKeyDto } from '@/lib/admin-api';
import { withAdminClient } from '@/lib/client/adminClient';
import { useFormModal } from '@/hooks/useFormModal';
import { RateLimitFields, rateLimitPatch } from './RateLimitFields';
import { FunctionGrants } from './FunctionGrants';
import { ModelGrants, validateModelGrants } from './ModelGrants';

interface EditVirtualKeyModalProps {
  opened: boolean;
  onClose: () => void;
  virtualKey: VirtualKeyDto | null;
  onSuccess?: () => void;
}

interface EditVirtualKeyForm {
  keyName: string;
  expiresAt: string;
  metadata: string;
  virtualKeyGroupId?: number;
  isEnabled: boolean;
  functionConfigurationIds: number[];
  allowedModels: string[] | null;
  rateLimitRpm?: number;
  rateLimitRpd?: number;
  rateLimitTpm?: number;
  maxParallelRequests?: number;
}

export function EditVirtualKeyModal(props: EditVirtualKeyModalProps) {
  return props.opened && props.virtualKey
    ? <EditKeyForm key={props.virtualKey.id} {...props} virtualKey={props.virtualKey} />
    : null;
}

function EditKeyForm({ opened, onClose, virtualKey, onSuccess }: EditVirtualKeyModalProps & { virtualKey: VirtualKeyDto }) {
  const form = useForm<EditVirtualKeyForm>({
    initialValues: {
      expiresAt: localExpiry(virtualKey.expiresAt),
      keyName: virtualKey.keyName,
      metadata: virtualKey.metadata ? JSON.stringify(virtualKey.metadata, null, 2) : '',
      virtualKeyGroupId: virtualKey.virtualKeyGroupId,
      isEnabled: virtualKey.isEnabled,
      functionConfigurationIds: virtualKey.functionConfigurationIds ?? [],
      allowedModels: virtualKey.allowedModels?.length ? virtualKey.allowedModels : null,
      rateLimitRpm: virtualKey.rateLimitRpm ?? undefined,
      rateLimitRpd: virtualKey.rateLimitRpd ?? undefined,
      rateLimitTpm: virtualKey.rateLimitTpm ?? undefined,
      maxParallelRequests: virtualKey.maxParallelRequests ?? undefined,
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
      virtualKeyGroupId: validators.positiveNumber('Virtual Key Group'),
      rateLimitRpm: validators.minValue('Requests per minute', 1),
      rateLimitRpd: validators.minValue('Requests per day', 1),
      rateLimitTpm: validators.minValue('Tokens per minute', 1),
      maxParallelRequests: validators.minValue('Max parallel requests', 1),
      metadata: validators.jsonObject('Metadata'),
      allowedModels: validateModelGrants,
    },
  });

  const { loading, handleSubmit, handleClose } = useFormModal({
    form,
    onClose,
    onSuccess,
    submitAction: (values) => {
      const payload: UpdateVirtualKeyRequest = rateLimitPatch(values, form.isDirty);
      if (form.isDirty('expiresAt')) payload.expiresAt = expiryIso(values.expiresAt);
      if (form.isDirty('keyName')) payload.keyName = values.keyName.trim();
      if (form.isDirty('virtualKeyGroupId')) payload.virtualKeyGroupId = values.virtualKeyGroupId;
      if (form.isDirty('isEnabled')) payload.isEnabled = values.isEnabled;
      if (form.isDirty('functionConfigurationIds')) payload.functionConfigurationIds = values.functionConfigurationIds;
      if (form.isDirty('allowedModels')) payload.allowedModels = values.allowedModels;
      if (form.isDirty('metadata')) {
        const changes = jsonMergePatch(virtualKey.metadata, parseJsonObject(values.metadata));
        if (Object.keys(changes).length) payload.metadata = changes;
      }

      return withAdminClient(client =>
        client.virtualKeys.update(virtualKey.id.toString(), payload)
      );
    },
    successMessage: 'Virtual key updated successfully',
  });

  return (
    <Modal
      opened={opened}
      onClose={handleClose}
      title={`Edit Virtual Key #${virtualKey.id}`}
      size="lg"
    >
      <form onSubmit={form.onSubmit(handleSubmit)}>
        <Stack gap="md">
        <Alert icon={<IconAlertCircle size={16} />} color="blue">
          <Text size="sm" fw={500}>Key Prefix</Text>
          <Text size="xs" style={{ fontFamily: 'monospace' }}>
            {virtualKey.keyPrefix ?? 'N/A'}
          </Text>
        </Alert>

        <TextInput
          label="Key Name"
          placeholder="Enter a unique name for this key"
          required
          {...form.getInputProps('keyName')}
        />

        <TextInput type="datetime-local" step={1} label="Expires at (local time)"
          description="Leave blank for no expiration." {...form.getInputProps('expiresAt')} />

        <ModelGrants
          value={form.values.allowedModels}
          onChange={models => form.setFieldValue('allowedModels', models)}
          error={form.errors.allowedModels}
        />
        <FunctionGrants
          value={form.values.functionConfigurationIds}
          onChange={ids => form.setFieldValue('functionConfigurationIds', ids)}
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

        <Switch
          label="Enabled"
          description="An enabled key still stops working after its expiration time."
          {...form.getInputProps('isEnabled', { type: 'checkbox' })}
        />

        <NumberInput
          label="Virtual Key Group"
          description="Group ID this key belongs to"
          placeholder="Group ID"
          min={1}
          step={1}
          {...form.getInputProps('virtualKeyGroupId')}
        />

        <Alert icon={<IconAlertCircle size={16} />} color="gray">
          <Text size="sm">
            Virtual Key Group ID: {virtualKey.virtualKeyGroupId}
          </Text>
        </Alert>

        <Divider label="Rate limits" labelPosition="left" />

        <RateLimitFields
          values={{
            rateLimitRpm: form.values.rateLimitRpm,
            rateLimitRpd: form.values.rateLimitRpd,
            rateLimitTpm: form.values.rateLimitTpm,
            maxParallelRequests: form.values.maxParallelRequests,
          }}
          onChange={(field, value) => form.setFieldValue(field, value)}
        />

        <Group justify="flex-end" mt="md">
          <Button variant="subtle" onClick={handleClose}>
            Cancel
          </Button>
          <Button type="submit" loading={loading} disabled={!form.isDirty()}>
            Save Changes
          </Button>
        </Group>
      </Stack>
      </form>
    </Modal>
  );
}
