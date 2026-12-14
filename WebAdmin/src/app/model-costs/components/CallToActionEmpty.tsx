'use client';

import { Alert, Button, Group, Text } from '@mantine/core';
import Link from 'next/link';

interface CallToActionEmptyProps {
  hasProviders: boolean;
  hasModelMappings: boolean;
}

export function CallToActionEmpty({ hasProviders, hasModelMappings }: CallToActionEmptyProps) {
  if (hasProviders && hasModelMappings) return null;

  return (
    <Alert title="Set up models and pricing" color="blue">
      <Text size="sm">
        Choose “Check for pricing updates” and select “Models and pricing” for your first import.
        You can also add models and prices manually. Configure a provider and map the models you want to serve.
      </Text>
      <Group mt="sm" gap="xs">
        <Button component={Link} href="/models" size="xs" variant="light">Manage models</Button>
        {!hasProviders && <Button component={Link} href="/llm-providers" size="xs" variant="light">Add provider</Button>}
        {!hasModelMappings && <Button component={Link} href="/model-mappings" size="xs" variant="light">Add mappings</Button>}
      </Group>
    </Alert>
  );
}
