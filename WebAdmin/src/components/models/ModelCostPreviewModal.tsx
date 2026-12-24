'use client';

import { Alert, Modal } from '@mantine/core';
import type { ModelDto, ModelCostDto } from '@/lib/admin-api';
import { ViewModelCostModal } from '@/app/model-costs/components/ViewModelCostModal';

interface ModelCostPreviewModalProps {
  isOpen: boolean;
  model: ModelDto;
  modelCost?: ModelCostDto;
  onClose: () => void;
}

export function ModelCostPreviewModal({ isOpen, model, modelCost, onClose }: ModelCostPreviewModalProps) {
  const title = `Pricing for ${model.name ?? 'Model'}`;
  return modelCost ? (
    <ViewModelCostModal isOpen={isOpen} modelCost={modelCost} title={title} onClose={onClose} />
  ) : (
    <Modal opened={isOpen} onClose={onClose} title={title}>
      <Alert color="yellow" title="No pricing configured">
        This provider identifier has no pricing configuration. Add one in Model Pricing.
      </Alert>
    </Modal>
  );
}
