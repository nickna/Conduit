import { MantineProvider } from '@mantine/core';
import { fireEvent, render, screen } from '@testing-library/react';
import { useState } from 'react';
import type { ChatAttachment, ChatMessage } from '../types';
import { AttachmentUpload } from './AttachmentUpload';
import { TokenCounter } from './TokenCounter';

function Uploader() {
  const [attachments, setAttachments] = useState<ChatAttachment[]>([]);
  return (
    <AttachmentUpload attachments={attachments} onAttachmentsChange={setAttachments}
      supportsImage supportsPdf supportsAudio={false} supportsVideo={false} />
  );
}

it('retains preview URLs as attachments are added and revokes them on removal and unmount', async () => {
  const create = Object.getOwnPropertyDescriptor(URL, 'createObjectURL');
  const revoke = Object.getOwnPropertyDescriptor(URL, 'revokeObjectURL');
  const revokeUrl = jest.fn();
  Object.defineProperty(URL, 'createObjectURL', {
    configurable: true, value: (file: File) => `blob:${file.name}`,
  });
  Object.defineProperty(URL, 'revokeObjectURL', { configurable: true, value: revokeUrl });
  try {
    const { container, unmount } = render(<MantineProvider env="test"><Uploader /></MantineProvider>);
    const input = container.querySelector('input[type=file]');
    if (!input) throw new Error('Missing file input');
    for (const name of ['one.png', 'two.png']) {
      fireEvent.change(input, { target: { files: [new File(['x'], name, { type: 'image/png' })] } });
      await screen.findByText(name);
    }
    expect(revokeUrl).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: 'Remove one.png' }));
    expect(revokeUrl).toHaveBeenCalledWith('blob:one.png');
    expect(revokeUrl).toHaveBeenCalledTimes(1);
    unmount();
    expect(revokeUrl).toHaveBeenCalledWith('blob:two.png');
    expect(revokeUrl).toHaveBeenCalledTimes(2);
  } finally {
    if (create) Object.defineProperty(URL, 'createObjectURL', create);
    else Reflect.deleteProperty(URL, 'createObjectURL');
    if (revoke) Object.defineProperty(URL, 'revokeObjectURL', revoke);
    else Reflect.deleteProperty(URL, 'revokeObjectURL');
  }
});

it('counts just images in new and legacy history and includes an image-only draft', () => {
  const image = { name: 'test.png', url: 'blob:a', size: 1, mimeType: 'image/png' };
  const messages: ChatMessage[] = [
    { id: '1', metadata: { promptTokens: 100000, completionTokens: 10000 }, timestamp: new Date(), role: 'user', content: '', images: [image] },
    { id: '2', timestamp: new Date(), role: 'user', content: '',
      attachments: [{ ...image, kind: 'image' }, { ...image, kind: 'pdf', mimeType: 'application/pdf' }] },
  ];
  render(<MantineProvider env="test"><TokenCounter maxTokens={128000} messages={messages} currentInputImages={1} /></MantineProvider>);
  expect(screen.getByText(/Current input: ~769 tokens/)).toBeInTheDocument();
  expect(screen.getByText(`${(2307).toLocaleString()} / ${(128000).toLocaleString()}`)).toBeInTheDocument();
});
