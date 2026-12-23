'use client';

import { Alert, Button, Group, Modal, Stack } from '@mantine/core';
import { useForm } from '@mantine/form';
import { useState } from 'react';
import { IconInfoCircle } from '@tabler/icons-react';
import { ModelType, type ModelCostDto, type ModelDto } from '@/lib/admin-api';
import { ModelCostFormFields } from './ModelCostFormFields';
import { useCreateModelCost, useUpdateModelCost } from '../hooks/useModelCostsApi';
import {
  createModelCostFormValues,
  modelCostEditValidation,
  modelCostFormValidation,
  modelCostToFormValues,
  toCreateModelCostDto,
  toUpdateModelCostDto,
  type ModelCostFormValues,
} from '../utils/modelCostForm';
import { extractCapabilities } from '@/utils/typeGuards';

type ModelCostEditorModalProps = {
  onClose: () => void;
  onSuccess?: () => void;
} & ({ existingCost: ModelCostDto } | { existingCost?: undefined; model: ModelDto; associationId: number });

function getModelType(model: ModelDto): ModelType {
  const capabilities = extractCapabilities(model);
  if (capabilities.supportsVideoGeneration) return ModelType.Video;
  if (capabilities.supportsImageGeneration) return ModelType.Image;
  if (capabilities.supportsEmbeddings) return ModelType.Embedding;
  return ModelType.Chat;
}

export function ModelCostEditorModal(props: ModelCostEditorModalProps) {
  const { onClose, onSuccess } = props;
  // A background refresh must not move the comparison baseline under a draft.
  // Both callers mount a separate editor for each selected price.
  const [initial] = useState(props);
  const { existingCost } = initial;
  const createMutation = useCreateModelCost();
  const updateMutation = useUpdateModelCost();
  const form = useForm<ModelCostFormValues>({
    initialValues: existingCost
      ? modelCostToFormValues(existingCost)
      : {
          ...createModelCostFormValues(),
          costName: `${initial.model.name ?? 'Model'} Pricing`,
          modelType: getModelType(initial.model),
          modelProviderTypeAssociationIds: [initial.associationId],
        },
    validate: existingCost ? modelCostEditValidation(existingCost) : modelCostFormValidation,
  });

  const complete = () => {
    onSuccess?.();
    onClose();
  };

  const submit = (values: ModelCostFormValues) => {
    if (existingCost) {
      const data = toUpdateModelCostDto(values, existingCost);
      if (!Object.keys(data).length) {
        onClose();
        return;
      }
      updateMutation.mutate(
        { id: existingCost.id, data },
        { onSuccess: complete },
      );
    } else {
      createMutation.mutate(toCreateModelCostDto(values), { onSuccess: complete });
    }
  };

  const pending = createMutation.isPending || updateMutation.isPending;
  const error = createMutation.error ?? updateMutation.error;

  return (
    <Modal opened onClose={onClose} title={existingCost ? 'Edit Model Pricing' : 'Add Model Pricing'} size="xl">
      <form onSubmit={form.onSubmit(submit)}>
        <Stack gap="md">
          {error && (
            <Alert icon={<IconInfoCircle size={16} />} color="red">
              {error.message}
            </Alert>
          )}
          <ModelCostFormFields form={form} />
          <Group justify="flex-end">
            <Button variant="subtle" onClick={onClose}>Cancel</Button>
            <Button type="submit" loading={pending}>{existingCost ? 'Save Changes' : 'Create Pricing'}</Button>
          </Group>
        </Stack>
      </form>
    </Modal>
  );
}
