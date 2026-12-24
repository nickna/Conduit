import { Suspense, type ReactNode } from 'react';
import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MantineProvider } from '@mantine/core';
import { QueryProvider } from '@/lib/providers/QueryProvider';
import EditModelMappingPage from '@/app/model-mappings/edit/[id]/page';
import { CreateModelMappingModal } from './CreateModelMappingModal';

const mockRouter = { push: jest.fn() };
const mockAdmin = {
  models: { list: jest.fn(), getModelProviders: jest.fn() },
  modelMappings: { list: jest.fn(), getById: jest.fn(), create: jest.fn(), update: jest.fn() },
};
jest.mock('next/navigation', () => ({ useRouter: () => mockRouter }));
jest.mock('@/lib/client/adminClient', () => ({
  withAdminClient: (run: (client: typeof mockAdmin) => unknown) => run(mockAdmin),
}));
jest.mock('@/lib/notifications', () => ({ notify: { error: jest.fn(), success: jest.fn() } }));

function Wrapper({ children }: { children: ReactNode }) {
  return <MantineProvider env="test"><QueryProvider><Suspense>{children}</Suspense></QueryProvider></MantineProvider>;
}

async function openEditPage() {
  await act(async () => {
    render(<EditModelMappingPage params={Promise.resolve({ id: '7' })} />, { wrapper: Wrapper });
  });
  return screen.findByLabelText('Provider request options (JSON)');
}

const mapping = {
  id: 7, modelAlias: 'shared-alias', providerModelId: 'provider/shared', providerId: 9,
  modelProviderTypeAssociationId: 42, weight: 1.4, priority: 100, isEnabled: true,
  providerOptions: { route: 'old', provider: { order: ['a'], other: true } },
};

beforeEach(() => {
  jest.clearAllMocks();
  mockAdmin.models.list.mockResolvedValue([{ id: 1, name: 'shared-alias', identifiers: [{ id: 42 }] }]);
  mockAdmin.models.getModelProviders.mockResolvedValue([{
    associationId: 42, identifier: 'provider/shared', provider: 13,
    availableProviders: [{ providerId: 9, providerName: 'Primary', providerType: 'OpenRouter' }],
  }]);
  mockAdmin.modelMappings.list.mockResolvedValue([{ ...mapping, id: 8, providerId: 10 }]);
  mockAdmin.modelMappings.getById.mockResolvedValue(mapping);
  mockAdmin.modelMappings.create.mockResolvedValue(mapping);
  mockAdmin.modelMappings.update.mockResolvedValue(mapping);
});

it('creates a same-alias mapping for a different provider with exact foreign keys and validated options', async () => {
  render(<CreateModelMappingModal isOpen onClose={jest.fn()} />, { wrapper: Wrapper });
  fireEvent.click(screen.getByPlaceholderText('Select a model'));
  fireEvent.click(await screen.findByRole('option', { name: 'shared-alias' }));
  fireEvent.click(await screen.findByRole('radio', { name: /Primary/ }));
  const options = screen.getByLabelText('Provider request options (JSON)');
  const submit = screen.getByRole('button', { name: 'Create Mapping' });
  fireEvent.change(options, { target: { value: '{"stream":true}' } });
  fireEvent.click(submit);
  expect(await screen.findByText(/Remove the reserved field/)).toBeInTheDocument();
  expect(mockAdmin.modelMappings.create).not.toHaveBeenCalled();
  fireEvent.change(options, { target: { value: '{"route":"fallback"}' } });
  fireEvent.click(submit);
  await waitFor(() => expect(mockAdmin.modelMappings.create).toHaveBeenCalledWith({
    modelAlias: 'shared-alias', providerId: 9, providerModelId: 'provider/shared',
    modelProviderTypeAssociationId: 42, priority: 100, weight: 1, isEnabled: true,
    providerOptions: { route: 'fallback' },
  }));
});

it.each([
  ['{"route":"new","provider":{"order":["a"]}}', { route: 'new', provider: { other: null } }],
  ['', { route: null, provider: null }],
] as const)('saves only changed options and priority zero via the live edit page for %s', async (edited, expected) => {
  const options = await openEditPage();
  expect(options).toHaveValue(JSON.stringify(mapping.providerOptions, null, 2));
  fireEvent.change(options, { target: { value: edited } });
  fireEvent.change(screen.getByLabelText('Priority'), { target: { value: '0' } });
  fireEvent.click(screen.getByRole('button', { name: 'Save Changes' }));
  await waitFor(() => expect(mockAdmin.modelMappings.update).toHaveBeenCalledWith(7, {
    priority: 0, providerOptions: expected,
  }));
  await waitFor(() => expect(mockRouter.push).toHaveBeenCalledWith('/model-mappings'));
});

it('leaves existing options and weight alone when only disabling a legacy mapping', async () => {
  mockAdmin.modelMappings.getById.mockResolvedValue({ ...mapping, providerOptions: { model: 'old' } });
  await openEditPage();
  fireEvent.click(screen.getByLabelText('Enabled'));
  fireEvent.click(screen.getByRole('button', { name: 'Save Changes' }));
  await waitFor(() => expect(mockAdmin.modelMappings.update).toHaveBeenCalledWith(7, { isEnabled: false }));
});

it('does not carry request options across provider types during creation', async () => {
  mockAdmin.models.getModelProviders.mockResolvedValue([
    { associationId: 42, identifier: 'provider/shared', availableProviders: [{ providerId: 9, providerName: 'First', providerType: 'OpenRouter' }] },
    { associationId: 43, identifier: 'provider/other', availableProviders: [{ providerId: 11, providerName: 'Second', providerType: 'Groq' }] },
  ]);
  render(<CreateModelMappingModal isOpen onClose={jest.fn()} />, { wrapper: Wrapper });
  fireEvent.click(screen.getByPlaceholderText('Select a model'));
  fireEvent.click(await screen.findByRole('option', { name: 'shared-alias' }));
  fireEvent.click(await screen.findByRole('radio', { name: /First/ }));
  fireEvent.change(screen.getByLabelText('Provider request options (JSON)'), { target: { value: '{"route":"fallback"}' } });
  fireEvent.click(screen.getByRole('radio', { name: /Second/ }));
  expect(screen.queryByLabelText('Provider request options (JSON)')).not.toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Create Mapping' }));
  await waitFor(() => expect(mockAdmin.modelMappings.create).toHaveBeenCalledWith({
    modelAlias: 'shared-alias', providerId: 11, providerModelId: 'provider/other',
    modelProviderTypeAssociationId: 43, priority: 100, weight: 1, isEnabled: true,
  }));
});
