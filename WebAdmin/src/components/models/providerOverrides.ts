import type { ProviderTypeAssociationInput } from '@/lib/admin-api';

export const operationFields = [
  ['supportsChat', 'Chat'], ['supportsStreaming', 'Streaming'],
  ['supportsFunctionCalling', 'Function calling'], ['supportsEmbeddings', 'Embeddings'],
  ['supportsImageGeneration', 'Image generation'], ['supportsVideoGeneration', 'Video generation'],
  ['supportsSpeechToText', 'Speech to text'], ['supportsTextToSpeech', 'Text to speech'],
  ['supportsRerank', 'Rerank'],
] as const;

type Overrides = NonNullable<ProviderTypeAssociationInput['operationalCapabilities']>;

export function overrideDraft(association?: ProviderTypeAssociationInput | null) {
  return {
    overrideInputs: Array.isArray(association?.inputModalities),
    overrideOutputs: Array.isArray(association?.outputModalities),
    inputModalities: association?.inputModalities ?? [],
    outputModalities: association?.outputModalities ?? [],
    operations: { ...association?.operationalCapabilities },
  };
}

export function capabilityPatch(
  previous: ProviderTypeAssociationInput | null, values: ReturnType<typeof overrideDraft>,
): Partial<ProviderTypeAssociationInput> {
  const patch: Partial<ProviderTypeAssociationInput> = {};
  const inputs = values.overrideInputs ? values.inputModalities : null;
  const outputs = values.overrideOutputs ? values.outputModalities : null;
  if (JSON.stringify(previous?.inputModalities ?? null) !== JSON.stringify(inputs)) patch.inputModalities = inputs;
  if (JSON.stringify(previous?.outputModalities ?? null) !== JSON.stringify(outputs)) patch.outputModalities = outputs;

  const changes: Overrides = {};
  for (const [key] of operationFields) {
    const value = values.operations[key] ?? null;
    if (value !== (previous?.operationalCapabilities?.[key] ?? null)) changes[key] = value;
  }
  const hasOperations = Object.values(values.operations).some(value => typeof value === 'boolean');
  if (Object.keys(changes).length) patch.operationalCapabilities = hasOperations ? changes : null;
  if (Object.keys(patch).length) {
    patch.capabilitySource = inputs || outputs || hasOperations ? 'manual' : null;
  }
  return patch;
}
