import { JsonInput } from '@mantine/core';
import { ProviderType, type ModelProviderAvailabilityDto } from '@/lib/admin-api';
import { parseJsonObject } from '@/lib/utils/jsonMergePatch';

export function supportsProviderOptions(association: ModelProviderAvailabilityDto | undefined, providerId: number) {
  const provider = association?.availableProviders.find(item => item.providerId === providerId);
  return provider?.providerType.toLowerCase() === ProviderType.OpenRouter.toLowerCase();
}

export function validateProviderOptions(text: string) {
  try {
    const options = parseJsonObject(text);
    const reserved = Object.keys(options).find(key =>
      ['model', 'messages', 'stream', 'stream_options'].includes(key.toLowerCase()));
    return reserved ? `Remove the reserved field "${reserved}".` : null;
  } catch {
    return 'Enter a valid JSON object or leave the field blank.';
  }
}

interface Props {
  value: string;
  onChange: (value: string) => void;
  error?: React.ReactNode;
}

export function ProviderOptionsInput(props: Props) {
  return (
    <JsonInput
      label="Provider request options (JSON)"
      description="OpenRouter applies these options to every request for this mapping. Clear the field to remove all options."
      placeholder='{"provider":{"order":["anthropic"]}}'
      autosize minRows={3} formatOnBlur
      {...props}
    />
  );
}
