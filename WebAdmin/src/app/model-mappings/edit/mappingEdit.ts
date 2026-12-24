import type { ConduitAdminClient, ModelProviderMappingDto, UpdateModelProviderMappingDto } from '@/lib/admin-api';
import { jsonMergePatch } from '@/lib/utils/jsonMergePatch';

type EditableMapping = Pick<ModelProviderMappingDto, 'modelAlias' | 'providerId' | 'priority' | 'weight' | 'isEnabled' | 'providerOptions'>;

export function mappingChanges(original: EditableMapping, values: EditableMapping): UpdateModelProviderMappingDto {
  const changes: UpdateModelProviderMappingDto = {};
  if (values.modelAlias !== original.modelAlias) changes.modelAlias = values.modelAlias;
  if (values.providerId !== original.providerId) changes.providerId = values.providerId;
  if (values.priority !== original.priority) changes.priority = values.priority;
  if (values.weight !== original.weight) changes.weight = values.weight;
  if (values.isEnabled !== original.isEnabled) changes.isEnabled = values.isEnabled;
  if (values.providerOptions !== undefined) {
    const patch = jsonMergePatch(original.providerOptions, values.providerOptions);
    if (Object.keys(patch).length) changes.providerOptions = patch;
  }
  return changes;
}

export async function findMappingAssociation(client: ConduitAdminClient, id: number, signal?: AbortSignal) {
  const models = await client.models.list({ signal });
  const model = models.find(item => item.identifiers?.some(identifier => identifier.id === id));
  if (!model?.id) return null;
  const options = await client.models.getModelProviders(model.id, { signal });
  const match = options.find(item => item.associationId === id);
  return match ? { ...match, modelId: model.id, modelName: model.name ?? 'Unknown model' } : null;
}
