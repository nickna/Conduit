import { MantineProvider } from '@mantine/core';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, within } from '@testing-library/react';

import FunctionCostsPage from './page';
import type { CreateFunctionCostDto } from '../types';

const mockCreate = jest.fn<Promise<unknown>, [CreateFunctionCostDto]>();
const mockEffective = jest.fn();
const mockClient = {
  functionCosts: { list: async () => [], create: mockCreate, getByConfiguration: mockEffective },
  functionConfigurations: { list: async () => [
    { id: 1, configurationName: 'Lookup', providerType: 'exa', purpose: 'search' },
    { id: 2, configurationName: 'Other', providerType: 'tavily', purpose: 'search' },
  ] },
};
jest.mock('@/lib/client/adminClient', () => ({
  useAdminClient: () => ({
    executeWithAdmin: (operation: (client: typeof mockClient) => Promise<unknown>) => operation(mockClient),
  }),
}));
jest.mock('@/lib/notifications', () => ({ notify: { success: jest.fn() } }));

it('assigns a flat price and separately reads the winning price for the selected configuration', async () => {
  mockCreate.mockImplementationOnce(async data => ({ ...data, id: 9 }));
  mockEffective.mockResolvedValueOnce({
    id: 4, costName: 'Higher priority', pricingModel: 'flatRate', costPerExecution: 0.5, priority: 10,
  });
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MantineProvider env="test"><FunctionCostsPage /></MantineProvider>
    </QueryClientProvider>,
  );
  fireEvent.click(screen.getByRole('button', { name: 'Create Cost' }));
  const dialog = within(await screen.findByRole('dialog'));
  fireEvent.change(dialog.getByLabelText(/Cost Name/), { target: { value: 'Standard' } });
  fireEvent.change(dialog.getByLabelText(/USD per execution/), { target: { value: '0.01234567' } });
  fireEvent.click(dialog.getByRole('combobox', { name: 'Assigned functions' }));
  fireEvent.click(await dialog.findByRole('option', { name: 'Lookup (#1)' }));
  fireEvent.click(dialog.getByRole('button', { name: 'Create' }));
  expect(await screen.findByText(/Higher priority · \$0.5 per execution/)).toBeInTheDocument();
  expect(mockCreate).toHaveBeenCalledWith(expect.objectContaining({
    costName: 'Standard', functionConfigurationIds: [1], costPerExecution: 0.01234567, pricingModel: 'flatRate',
  }));
  expect(mockEffective).toHaveBeenCalledWith(1, expect.anything());
});
