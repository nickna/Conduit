'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import Link from 'next/link';
import { useParams } from 'next/navigation';
import {
  Stack,
  Alert,
  Title,
  Text,
  Card,
  Group,
  Button,
  Table,
  Badge,
  ActionIcon,
  LoadingOverlay,
  Anchor,
  Switch,
} from '@mantine/core';
import { useDisclosure } from '@mantine/hooks';
import { IconPlus, IconTrash, IconArrowLeft } from '@tabler/icons-react';

import { useSecurityApi } from '@/hooks/useSecurityApi';
import { withAdminClient } from '@/lib/client/adminClient';
import type { CreateIpFilterDto, IpFilterDto } from '@/lib/admin-api';
import { IpRuleModal } from '@/components/ip-filtering/IpRuleModal';
import { notify } from '@/lib/notifications';

export default function VirtualKeyIpFiltersPage() {
  const params = useParams();
  const rawId = params?.id;
  const virtualKeyId = Number(Array.isArray(rawId) ? rawId[0] : rawId);

  const { getIpRulesForKey, createIpRuleForKey, deleteIpRule, updateIpRule } =
    useSecurityApi();

  const [rules, setRules] = useState<IpFilterDto[]>([]);
  const [enforcement, setEnforcement] = useState<boolean | null>(null);
  const latest = useRef(0);
  const [isLoading, setIsLoading] = useState(true);
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [modalOpened, { open: openModal, close: closeModal }] =
    useDisclosure(false);

  const fetchRules = useCallback(async () => {
    const request = ++latest.current;
    if (!Number.isInteger(virtualKeyId) || virtualKeyId <= 0) {
      setEnforcement(null);
      setIsLoading(false);
      return;
    }
    try {
      setIsLoading(true);
      const [fetched, settings] = await Promise.all([
        getIpRulesForKey(virtualKeyId),
        withAdminClient(client => client.ipFilters.getSettings()),
      ]);
      if (request !== latest.current) return;
      setRules(fetched);
      setEnforcement(settings.isEnabled);
    } catch {
      if (request !== latest.current) return;
      setRules([]);
      setEnforcement(null);
      notify.error('Failed to load IP filters for this key');
    } finally {
      if (request === latest.current) setIsLoading(false);
    }
  }, [virtualKeyId, getIpRulesForKey]);

  useEffect(() => {
    void fetchRules();
  }, [fetchRules]);

  const handleAdd = async (values: CreateIpFilterDto) => {
    setIsSubmitting(true);
    try {
      await createIpRuleForKey(virtualKeyId, values);
      closeModal();
      await fetchRules();
    } finally {
      setIsSubmitting(false);
    }
  };

  const handleDelete = async (id: number) => {
    await deleteIpRule(id);
    await fetchRules();
  };

  const handleToggle = async (rule: IpFilterDto) => {
    await updateIpRule(rule.id, {
      isEnabled: !rule.isEnabled,
    });
    await fetchRules();
  };

  return (
    <>
      <Stack gap="xl">
        <Card shadow="sm" p="md" radius="md">
          <Group justify="space-between" align="center">
            <div>
              <Anchor component={Link} href="/virtualkeys" size="sm">
                <Group gap={4} component="span">
                  <IconArrowLeft size={14} /> Back to Virtual Keys
                </Group>
              </Anchor>
              <Title order={2} mt={4}>
                Per-Key IP Filters
              </Title>
              <Text size="sm" c="dimmed">
                When IP filtering is enabled, these rules restrict virtual key #{virtualKeyId}
                {' '}in addition to the global policy.
              </Text>
            </div>
            <Button leftSection={<IconPlus size={16} />} onClick={openModal} disabled={isLoading || enforcement === null}>
              Add Rule
            </Button>
          </Group>
        </Card>

        {!isLoading && enforcement === false && (
          <Alert color="yellow">
            Per-key rules are inactive while IP filtering is disabled.{' '}
            <Anchor component={Link} href="/ip-filtering">Review the global policy</Anchor>
          </Alert>
        )}
        {!isLoading && enforcement === null ? (
          <Alert color="red" title="IP policy unavailable">
            The policy or key rules could not be verified.
            <Button variant="subtle" onClick={() => void fetchRules()}>Retry</Button>
          </Alert>
        ) : (
        <Card shadow="sm" p={0} radius="md" withBorder>
          <div style={{ position: 'relative', minHeight: 200 }}>
            <LoadingOverlay
              visible={isLoading}
              overlayProps={{ radius: 'sm', blur: 2 }}
            />
            <Table verticalSpacing="sm">
              <Table.Thead>
                <Table.Tr>
                  <Table.Th>IP / CIDR</Table.Th>
                  <Table.Th>Action</Table.Th>
                  <Table.Th>Description</Table.Th>
                  <Table.Th>Enabled</Table.Th>
                  <Table.Th />
                </Table.Tr>
              </Table.Thead>
              <Table.Tbody>
                {rules.length === 0 && !isLoading && (
                  <Table.Tr>
                    <Table.Td colSpan={5}>
                      <Text c="dimmed" ta="center" py="md">
                        No per-key IP filters configured.
                      </Text>
                    </Table.Td>
                  </Table.Tr>
                )}
                {rules.map((rule) => (
                  <Table.Tr key={rule.id}>
                    <Table.Td>{rule.ipAddressOrCidr}</Table.Td>
                    <Table.Td>
                      <Badge color={rule.filterType === 'whitelist' ? 'green' : 'red'}>
                        {rule.filterType === 'whitelist' ? 'Allow' : 'Block'}
                      </Badge>
                    </Table.Td>
                    <Table.Td>{rule.description ?? '—'}</Table.Td>
                    <Table.Td>
                      <Switch
                        checked={rule.isEnabled}
                        onChange={() => void handleToggle(rule)}
                        aria-label="Toggle rule enabled"
                      />
                    </Table.Td>
                    <Table.Td>
                      <ActionIcon
                        color="red"
                        variant="subtle"
                        onClick={() => void handleDelete(rule.id)}
                        aria-label="Delete rule"
                      >
                        <IconTrash size={16} />
                      </ActionIcon>
                    </Table.Td>
                  </Table.Tr>
                ))}
              </Table.Tbody>
            </Table>
          </div>
        </Card>
        )}
      </Stack>

      <IpRuleModal
        opened={modalOpened}
        onClose={closeModal}
        onSubmit={handleAdd}
        isLoading={isSubmitting}
      />
    </>
  );
}
