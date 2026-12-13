import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MantineProvider } from '@mantine/core';

import { withAdminClient } from '@/lib/client/adminClient';

import SettingsPage from './page';

const mockGetGlobalSettings = jest.fn();
const mockGetDefinitions = jest.fn();
const mockGetRoutingDefaults = jest.fn();
const mockUpdateGlobalSetting = jest.fn();
const mockUpdateRoutingDefaults = jest.fn();

const routingDefaults = {
  chatRoutingEnabled: false,
  strategy: 'Balanced',
  costWeight: 0.4,
  speedWeight: 0.3,
  qualityWeight: 0.3,
  cacheAffinityEnabled: true,
  maxAffinityScorePenalty: 0.125,
  affinityTtlSeconds: 1800,
  mappingPriority: 100,
  mappingWeight: 1,
  modelAlias: '',
  isEnabled: true,
};

jest.mock('@/lib/client/adminClient', () => ({
  withAdminClient: jest.fn(),
}));
jest.mock('@/lib/notifications', () => ({
  notify: {
    success: jest.fn(),
    error: jest.fn(),
  },
}));
jest.mock('@mantine/modals', () => ({
  modals: { openConfirmModal: jest.fn() },
}));

const mockedWithAdminClient = jest.mocked(withAdminClient);

describe('SettingsPage', () => {
  beforeEach(() => {
    jest.clearAllMocks();
    mockGetGlobalSettings.mockResolvedValue({
      settings: [
        {
          id: 1,
          key: 'Agentic.MinIterations',
          value: '6',
          createdAt: '2026-07-23T17:00:00Z',
          updatedAt: '2026-07-23T17:00:00Z',
        },
        {
          id: 2,
          key: 'Agentic.MaxIterations',
          value: '5',
          createdAt: '2026-07-23T17:00:00Z',
          updatedAt: '2026-07-23T17:00:00Z',
        },
        {
          id: 3,
          key: 'Custom.Policy',
          value: '{"enabled":true}',
          createdAt: '2026-07-23T17:00:00Z',
          updatedAt: '2026-07-23T17:00:00Z',
        },
        {
          id: 4,
          key: 'WebAdmin_VirtualKey',
          value: 'must-not-render',
          createdAt: '2026-07-23T17:00:00Z',
          updatedAt: '2026-07-23T17:00:00Z',
        },
      ],
      categories: [],
      lastModified: '2026-07-23T17:00:00Z',
    });
    mockGetDefinitions.mockResolvedValue([
      {
        key: 'Agentic.MinIterations',
        displayName: 'Minimum agentic iterations',
        description: 'Minimum loop count',
        type: 'integer',
        category: 'Agentic',
        defaultValue: '1',
        minimum: 1,
        maximum: 100,
        isFeatureOwned: false,
      },
      {
        key: 'Agentic.MaxIterations',
        displayName: 'Maximum agentic iterations',
        description: 'Maximum loop count',
        type: 'integer',
        category: 'Agentic',
        defaultValue: '5',
        minimum: 1,
        maximum: 100,
        isFeatureOwned: false,
      },
      {
        key: 'PromptCaching.Config',
        displayName: 'Prompt caching policy',
        description: 'Feature settings',
        type: 'json',
        category: 'Feature-owned',
        defaultValue: '{}',
        featureRoute: '/prompt-caching',
        isFeatureOwned: true,
      },
    ]);
    mockGetRoutingDefaults.mockResolvedValue(routingDefaults);
    mockUpdateRoutingDefaults.mockResolvedValue(routingDefaults);
    mockUpdateGlobalSetting.mockResolvedValue(undefined);
    mockedWithAdminClient.mockImplementation(callback => callback({
      settings: {
        getGlobalSettings: mockGetGlobalSettings,
        getDefinitions: mockGetDefinitions,
        updateGlobalSetting: mockUpdateGlobalSetting,
      },
      configuration: {
        getRoutingDefaults: mockGetRoutingDefaults,
        updateRoutingDefaults: mockUpdateRoutingDefaults,
      },
    } as never));
  });

  it('renders typed, feature-owned, and advanced settings without the protected key', async () => {
    render(
      <MantineProvider>
        <SettingsPage />
      </MantineProvider>,
    );

    expect(await screen.findByText('Minimum agentic iterations')).toBeInTheDocument();
    expect(screen.getByText('Prompt caching policy')).toBeInTheDocument();
    expect(screen.getByText('Custom.Policy')).toBeInTheDocument();
    expect(screen.getByText('JSON')).toBeInTheDocument();
    expect(screen.queryByText('WebAdmin_VirtualKey')).not.toBeInTheDocument();
    expect(screen.queryByText('must-not-render')).not.toBeInTheDocument();
  });

  it('blocks an invalid minimum/maximum relationship before saving', async () => {
    render(
      <MantineProvider>
        <SettingsPage />
      </MantineProvider>,
    );
    await screen.findByText('Minimum agentic iterations');

    fireEvent.click(screen.getAllByRole('button', { name: 'Save' })[0]);

    expect(await screen.findByText(
      'Minimum agentic iterations cannot be greater than the maximum.',
    )).toBeInTheDocument();
    expect(mockUpdateGlobalSetting).not.toHaveBeenCalled();
  });

  it('uses the effective chat switch and preserves other routing values on save', async () => {
    // Legacy JSON can still say true after an emergency switch-only change.
    mockGetGlobalSettings.mockResolvedValueOnce({
      settings: [
        { key: 'Routing.Defaults', value: '{"chatRoutingEnabled":true}' },
        { key: 'Routing.Chat.Enabled', value: 'false' },
      ],
    });
    mockGetDefinitions.mockResolvedValueOnce([
      { key: 'Routing.Defaults', type: 'json', isFeatureOwned: false },
      { key: 'Routing.Chat.Enabled', type: 'boolean', isFeatureOwned: false },
    ]);
    mockGetRoutingDefaults.mockResolvedValueOnce({ ...routingDefaults, strategy: 'balanced' });
    render(<MantineProvider><SettingsPage /></MantineProvider>);

    const enabled = await screen.findByLabelText('Chat routing enabled');
    expect(enabled).not.toBeChecked();
    expect(screen.queryByText('Routing.Defaults')).not.toBeInTheDocument();
    expect(screen.queryByText('Routing.Chat.Enabled')).not.toBeInTheDocument();
    expect(screen.getByLabelText('Max affinity penalty')).toHaveValue('0.125');
    fireEvent.change(screen.getByLabelText('Mapping weight'), { target: { value: '0.10' } });
    fireEvent.change(screen.getByLabelText('Affinity TTL (seconds)'), { target: { value: '86400' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save routing defaults' }));

    await waitFor(() => expect(mockGetRoutingDefaults).toHaveBeenCalledTimes(2));
    expect(mockUpdateRoutingDefaults).toHaveBeenCalledWith({
      ...routingDefaults, strategy: 'balanced', mappingWeight: 0.1, affinityTtlSeconds: 86400,
    });
    expect(mockUpdateGlobalSetting).not.toHaveBeenCalled();
  });

  it.each([
    ['Cost weight', '', 'Enter a value for Cost weight.'],
    ['Speed weight', '-0.01', 'Speed weight must be between 0 and 1.'],
    ['Quality weight', '1.01', 'Quality weight must be between 0 and 1.'],
    ['Max affinity penalty', '2', 'Max affinity penalty must be between 0 and 1.'],
    ['Affinity TTL (seconds)', '0', 'Affinity TTL (seconds) must be between 1 and 86400.'],
    ['Affinity TTL (seconds)', '86401', 'Affinity TTL (seconds) must be between 1 and 86400.'],
    ['Affinity TTL (seconds)', '1.5', 'Affinity TTL (seconds) must be a whole number.'],
    ['Mapping priority', '1.5', 'Mapping priority must be a whole number.'],
    ['Mapping weight', '0.09', 'Mapping weight must be between 0.1 and 2.'],
    ['Mapping weight', '2.01', 'Mapping weight must be between 0.1 and 2.'],
  ])('rejects %s set to "%s" without changing it on blur', async (label, value, error) => {
    render(<MantineProvider><SettingsPage /></MantineProvider>);
    const field = await screen.findByLabelText(label);
    fireEvent.change(field, { target: { value } });
    fireEvent.blur(field);

    expect(field).toHaveValue(value);
    expect(screen.getByText(error)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Save routing defaults' })).toBeDisabled();
    expect(mockUpdateRoutingDefaults).not.toHaveBeenCalled();
  });

  it('requires a positive score weight and allows a corrected policy to be saved', async () => {
    render(<MantineProvider><SettingsPage /></MantineProvider>);
    const save = await screen.findByRole('button', { name: 'Save routing defaults' });
    for (const label of ['Cost weight', 'Speed weight', 'Quality weight']) {
      fireEvent.change(screen.getByLabelText(label), { target: { value: '0' } });
    }
    expect(screen.getByText('At least one routing score weight must be positive.')).toBeInTheDocument();
    expect(save).toBeDisabled();

    fireEvent.change(screen.getByLabelText('Cost weight'), { target: { value: '1' } });
    fireEvent.click(screen.getByLabelText('Chat routing enabled'));
    fireEvent.click(save);
    await waitFor(() => expect(mockGetRoutingDefaults).toHaveBeenCalledTimes(2));
    expect(mockUpdateRoutingDefaults).toHaveBeenCalledWith({
      ...routingDefaults, chatRoutingEnabled: true, costWeight: 1, speedWeight: 0, qualityWeight: 0,
    });
  });

  it('blocks unsupported routing strategies', async () => {
    mockGetRoutingDefaults.mockResolvedValueOnce({ ...routingDefaults, strategy: 'Unknown' });
    render(<MantineProvider><SettingsPage /></MantineProvider>);

    expect(await screen.findByText('Only the Balanced routing strategy is supported.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Save routing defaults' })).toBeDisabled();
  });
});
