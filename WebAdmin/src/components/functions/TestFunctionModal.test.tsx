import { MantineProvider } from '@mantine/core';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryProvider } from '@/lib/providers/QueryProvider';
import { ConflictError, NotFoundError } from '@/lib/conduit-common';
import type { FunctionConfigurationDto } from '@/lib/admin-api';
import { TestFunctionModal } from './TestFunctionModal';

const mockDiscovery = { getFunctions: jest.fn(), getFunctionParameters: jest.fn() };
const mockExecute = jest.fn();
jest.mock('@/lib/client/browserGatewayClient', () => ({
  getBrowserGatewayClient: async () => ({ discovery: mockDiscovery, functions: { execute: mockExecute } }),
}));
jest.mock('@/lib/notifications', () => ({ notify: { success: jest.fn(), warning: jest.fn(), error: jest.fn() } }));

const configuration: FunctionConfigurationDto = {
  id: 7, configurationName: 'Search', providerType: 'exa', purpose: 'search',
  isEnabled: true, defaultExecutionMode: 'synchronous', createdAt: '', updatedAt: '',
};
function openModal(config = configuration) {
  render(
    <MantineProvider env="test">
      <QueryProvider><TestFunctionModal opened configuration={config} onClose={jest.fn()} /></QueryProvider>
    </MantineProvider>
  );
}

beforeEach(() => {
  jest.clearAllMocks();
  mockDiscovery.getFunctions.mockResolvedValue([configuration]);
  mockDiscovery.getFunctionParameters.mockResolvedValue({ exampleRequest: { query: 'sample' } });
});

it('does not request a hidden schema or execute without a grant', async () => {
  mockDiscovery.getFunctions.mockResolvedValue([]);
  openModal();
  expect(await screen.findByText(/Grant access to this function/)).toBeInTheDocument();
  const submit = screen.getByRole('button', { name: 'Test Function' });
  expect(submit).toBeDisabled();
  const form = submit.closest('form');
  if (!form) throw new Error('Test form is missing');
  fireEvent.submit(form);
  expect(mockDiscovery.getFunctionParameters).not.toHaveBeenCalled();
  expect(mockExecute).not.toHaveBeenCalled();
});

it('does not run discovery for disabled configurations', () => {
  openModal({ ...configuration, isEnabled: false });
  expect(screen.getByText(/This function is disabled/)).toBeInTheDocument();
  expect(screen.getByRole('button', { name: 'Test Function' })).toBeDisabled();
  expect(mockDiscovery.getFunctions).not.toHaveBeenCalled();
});

it('blocks execution if the grant was revoked before schema lookup', async () => {
  mockDiscovery.getFunctionParameters.mockRejectedValue(new NotFoundError());
  openModal();
  expect(await screen.findByText(/Grant access to this function/)).toBeInTheDocument();
  expect(screen.getByRole('button', { name: 'Test Function' })).toBeDisabled();
});

it('resets the optional idempotency key before testing again', async () => {
  mockExecute.mockResolvedValue({ id: 'exec_1', status: 'completed', functionId: 7, createdAt: '2026-01-01', cost: { currency: 'USD' } });
  openModal();
  const submit = screen.getByRole('button', { name: 'Test Function' });
  await waitFor(() => expect(submit).toBeEnabled());
  fireEvent.click(screen.getByRole('tab', { name: 'Advanced' }));
  fireEvent.change(screen.getByLabelText('Idempotency Key'), { target: { value: 'one' } });
  fireEvent.click(submit);
  fireEvent.click(await screen.findByRole('button', { name: 'Test Again' }));
  fireEvent.click(screen.getByRole('tab', { name: 'Advanced' }));
  expect(screen.getByLabelText('Idempotency Key')).toHaveValue('');
  fireEvent.change(screen.getByLabelText('Idempotency Key'), { target: { value: 'two' } });
  fireEvent.click(screen.getByRole('button', { name: 'Test Function' }));
  await waitFor(() => expect(mockExecute).toHaveBeenNthCalledWith(2, expect.anything(), 'two'));
  expect(mockExecute).toHaveBeenNthCalledWith(1, expect.anything(), 'one');
});

it('uses the granted schema and shows a conflicting execution ID without retrying', async () => {
  mockExecute.mockRejectedValue(new ConflictError('Execution may still be running', { executionId: 'exec_77' }));
  openModal();
  const submit = screen.getByRole('button', { name: 'Test Function' });
  await waitFor(() => expect(submit).toBeEnabled());
  fireEvent.click(submit);
  expect(await screen.findByText('exec_77')).toBeInTheDocument();
  expect(screen.getByText('conflict')).toBeInTheDocument();
  expect(mockExecute).toHaveBeenCalledTimes(1);
  expect(mockExecute).toHaveBeenCalledWith(expect.objectContaining({
    function_configuration_id: 7, parameters: { query: 'sample' },
  }), undefined);
  expect(mockDiscovery.getFunctionParameters).toHaveBeenCalledTimes(1);
});
