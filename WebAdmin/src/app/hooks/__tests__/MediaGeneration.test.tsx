import { MantineProvider } from '@mantine/core';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { RateLimitError } from '@/lib/conduit-common';
import { useImageStore } from '@/app/images/hooks/useImageStore';
import { useVideoStore } from '@/app/videos/hooks/useVideoStore';
import ImageInterface from '@/app/images/components/ImageInterface';
import VideoInterface from '@/app/videos/components/VideoInterface';

const mockImages = jest.fn<Promise<unknown>, [Record<string, unknown>]>();
const mockVideos = jest.fn<Promise<unknown>, [Record<string, unknown>, unknown]>();
jest.mock('@/lib/client/browserGatewayClient', () => ({
  getBrowserGatewayClient: async () => ({
    images: { generate: mockImages },
    videos: { generateWithProgress: mockVideos },
  }),
}));
jest.mock('next/navigation', () => ({ useRouter: () => ({ push: jest.fn() }) }));
jest.mock('@/app/chat/hooks/useDiscoveryModels', () => ({
  useDiscoveryModels: () => ({ data: { data: [{ id: 'available', display_name: 'Available' }] } }),
}));
jest.mock('@/app/images/components/ImageGallery', () => () => null);
jest.mock('@/app/videos/components/VideoGallery', () => () => null);

beforeAll(() => { HTMLElement.prototype.scrollIntoView = jest.fn(); });

beforeEach(() => {
  useImageStore.setState({ ...useImageStore.getInitialState(), settings: { model: 'retired' } });
  useVideoStore.setState({ ...useVideoStore.getInitialState(), settings: { model: 'retired' } });
  jest.clearAllMocks();
});

it('requires a discovered video model and retains the draft on rejection, clearing it only on success', async () => {
  mockVideos.mockRejectedValueOnce(new Error('Invalid video request'))
    .mockResolvedValueOnce({ result: Promise.resolve({ data: [{ url: '/ok.mp4' }] }) });
  render(<MantineProvider env="test"><VideoInterface /></MantineProvider>);
  const input = screen.getByPlaceholderText(/Describe the video/);
  const submit = screen.getByRole('button', { name: 'Generate Video' });
  fireEvent.change(input, { target: { value: 'test prompt' } });
  expect(submit).toBeDisabled();
  fireEvent.keyDown(input, { key: 'Enter' });
  expect(mockVideos).not.toHaveBeenCalled();
  fireEvent.change(screen.getByRole('combobox', { name: 'Model' }), { target: { value: 'available' } });
  fireEvent.click(submit);
  await waitFor(() => expect(useVideoStore.getState().error).toBeTruthy());
  expect(input).toHaveValue('test prompt');
  expect(mockVideos).toHaveBeenCalledTimes(1);
  expect(mockVideos.mock.calls[0][0]).toMatchObject({ model: 'available', prompt: 'test prompt' });
  fireEvent.click(submit);
  await waitFor(() => expect(input).toHaveValue(''));
  expect(mockVideos).toHaveBeenCalledTimes(2);
});

it('requires a discovered image model and dismisses a failed generation without replaying it', async () => {
  mockImages.mockRejectedValueOnce(new RateLimitError());
  render(<MantineProvider env="test"><ImageInterface /></MantineProvider>);
  const input = screen.getByPlaceholderText(/Describe the image/);
  const submit = screen.getByRole('button', { name: 'Generate Images' });
  fireEvent.change(input, { target: { value: 'test image' } });
  expect(submit).toBeDisabled();
  fireEvent.keyDown(input, { key: 'Enter', ctrlKey: true });
  expect(mockImages).not.toHaveBeenCalled();
  fireEvent.click(screen.getByPlaceholderText('Select a model...'));
  fireEvent.click(screen.getByText('Available'));
  fireEvent.click(submit);
  const dismiss = await screen.findByRole('button', { name: 'Dismiss' });
  expect(screen.queryByText('Try Again')).toBeNull();
  expect(screen.queryByText('Generation failed')).toBeNull();
  fireEvent.click(dismiss);
  expect(screen.queryByText('Dismiss')).toBeNull();
  expect(screen.queryByText('Generation failed')).toBeNull();
  expect(input).toHaveValue('test image');
  expect(mockImages).toHaveBeenCalledTimes(1);
  expect(mockImages.mock.calls[0][0]).toMatchObject({ model: 'available', prompt: 'test image' });
});
