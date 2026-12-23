'use client';

import { useState } from 'react';
import { Alert, Button, Card, Group, Loader, Stack, Switch, Text, Title } from '@mantine/core';
import { modals } from '@mantine/modals';
import type { IpFilterDto, IpFilterSettingsDto } from '@/lib/admin-api';
import { withAdminClient } from '@/lib/client/adminClient';
import { notify } from '@/lib/notifications';

interface IpFilterPolicyBannerProps {
  rules: IpFilterDto[];
  settings: IpFilterSettingsDto | null;
  isLoading: boolean;
  reload: () => Promise<void>;
}

function describePolicy(settings: IpFilterSettingsDto, rules: IpFilterDto[]) {
  if (!settings.isEnabled) return 'IP filtering is disabled. Global and per-key IP rules are inactive.';
  if (rules.some(rule => rule.isEnabled && rule.filterType === 'whitelist')) {
    return 'Only IPs matching an enabled allow rule pass the global rules. Block rules take priority.';
  }
  return settings.defaultAllow
    ? 'The global policy allows requests unless they match an enabled block rule.'
    : 'The global policy denies every request because there are no enabled allow rules.';
}

export function IpFilterPolicyBanner({ rules, settings, isLoading, reload }: IpFilterPolicyBannerProps) {
  if (isLoading) return <Loader aria-label="Loading IP policy" />;
  if (!settings) {
    return (
      <Alert color="red" title="IP policy unavailable">
        The saved policy or rules could not be verified.
        <Button variant="subtle" onClick={() => void reload()}>Retry</Button>
      </Alert>
    );
  }
  return <PolicyEditor settings={settings} rules={rules} reload={reload} />;
}

function PolicyEditor({ settings, rules, reload }: Pick<IpFilterPolicyBannerProps, 'rules' | 'reload'> & { settings: IpFilterSettingsDto }) {
  const [enabled, setEnabled] = useState(settings.isEnabled);
  const [defaultAllow, setDefaultAllow] = useState(settings.defaultAllow);
  const [saving, setSaving] = useState(false);
  const changed = enabled !== settings.isEnabled || defaultAllow !== settings.defaultAllow;
  const draft = { ...settings, isEnabled: enabled, defaultAllow };

  const save = async () => {
    setSaving(true);
    try {
      // Admin replaces every policy field. Preserve deployment-specific values.
      const current = await withAdminClient(client => client.ipFilters.getSettings());
      if (current.isEnabled !== settings.isEnabled || current.defaultAllow !== settings.defaultAllow) {
        notify.warning('IP policy changed since you opened this page. Review it again.');
        return;
      }
      await withAdminClient(client => client.ipFilters.updateSettings({
        ...current,
        isEnabled: enabled,
        defaultAllow,
      }));
      notify.success('IP policy saved');
    } catch (error) {
      notify.error(error, 'Could not save IP policy');
    } finally {
      setSaving(false);
      await reload();
    }
  };

  const confirm = () => modals.openConfirmModal({
    title: 'Change IP filtering across all virtual keys?',
    children: (
      <Stack>
        <Text>{describePolicy(draft, rules)}</Text>
        <Text>When there are no enabled allow rules, the default will be {defaultAllow ? 'allow' : 'deny'}.</Text>
      </Stack>
    ),
    labels: { confirm: 'Apply IP policy', cancel: 'Cancel' },
    confirmProps: { color: 'orange' },
    onConfirm: () => void save(),
  });

  return (
    <Card withBorder>
      <Stack gap="sm">
        <Title order={3}>Global IP policy</Title>
        <Alert color={settings.isEnabled ? 'blue' : 'yellow'} title="Saved policy">
          {describePolicy(settings, rules)}
        </Alert>
        <Text size="sm" c="dimmed">
          Gateway deployment settings can affect private IPs and excluded paths. Individual keys may have additional rules.
        </Text>
        <Switch label="Enable IP filtering" checked={enabled} disabled={saving}
          onChange={event => setEnabled(event.currentTarget.checked)} />
        <Switch label="Allow unmatched IPs when no allow rules are enabled" checked={defaultAllow} disabled={saving}
          onChange={event => setDefaultAllow(event.currentTarget.checked)} />
        <Group justify="flex-end">
          <Button onClick={confirm} disabled={!changed} loading={saving}>Save IP policy</Button>
        </Group>
      </Stack>
    </Card>
  );
}
