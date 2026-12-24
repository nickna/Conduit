import { MantineProvider } from '@mantine/core';
import { render, fireEvent, screen, waitFor } from '@testing-library/react';
import { MediaGenerationStatus as Status } from '@/app/types/media';
import { useVideoStore } from '../../hooks/useVideoStore';
import type { VideoTask } from '../../types';
import VideoQueue from '../VideoQueue';

const mockStatus = jest.fn();
const mockGenerate = jest.fn();
jest.mock('@/lib/client/browserGatewayClient', () => ({
  getBrowserGatewayClient: async () => ({ videos: { getTaskStatus: mockStatus, generateWithProgress: mockGenerate } }),
}));
jest.mock('@/lib/notifications', () => ({ notify: { success: jest.fn(), info: jest.fn() } }));

function task(id: string, status: Status): VideoTask {
  const now = new Date().toISOString();
  return {
    id, prompt: 'private draft', status, progress: 0, createdAt: now, updatedAt: now,
    settings: { model: 'video' },
  };
}

beforeEach(() => {
  useVideoStore.setState(useVideoStore.getInitialState());
  jest.clearAllMocks();
});

it('preserves outstanding IDs through trimming and clearing, without persisting their prompts', () => {
  useVideoStore.setState({ maxHistorySize: 1 });
  const store = useVideoStore.getState();
  store.addTask(task('unknown', Status.Indeterminate));
  store.addTask(task('done', Status.Completed));
  store.updateTask('done', { status: Status.Completed });
  store.addTask(task('pending', Status.Pending));
  store.clearHistory();
  expect(useVideoStore.getState().currentTask?.id).toBe('pending');
  expect(useVideoStore.getState().taskHistory.map(t => t.id)).toEqual(['pending', 'unknown']);
  expect(localStorage.getItem('conduit-video-generation')).not.toContain('private draft');
});

it('keeps a newly recovered result even when newer tasks fill the gallery', () => {
  useVideoStore.setState({ maxHistorySize: 1 });
  const store = useVideoStore.getState();
  store.addTask(task('old', Status.Indeterminate));
  store.addTask(task('recent', Status.Completed));
  store.addTask(task('in-flight', Status.Pending));
  expect(store.getCompletedTasks().map(t => t.id)).toEqual(['recent']);
  store.updateTask('old', { status: Status.Completed });
  expect(store.getCompletedTasks().map(t => t.id)).toEqual(['old']);
  expect(store.getTaskById('in-flight')).toBeDefined();
});

it('recovers by authenticated status after reload and never resubmits', async () => {
  const store = useVideoStore.getState();
  store.addTask(task('done', Status.Completed));
  store.addTask(task('pending', Status.Generating));
  await useVideoStore.persist.rehydrate();
  useVideoStore.setState({ currentTask: null });
  store.clearHistory();
  expect(store.getTaskById('done')).toBeUndefined();
  expect(store.getTaskById('pending')?.status).toBe(Status.Indeterminate);
  mockStatus.mockRejectedValueOnce(new Error('offline'))
    .mockResolvedValueOnce({ status: 'processing', progress: 35 })
    .mockResolvedValueOnce({ status: 'completed', result: { data: [{ url: '/result' }], created: 1 } });
  render(<MantineProvider env="test"><VideoQueue /></MantineProvider>);
  fireEvent.click(screen.getByText('Check status'));
  expect(await screen.findByText(/Status unavailable/)).toBeInTheDocument();
  expect(screen.queryByText(/Previous status checks/)).toBeNull();
  fireEvent.click(screen.getByText('Check status'));
  expect(await screen.findByText(/35%/)).toBeInTheDocument();
  const previous = screen.getByText('Previous status checks (1)');
  expect(screen.getByText(/Status unavailable/)).not.toBeVisible();
  fireEvent.click(previous);
  expect(screen.getByText(/Status unavailable/)).toBeVisible();
  expect(screen.queryByText(/Attempt|Retry/)).toBeNull();
  fireEvent.click(screen.getByText('Check status'));
  await waitFor(() => expect(store.getTaskById('pending')?.status).toBe(Status.Completed));
  expect(store.getTaskById('pending')?.result?.data[0].url).toBe('/result');
  expect(mockStatus.mock.calls).toEqual([['pending'], ['pending'], ['pending']]);
  expect(mockGenerate).not.toHaveBeenCalled();
});
