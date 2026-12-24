import { MantineProvider } from '@mantine/core';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryProvider } from '@/lib/providers/QueryProvider';
import { ConflictError, NotFoundError } from '@/lib/conduit-common';
import { notify } from '@/lib/notifications';
import type { FunctionConfigurationDto } from '@/lib/admin-api';
import { TestFunctionModal } from './TestFunctionModal';

const mockDiscovery = { getFunctions: jest.fn(), getFunctionParameters: jest.fn() };
const mockExecute = jest.fn();
const mockStatus = jest.fn();
jest.mock('@/lib/client/browserGatewayClient', () => ({
  getBrowserGatewayClient: async () => ({ discovery: mockDiscovery, functions: { execute: mockExecute, getExecution: mockStatus } }),
}));
jest.mock('@/lib/notifications', () => ({ notify: { success: jest.fn(), warning: jest.fn(), error: jest.fn() } }));

const configuration: FunctionConfigurationDto = {
  id: 7, configurationName: 'Search', providerType: 'exa', purpose: 'search',
  isEnabled: true, defaultExecutionMode: 'synchronous', createdAt: '', updatedAt: '',
};
function openModal(config = configuration, onClose = jest.fn()) {
  return render(
    <MantineProvider env="test">
      <QueryProvider><TestFunctionModal opened configuration={config} onClose={onClose} /></QueryProvider>
    </MantineProvider>
  );
}

beforeEach(() => {
  jest.clearAllMocks();
  sessionStorage.clear();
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
  fireEvent.click(await screen.findByRole('button', { name: 'Start a new test' }));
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
  }), expect.any(String));
  expect(mockDiscovery.getFunctionParameters).toHaveBeenCalledTimes(1);
  expect(screen.getByRole('button', { name: 'Start a new test' })).toBeDisabled();
  mockStatus.mockResolvedValue({ id: 'exec_77', status: 'completed', functionId: 7, cost: { currency: 'USD' } });
  fireEvent.click(screen.getByRole('button', { name: 'Check status' }));
  expect(await screen.findByText('completed')).toBeInTheDocument();
  expect(mockStatus).toHaveBeenCalledWith('exec_77');
  expect(mockExecute).toHaveBeenCalledTimes(1);
  expect(sessionStorage.getItem('function-test:7')).toBeNull();
});

it('retains only the operation identifiers across modal remount and checks status without a second POST', async () => {
  mockExecute.mockRejectedValueOnce(new Error('Connection lost'));
  const first = openModal();
  const submit = screen.getByRole('button', { name: 'Test Function' });
  await waitFor(() => expect(submit).toBeEnabled());
  fireEvent.click(screen.getByRole('tab', { name: 'Advanced' }));
  fireEvent.change(screen.getByLabelText('Idempotency Key'), { target: { value: 'test-operation' } });
  fireEvent.click(submit);
  expect(await screen.findByText('test-operation')).toBeInTheDocument();
  expect(JSON.parse(sessionStorage.getItem('function-test:7') ?? '{}')).toEqual({ key: 'test-operation', id: '' });
  first.unmount();
  openModal();
  expect(await screen.findByText('test-operation')).toBeInTheDocument();
  expect(screen.getByRole('button', { name: 'Check status' })).toBeDisabled();
  fireEvent.change(screen.getByLabelText('Original execution ID'), { target: { value: 'exec_7' } });
  mockStatus.mockResolvedValueOnce({ id: 'exec_7', status: 'running', functionId: 7, cost: { currency: 'USD' } });
  fireEvent.click(screen.getByRole('button', { name: 'Check status' }));
  expect(await screen.findByText('running')).toBeInTheDocument();
  expect(screen.getByRole('button', { name: 'Start a new test' })).toBeDisabled();
  expect(mockExecute).toHaveBeenCalledTimes(1);
});

it('records the key before dispatch and prevents closing or submitting again while a test is in flight', async () => {
  let resolveExecution!: (result: object) => void;
  const pending = new Promise(resolve => { resolveExecution = resolve; });
  mockExecute.mockReturnValueOnce(pending);
  const onClose = jest.fn();
  openModal(configuration, onClose);
  const submit = screen.getByRole('button', { name: 'Test Function' });
  await waitFor(() => expect(submit).toBeEnabled());
  fireEvent.click(submit);
  await waitFor(() => expect(mockExecute).toHaveBeenCalledTimes(1));
  fireEvent.click(screen.getByRole('tab', { name: 'Advanced' }));
  const key = screen.getByLabelText<HTMLInputElement>('Idempotency Key').value;
  expect(key).toBeTruthy();
  expect(mockExecute).toHaveBeenCalledWith(expect.anything(), key);
  expect(sessionStorage.getItem('function-test:7')).toBe(JSON.stringify({ key, id: '' }));
  expect(screen.getByRole('button', { name: 'Cancel' })).toBeDisabled();
  fireEvent.keyDown(submit, { key: 'Escape' });
  fireEvent.click(submit);
  expect(onClose).not.toHaveBeenCalled();
  resolveExecution({ id: 'exec_7', functionId: 7, status: 'running', cost: { currency: 'USD' } });
  expect(await screen.findByText('running')).toBeInTheDocument();
  expect(mockExecute).toHaveBeenCalledTimes(1);
  expect(JSON.parse(sessionStorage.getItem('function-test:7') ?? '{}')).toMatchObject({ id: 'exec_7' });
});

it('keeps the original recovery record if a lookup belongs to a different configuration', async () => {
  const recovery = JSON.stringify({ key: 'original-operation', id: '' });
  sessionStorage.setItem('function-test:7', recovery);
  mockStatus.mockResolvedValueOnce({ id: 'exec_8', functionId: 8, status: 'completed', cost: { currency: 'USD' } });
  openModal();
  fireEvent.change(await screen.findByLabelText('Original execution ID'), { target: { value: 'exec_8' } });
  fireEvent.click(screen.getByRole('button', { name: 'Check status' }));
  await waitFor(() => expect(notify.warning).toHaveBeenCalledWith('This execution belongs to a different test.'));
  expect(sessionStorage.getItem('function-test:7')).toBe(recovery);
  expect(screen.getByRole('button', { name: 'Start a new test' })).toBeDisabled();
  expect(mockExecute).not.toHaveBeenCalled();
});
