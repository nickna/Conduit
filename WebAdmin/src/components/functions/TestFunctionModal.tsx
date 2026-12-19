'use client';

import React, { useState, useEffect } from 'react';
import {
  Modal,
  Button,
  Group,
  Stack,
  Alert,
  Text,
  Badge,
  Card,
  Tabs,
  JsonInput,
  TextInput,
  Grid,
  Code,
  Loader,
} from '@mantine/core';
import { useForm } from '@mantine/form';
import { useQuery } from '@tanstack/react-query';
import Link from 'next/link';
import {
  IconAlertCircle,
  IconCheck,
  IconX,
  IconInfoCircle,
} from '@tabler/icons-react';
import { notify } from '@/lib/notifications';
import { getBrowserGatewayClient } from '@/lib/client/browserGatewayClient';
import { useDiscoveredFunctions } from '@/hooks/useDiscoveredFunctions';
import { getErrorStatusCode, isConduitError } from '@/lib/conduit-common';
import {
  FunctionConfigurationDto,
  getExecutionStateBadgeColor,
} from '@/app/functions/types';
import type { FunctionExecutionResponse } from '@/lib/gateway-api/types';
import { formatCost, formatDuration } from '@/lib/utils/formatters';

interface TestFunctionModalProps {
  opened: boolean;
  onClose: () => void;
  configuration: FunctionConfigurationDto;
}

const validateJson = (value: string) => {
  if (!value || value.trim() === '') {
    return null; // Empty is okay for optional fields
  }

  try {
    JSON.parse(value);
    return null;
  } catch {
    return 'Must be valid JSON';
  }
};

const validateParameters = (value: string) => {
  if (!value || value.trim() === '') {
    return 'Parameters are required';
  }

  try {
    const parsed: unknown = JSON.parse(value);
    if (typeof parsed !== 'object' || parsed === null || Array.isArray(parsed)) {
      return 'Parameters must be a JSON object';
    }
    return null;
  } catch {
    return 'Must be valid JSON';
  }
};

function getStateIcon(state: string): React.ReactNode {
  if (state.toLowerCase() === 'completed') return <IconCheck size={16} />;
  if (state.toLowerCase() === 'failed') return <IconX size={16} />;
  return null;
}

