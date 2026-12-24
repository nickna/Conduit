'use client';

import { useState } from 'react';
import { Alert, Button, Center, Loader, Modal, Stack, Text } from '@mantine/core';
import { useQuery } from '@tanstack/react-query';
import { getProviderTypeName, type ModelDto } from '@/lib/admin-api';
import { withAdminClient } from '@/lib/client/adminClient';
import { ModelCostEditorModal } from '@/app/model-costs/components/ModelCostEditorModal';
import { ModelCostPreviewModal } from './ModelCostPreviewModal';

interface Props {
  model: ModelDto;
  mode: 'preview' | 'edit';
  onClose: () => void;
  onSuccess: () => void;
}

export function ModelPricingDialog({ model, mode, onClose, onSuccess }: Props) {
  const [chosen, setChosen] = useState<number>();
  const identifiers = model.identifiers ?? [];
  const selected = identifiers.length === 1 ? identifiers[0] : identifiers.find(link => link.id === chosen);
  const costId = selected?.modelCostId;
  const hasPrice = costId !== null && costId !== undefined;
  const cost = useQuery({
    queryKey: ['model-costs', 'by-identifier', selected?.id, costId],
    queryFn: async ({ signal }) => {
      if (!selected || !costId) throw new Error('The provider price is unavailable.');
      const value = await withAdminClient(client => client.modelCosts.getById(costId, { signal }));
      if (value.id !== costId || !value.modelProviderTypeAssociationIds.includes(selected.id)) {
        throw new Error('This price changed. Refresh the models list to review its current associations.');
      }
      return value;
    },
    enabled: hasPrice,
    retry: false,
    gcTime: 0,
    refetchOnWindowFocus: false,
  });

  if (!selected || (hasPrice && (cost.isPending || cost.isError))) {
    return (
      <Modal opened onClose={onClose} title={`Pricing for ${model.name ?? 'model'}`}>
        {!selected && identifiers.length === 0 && (
          <Alert color="yellow">Add a provider identifier before configuring pricing for this model.</Alert>
        )}
        {!selected && identifiers.length > 0 && (
          <Stack>
            <Text size="sm">Choose a provider identifier to {mode === 'edit' ? 'edit' : 'view'} its pricing.</Text>
            {identifiers.map(link => (
              <Button key={link.id} variant="light" onClick={() => setChosen(link.id)}>
                {link.provider === null || link.provider === undefined ? 'Unassigned' : getProviderTypeName(link.provider)} / {link.identifier}
                {link.modelCostId === null || link.modelCostId === undefined ? ' (Unpriced)' : ` (Price #${link.modelCostId})`}
              </Button>
            ))}
          </Stack>
        )}
        {selected && cost.isPending && <Center><Loader /></Center>}
        {selected && cost.isError && <Alert color="red" title="Could not load pricing">{cost.error.message}</Alert>}
      </Modal>
    );
  }

  if (mode === 'preview') {
    return <ModelCostPreviewModal isOpen model={model} modelCost={cost.data} onClose={onClose} />;
  }
  return cost.data
    ? <ModelCostEditorModal key={cost.data.id} existingCost={cost.data} onClose={onClose} onSuccess={onSuccess} />
    : <ModelCostEditorModal model={model} associationId={selected.id} onClose={onClose} onSuccess={onSuccess} />;
}
