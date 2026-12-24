import { MantineProvider } from '@mantine/core';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { withAdminClient } from '@/lib/client/adminClient';
import RetentionPoliciesContent from './RetentionPoliciesContent';

jest.mock('@/lib/client/adminClient', () => ({ withAdminClient: jest.fn() }));
jest.mock('@/lib/notifications', () => ({ notify: { success: jest.fn(), error: jest.fn() } }));

const policy = {
  id: 2, name: 'Short retention', isActive: true, virtualKeyGroupCount: 1,
  positiveBalanceRetentionDays: 14, zeroBalanceRetentionDays: 5, negativeBalanceRetentionDays: 1,
  softDeleteGracePeriodDays: 7, respectRecentAccess: true, recentAccessWindowDays: 3,
  quotaExceededBehavior: 'reject', isDefault: false,
};
async function setup(overrides = {}) {
  const assignRetentionPolicyToGroup = jest.fn().mockResolvedValue(undefined);
  const deleteRetentionPolicy = jest.fn().mockResolvedValue(undefined);
  const getRetentionPolicy = jest.fn().mockResolvedValue({ ...policy, virtualKeyGroups: [{ id: 7 }] });
  jest.mocked(withAdminClient).mockImplementation(callback => callback({
    media: {
      getRetentionPolicies: async () => [{ ...policy, ...overrides }, { ...policy, id: 3, name: 'Long retention' }, { ...policy, id: 4, name: 'Inactive', isActive: false }],
      getCleanupServiceStatus: async () => ({ isPublicMediaBaseUrlConfigured: false }),
      getRetentionPolicy, assignRetentionPolicyToGroup, deleteRetentionPolicy,
    },
  } as never));
  render(<MantineProvider env="test"><RetentionPoliciesContent /></MantineProvider>);
  const actions = await screen.findByRole('button', { name: 'Actions for Short retention' });
  return { actions, assignRetentionPolicyToGroup, getRetentionPolicy, deleteRetentionPolicy };
}

it('explains that policies are created active', async () => {
  await setup();
  fireEvent.click(screen.getByRole('button', { name: 'Create Policy' }));
  expect(await screen.findByText('New policies are active when created.')).toBeVisible();
  expect(screen.queryByRole('switch', { name: /^Active/ })).toBeNull();
});

it.each([
  { isDefault: true, virtualKeyGroupCount: 0 },
  { isDefault: false, virtualKeyGroupCount: 1 },
])('requires reassignment before deactivating %j', async overrides => {
  const { actions } = await setup(overrides);
  fireEvent.click(actions);
  fireEvent.click(await screen.findByText('Edit'));
  expect(await screen.findByRole('switch', { name: /^Active/ })).toBeDisabled();
});

it('offers Active when editing an unused policy', async () => {
  const { actions } = await setup({ virtualKeyGroupCount: 0 });
  fireEvent.click(actions);
  fireEvent.click(await screen.findByText('Edit'));
  expect(await screen.findByRole('switch', { name: /^Active/ })).toBeChecked();
  expect(screen.getByRole('switch', { name: /^Active/ })).toBeEnabled();
});

it('requires reassignment and a separate delete after verifying the new group list', async () => {
  const { actions, assignRetentionPolicyToGroup, getRetentionPolicy, deleteRetentionPolicy } = await setup();
  fireEvent.click(actions);
  fireEvent.click(await screen.findByText('Reassign or delete'));
  const input = await screen.findByLabelText('Replacement policy');
  expect(screen.getByRole('button', { name: 'Delete policy' })).toBeDisabled();
  expect(screen.queryByRole('option', { name: 'Inactive' })).toBeNull();
  fireEvent.change(input, { target: { value: '3' } });
  getRetentionPolicy.mockResolvedValue({ ...policy, virtualKeyGroups: [] });
  fireEvent.click(screen.getByRole('button', { name: 'Move group #7 to Long retention' }));
  expect(await screen.findByText(/No groups are assigned/)).toBeVisible();
  expect(assignRetentionPolicyToGroup).toHaveBeenCalledWith(3, 7);
  expect(deleteRetentionPolicy).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('button', { name: 'Delete policy' }));
  await waitFor(() => expect(deleteRetentionPolicy).toHaveBeenCalledWith(2));
});
