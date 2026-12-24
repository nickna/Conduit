import { fireEvent, render, screen } from '@testing-library/react';
import { MantineProvider } from '@mantine/core';

import { Sidebar } from './Sidebar';

let mockPath = '/models';

jest.mock('next/navigation', () => ({
  usePathname: () => mockPath,
}));

describe('Sidebar', () => {
  it('uses standard links and closes the mobile drawer on selection', () => {
    const close = jest.fn();
    render(<MantineProvider><Sidebar onNavigate={close} /></MantineProvider>);
    const pricing = screen.getByRole('link', { name: 'Model Pricing' });
    expect(pricing).toHaveAttribute('href', '/model-costs');
    expect(screen.getByRole('link', { name: 'Provider Sync' })).toHaveAttribute('href', '/provider-sync');
    expect(screen.getAllByRole('link')).toHaveLength(27);
    pricing.addEventListener('click', event => event.preventDefault());
    fireEvent.click(pricing);
    expect(close).toHaveBeenCalledTimes(1);
  });

  it.each([
    ['/llm-providers/edit/3', 'LLM Providers'],
    ['/virtualkeys/groups', 'Virtual Key Groups'],
    ['/virtualkeys/3/ip-filters', 'Virtual Keys'],
    ['/media-assets/cleanup-status', 'Media Cleanup'],
    ['/', 'Dashboard'],
  ])('highlights only the most specific link at %s', (path, name) => {
    mockPath = path;
    render(<MantineProvider><Sidebar /></MantineProvider>);
    expect(screen.getByRole('link', {current: 'page'})).toHaveTextContent(name);
  });
});
