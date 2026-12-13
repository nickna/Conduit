import { MantineProvider } from '@mantine/core';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';

import { withAdminClient } from '@/lib/client/adminClient';

import MediaCleanupStatusContent from './MediaCleanupStatusContent';

jest.mock('@/lib/client/adminClient', () => ({ withAdminClient: jest.fn() }));
jest.mock('@/lib/notifications', () => ({ notify: { success: jest.fn(), error: jest.fn() } }));

async function renderCleanup(minimum: number, maximum: number) {
  const status = {
    simpleRetentionMinimumDays: minimum,
    simpleRetentionMaximumDays: maximum,
    simpleRetentionOverrideDays: null as number | null,
    operationStatuses: [],
    monthlyDeleteCount: 0,
    monthlyDeleteBudget: 100,
    monthlyDeleteBudgetRemaining: 100,
    monthlyBudgetUsedPercent: 0,
    budgetAlertThresholdPercent: 90,
    untrackedObjectCount: 0,
    untrackedBytes: 0,
    lastRunFilesDeleted: 0,
    lastRunBytesFreed: 0,
    lastRunDurationSeconds: null,
    maxRecordsPerRun: 100,
  };
  const save = jest.fn((days: number | null) => {
    status.simpleRetentionOverrideDays = days;
    return Promise.resolve({ retentionDays: days, isOverrideActive: days !== null });
  });
  jest.mocked(withAdminClient).mockImplementation(callback => callback({
    media: {
      getCleanupServiceStatus: () => Promise.resolve({ ...status }),
      setSimpleRetentionOverride: save,
    },
  } as never));
  render(<MantineProvider><MediaCleanupStatusContent /></MantineProvider>);
  const input = await screen.findByLabelText('Retention Days');
  const submit = screen.getByRole('button', { name: 'Save' });
  return { input, submit, save };
}

it('keeps out-of-range drafts inactive and never clamps them into a deletion policy', async () => {
  const { input, submit, save } = await renderCleanup(1, 365);
  for (const days of ['366', '400', '3650']) {
    fireEvent.change(input, { target: { value: days } });
    fireEvent.blur(input);
    expect(input).toHaveValue(days);
    expect(submit).toBeDisabled();
    expect(screen.getByText('Using Policies')).toBeInTheDocument();
  }
  expect(save).not.toHaveBeenCalled();

  fireEvent.change(input, { target: { value: '365' } });
  expect(screen.getByText('Using Policies')).toBeInTheDocument();
  fireEvent.click(submit);
  expect(await screen.findByText('Override Active')).toBeInTheDocument();
  expect(save).toHaveBeenCalledWith(365);

  fireEvent.click(screen.getByRole('button', { name: 'Clear Override' }));
  fireEvent.click(submit);
  await waitFor(() => expect(screen.getByText('Using Policies')).toBeInTheDocument());
  expect(save).toHaveBeenLastCalledWith(null);
});

it('uses both limits reported by Admin', async () => {
  const { input, submit } = await renderCleanup(3, 15);
  for (const days of ['2', '16', '3.5']) {
    fireEvent.change(input, { target: { value: days } });
    expect(submit).toBeDisabled();
  }
  fireEvent.change(input, { target: { value: '15' } });
  expect(submit).toBeEnabled();
});
