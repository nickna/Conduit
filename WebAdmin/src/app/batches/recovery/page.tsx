'use client';

import { Anchor, Code, Stack, Text, Title } from '@mantine/core';
import Link from 'next/link';

export default function BatchRecoveryGuide() {
  return <Stack gap="md">
    <Anchor component={Link} href="/batches">Back to batch jobs</Anchor>
    <Title order={1}>Reconcile a batch</Title>
    <Text>Use the Gateway’s local <Code>batch-accounting</Code> command with authorized deployment credentials. Keep the original hold in place while an upstream submission or its charges remain uncertain.</Text>
    <Title order={2} size="h3">1. Inspect the original job</Title>
    <Text>Run the command in the published Gateway directory, using the original virtual key ID and local batch ID from the details page. Review the receipt, manifest, confirmed charges and retained files.</Text>
    <Code block>{'dotnet ConduitLLM.Gateway.dll batch-accounting inspect KEY_ID BATCH_ID'}</Code>
    <Title order={2} size="h3">2. Verify the provider evidence</Title>
    <Text>For an uncertain submission, locate the original upload and job in the pinned provider account. If verified, use <Code>attach</Code> to resume polling that job. Submitting a replacement can incur a second charge.</Text>
    <Text>For missing usage or a charge above the reservation, compare the provider statement with the recorded outcomes and amounts. Determine the total for the entire batch, including previously confirmed rows.</Text>
    <Title order={2} size="h3">3. Record an approved resolution</Title>
    <Text>Follow the operator guide to prepare and retain an approved plan before running <Code>resolve</Code>. After an interruption, replay that same plan. Releasing a hold for non-invocation requires ruling out in-flight work and verifying that no provider call occurred.</Text>
    <Anchor href="https://github.com/nickna/Conduit/blob/master/docs/api-guides/batch-billing.md#operator-recovery" target="_blank" rel="noopener noreferrer">Full operator guide and resolution plan example</Anchor>
  </Stack>;
}
