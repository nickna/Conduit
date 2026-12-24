'use client';

import {
  Textarea,
  Button,
  Group,
  ActionIcon,
  Tooltip,
  Stack,
  Divider
} from '@mantine/core';
import {
  IconSend,
  IconPlayerStop,
  IconTrash,
  IconHistory
} from '@tabler/icons-react';
import { useState, KeyboardEvent, useEffect } from 'react';
import { countImages, type ModelWithCapabilities, type ChatAttachment } from '../types';
import { AttachmentUpload } from './AttachmentUpload';

interface ChatInputProps {
  onSendMessage: (message: string, attachments?: ChatAttachment[]) => boolean;
  isStreaming: boolean;
  onStopStreaming: () => void;
  disabled?: boolean;
  model?: ModelWithCapabilities;
  onInputChange?: (text: string) => void;
  onImagesChange?: (count: number) => void;
  onClearChat?: () => void;
  sendHistoryEnabled?: boolean;
  onToggleSendHistory?: () => void;
}

export function ChatInput({
  onSendMessage,
  isStreaming,
  onStopStreaming,
  disabled = false,
  model,
  onInputChange,
  onImagesChange,
  onClearChat,
  sendHistoryEnabled = true,
  onToggleSendHistory
}: ChatInputProps) {
  const [message, setMessage] = useState('');
  const [attachments, setAttachments] = useState<ChatAttachment[]>([]);
  // Notify parent component of input changes
  useEffect(() => {
    onInputChange?.(message);
  }, [message, onInputChange]);

  // Notify parent component of attachment changes.
  useEffect(() => {
    onImagesChange?.(countImages(attachments));
  }, [attachments, onImagesChange]);

  const canSend = !disabled && !isStreaming && (!!message.trim() || attachments.length > 0);

  const handleSend = () => {
    if (canSend && onSendMessage(message.trim(), attachments)) {
      setMessage('');
      setAttachments([]);
    }
  };

  const handleKeyDown = (e: KeyboardEvent<HTMLTextAreaElement>) => {
    if (e.key === 'Enter' && !e.shiftKey) {
      e.preventDefault();
      handleSend();
    }
  };

  const supportsAttachments = [
    model?.supportsVision,
    model?.supportsPdfInput,
    model?.supportsFileInput,
    model?.supportsAudioInput,
    model?.supportsVideoInput,
  ].some((supported) => supported === true);

  return (
    <Stack gap="xs">
      {supportsAttachments && (
        <>
          <AttachmentUpload
            attachments={attachments}
            onAttachmentsChange={setAttachments}
            disabled={disabled}
            supportsImage={model?.supportsVision === true}
            supportsPdf={model?.supportsPdfInput === true || model?.supportsFileInput === true}
            supportsAudio={model?.supportsAudioInput === true}
            supportsVideo={model?.supportsVideoInput === true}
          />
          {attachments.length > 0 && <Divider />}
        </>
      )}

      <Group gap="xs" align="flex-end">
        <Textarea
          style={{ flex: 1 }}
          placeholder={isStreaming ? "Generating response..." : "Type your message..."}
          value={message}
          onChange={(e) => setMessage(e.currentTarget.value)}
          onKeyDown={handleKeyDown}
          minRows={1}
          maxRows={10}
          autosize
          disabled={disabled}
        />

        <Group gap="xs">
          {onClearChat && (
            <Tooltip label="Clear chat history">
              <ActionIcon
                size="lg"
                variant="default"
                color="red"
                onClick={onClearChat}
                disabled={disabled || isStreaming}
              >
                <IconTrash size={20} />
              </ActionIcon>
            </Tooltip>
          )}

          {onToggleSendHistory && (
            <Tooltip label={sendHistoryEnabled ? "Send with history (enabled)" : "Send single message only (disabled)"}>
              <ActionIcon
                size="lg"
                variant={sendHistoryEnabled ? 'filled' : 'default'}
                color={sendHistoryEnabled ? 'blue' : 'gray'}
                onClick={onToggleSendHistory}
                disabled={disabled || isStreaming}
              >
                <IconHistory size={20} />
              </ActionIcon>
            </Tooltip>
          )}

          {isStreaming ? (
            <Button
              size="md"
              color="red"
              onClick={onStopStreaming}
              leftSection={<IconPlayerStop size={20} />}
            >
              Stop
            </Button>
          ) : (
            <Button
              size="md"
              onClick={handleSend}
              disabled={!canSend}
              leftSection={<IconSend size={20} />}
            >
              Send
            </Button>
          )}
        </Group>
      </Group>
    </Stack>
  );
}
