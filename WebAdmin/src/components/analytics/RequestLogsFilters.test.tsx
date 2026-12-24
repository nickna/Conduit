import { fireEvent, render, screen } from '@testing-library/react';
import { MantineProvider } from '@mantine/core';
import type { RequestLogFormFilters } from '@/hooks/useRequestLogs';
import { RequestLogsFilters } from './RequestLogsFilters';

it('uses a status range and refreshes relative dates while preserving custom dates', () => {
  const changed = jest.fn<void, [RequestLogFormFilters]>();
  const refresh = jest.fn();
  const filters = { startDate: new Date('2020-01-01'), endDate: new Date('2020-01-08'), model: 'chat' };
  render(<MantineProvider env="test"><RequestLogsFilters filters={filters} models={['chat']}
    virtualKeys={[]} onFiltersChange={changed} onRefresh={refresh} /></MantineProvider>);
  fireEvent.click(screen.getByPlaceholderText('All statuses'));
  fireEvent.click(screen.getByRole('option', { name: 'Error (4xx/5xx)' }));
  expect(changed).toHaveBeenLastCalledWith({ ...filters, statusGroup: 'error', status: undefined });
  const before = Date.now();
  fireEvent.click(screen.getByText('Refresh'));
  expect(changed.mock.calls[1][0].endDate?.getTime()).toBeGreaterThanOrEqual(before);
  expect(changed.mock.calls[1][0].model).toBe('chat');
  expect(refresh).not.toHaveBeenCalled();
  fireEvent.click(screen.getByText('Custom'));
  fireEvent.click(screen.getByText('Refresh'));
  expect(refresh).toHaveBeenCalledTimes(1);
});