export function TestFunctionModal({ opened, onClose, configuration }: TestFunctionModalProps) {
  const [isLoading, setIsLoading] = useState(false);
  const [testResult, setTestResult] = useState<FunctionExecutionResponse | null>(null);
  const [activeTab, setActiveTab] = useState<string>('parameters');
  const grants = useDiscoveredFunctions(opened && configuration.isEnabled);
  const granted = configuration.isEnabled && grants.isSuccess && grants.data.some(item => item.id === configuration.id);
  const schema = useQuery({
    queryKey: ['gateway-function-parameters', configuration.id],
    queryFn: async () => (await getBrowserGatewayClient()).discovery.getFunctionParameters(configuration.id),
    enabled: opened && granted,
    retry: false,
    gcTime: 0,
  });
  const denied = (grants.isSuccess && !granted) || [403, 404].includes(getErrorStatusCode(schema.error) ?? 0);
  const checking = grants.isFetching || (granted && schema.isFetching);
  const canTest = granted && schema.isSuccess && !checking;

  const form = useForm({
    initialValues: {
      parameters: '{}',
      metadata: '{}',
      idempotencyKey: '',
    },
    validate: {
      parameters: validateParameters,
      metadata: validateJson,
    },
  });

  const { setFieldValue, isDirty } = form;
  useEffect(() => {
    if (!opened || !canTest || isDirty('parameters')) return;
    const example = schema.data.exampleRequest ?? schema.data.parameterSchema?.example;
    if (example) setFieldValue('parameters', JSON.stringify(example, null, 2));
  }, [opened, canTest, schema.data, isDirty, setFieldValue]);

  const handleTest = async (values: typeof form.values) => {
    if (!canTest || isLoading || testResult) return;
    setIsLoading(true);
    setTestResult(null);

    try {
      // Get the Gateway API client with ephemeral key
      const coreClient = await getBrowserGatewayClient();

      // Parse parameters and metadata
      const parameters = JSON.parse(values.parameters) as Record<string, unknown>;
      const metadata = values.metadata ? JSON.parse(values.metadata) as Record<string, unknown> : undefined;

      // Execute the function
      const response = await coreClient.functions.execute({
        function_configuration_id: configuration.id,
        parameters,
        metadata,
      }, values.idempotencyKey.trim() || undefined);

      setTestResult(response);

      // Auto-switch to result tab
      setActiveTab('result');

      // Show success notification
      if (response.status.toLowerCase() === 'completed') {
        notify.success(`Execution completed in ${formatDuration(response.durationMs ?? 0)}`, 'Function executed');
      } else {
        notify.warning(`Execution completed in ${formatDuration(response.durationMs ?? 0)}`, 'Function executed');
      }
    } catch (error) {
      const errorMessage = error instanceof Error ? error.message : 'Failed to execute function';
      const status = getErrorStatusCode(error);
      const executionId = isConduitError(error) ? error.context?.executionId : undefined;
      if (status === 403 || status === 404) void grants.refetch();
      setTestResult({
        id: typeof executionId === 'string' ? executionId : '',
        functionId: configuration.id,
        status: status === 409 ? 'conflict' : 'failed',
        error: errorMessage,
        createdAt: new Date().toISOString(),
        cost: { currency: 'USD' },
      });

      // Auto-switch to result tab
      setActiveTab('result');

      if (status !== 409) notify.error(new Error(errorMessage));
    } finally {
      setIsLoading(false);
    }
  };

  const handleTestAgain = () => {
    // A new test must not silently replay the previous execution.
    form.setFieldValue('idempotencyKey', '');
    setTestResult(null);
    setActiveTab('parameters');
  };

  const handleClose = () => {
    form.reset();
    setTestResult(null);
    setActiveTab('parameters');
    onClose();
  };

  const accessMessage = () => {
    if (!configuration.isEnabled) return <Alert color="yellow">This function is disabled. Enable it before testing.</Alert>;
    if (checking) return <Text size="sm">Checking function access…</Text>;
    if (denied) {
      return (
        <Alert color="yellow">
          The WebAdmin key cannot use this configuration. Grant access to this function in{' '}
          <Link href="/virtualkeys">Virtual Keys</Link> and confirm it is enabled.
        </Alert>
      );
    }
    if (grants.isError || schema.isError) {
      return (
        <Alert color="red">
          Could not verify function access or load the parameter schema.{' '}
          <Button variant="subtle" onClick={() => void (grants.isError ? grants.refetch() : schema.refetch())}>Retry</Button>
        </Alert>
      );
    }
    return null;
  };

  return (
    <Modal
      opened={opened}
      onClose={handleClose}
      title={`Test Function: ${configuration.configurationName}`}
      size="xl"
    >
      <form onSubmit={form.onSubmit(handleTest)}>
        {accessMessage()}
        <Tabs value={activeTab} onChange={(value) => setActiveTab(value ?? 'parameters')}>
          <Tabs.List>
            <Tabs.Tab value="parameters">Parameters</Tabs.Tab>
            <Tabs.Tab value="advanced">Advanced</Tabs.Tab>
            <Tabs.Tab value="result" disabled={!testResult}>
              Result
            </Tabs.Tab>
          </Tabs.List>

          <Tabs.Panel value="parameters" pt="md">
            <Stack gap="md">
              <Alert icon={<IconInfoCircle size={16} />} color="blue" variant="light">
                <Text size="sm">
                  Provide the parameters required by this function. The format depends on the
                  provider type ({configuration.providerType}).
                </Text>
              </Alert>

              <JsonInput
                label="Function Parameters"
                placeholder='{\n  "query": "example search",\n  "numResults": 5\n}'
                required
                minRows={8}
                maxRows={15}
                formatOnBlur
                autosize
                {...form.getInputProps('parameters')}
              />
            </Stack>
          </Tabs.Panel>

          <Tabs.Panel value="advanced" pt="md">
            <Stack gap="md">
              <Text size="sm" c="dimmed">
                Optional settings for advanced use cases
              </Text>

              <JsonInput
                label="Metadata"
                description="Optional metadata to associate with the execution"
                placeholder='{}'
                minRows={4}
                maxRows={8}
                formatOnBlur
                autosize
                {...form.getInputProps('metadata')}
              />

              <TextInput
                label="Idempotency Key"
                description="Optional key to prevent duplicate executions"
                placeholder="unique-key-123"
                {...form.getInputProps('idempotencyKey')}
              />
            </Stack>
          </Tabs.Panel>

          <Tabs.Panel value="result" pt="md">
            {isLoading && (
              <Stack align="center" py="xl">
                <Loader size="lg" />
                <Text c="dimmed">Executing function...</Text>
              </Stack>
            )}
            {!isLoading && testResult && (
              <Stack gap="md">
                <Group justify="space-between">
                  <Badge
                    color={getExecutionStateBadgeColor(testResult.status)}
                    variant="filled"
                    size="lg"
                    leftSection={getStateIcon(testResult.status)}
                  >
                    {testResult.status}
                  </Badge>
                  {testResult.durationMs !== null && testResult.durationMs !== undefined && (
                    <Text size="sm" c="dimmed">
                      Duration: {formatDuration(testResult.durationMs)}
                    </Text>
                  )}
                </Group>

                {testResult.error && (
                  <Alert icon={<IconAlertCircle size={16} />} color={testResult.status === 'conflict' ? 'orange' : 'red'} variant="filled">
                    <Text size="sm" fw={500}>
                      {testResult.status === 'conflict' ? 'Check the existing execution before submitting another test.' : 'Error'}
                    </Text>
                    <Text size="sm">{testResult.error}</Text>
                  </Alert>
                )}

                {testResult.output && (
                  <div>
                    <Text size="sm" fw={500} mb="xs">
                      Response Data:
                    </Text>
                    <Code block style={{ maxHeight: '400px', overflow: 'auto' }}>
                      {JSON.stringify(testResult.output, null, 2)}
                    </Code>
                  </div>
                )}

                <Card withBorder p="md">
                  <Text size="sm" fw={500} mb="sm">
                    Execution Details
                  </Text>
                  <Grid>
                    {testResult.id && (
                      <>
                        <Grid.Col span={4}>
                          <Text size="xs" c="dimmed">
                            Execution ID:
                          </Text>
                        </Grid.Col>
                        <Grid.Col span={8}>
                          <Text size="xs" style={{ fontFamily: 'monospace' }}>
                            {testResult.id}
                          </Text>
                        </Grid.Col>
                      </>
                    )}
                    {testResult.startedAt && (
                      <>
                        <Grid.Col span={4}>
                          <Text size="xs" c="dimmed">
                            Started:
                          </Text>
                        </Grid.Col>
                        <Grid.Col span={8}>
                          <Text size="xs">
                            {new Date(testResult.startedAt).toLocaleString()}
                          </Text>
                        </Grid.Col>
                      </>
                    )}
                    {testResult.completedAt && (
                      <>
                        <Grid.Col span={4}>
                          <Text size="xs" c="dimmed">
                            Completed:
                          </Text>
                        </Grid.Col>
                        <Grid.Col span={8}>
                          <Text size="xs">
                            {new Date(testResult.completedAt).toLocaleString()}
                          </Text>
                        </Grid.Col>
                      </>
                    )}
                    {testResult.cost.estimated !== null && testResult.cost.estimated !== undefined && (
                      <>
                        <Grid.Col span={4}>
                          <Text size="xs" c="dimmed">
                            Estimated Cost:
                          </Text>
                        </Grid.Col>
                        <Grid.Col span={8}>
                          <Text size="xs">{formatCost(testResult.cost.estimated)}</Text>
                        </Grid.Col>
                      </>
                    )}
                    {testResult.cost.actual !== null && testResult.cost.actual !== undefined && (
                      <>
                        <Grid.Col span={4}>
                          <Text size="xs" c="dimmed">
                            Actual Cost:
                          </Text>
                        </Grid.Col>
                        <Grid.Col span={8}>
                          <Text size="xs">{formatCost(testResult.cost.actual)}</Text>
                        </Grid.Col>
                      </>
                    )}
                  </Grid>
                </Card>
              </Stack>
            )}
          </Tabs.Panel>
        </Tabs>

        <Group justify="flex-end" mt="xl">
          {testResult ? (
            <>
              <Button variant="default" onClick={handleClose}>
                Close
              </Button>
              <Button onClick={handleTestAgain}>Test Again</Button>
            </>
          ) : (
            <>
              <Button variant="default" onClick={handleClose}>
                Cancel
              </Button>
              <Button type="submit" loading={isLoading} disabled={!canTest}>
                Test Function
              </Button>
            </>
          )}
        </Group>
      </form>
    </Modal>
  );
}
