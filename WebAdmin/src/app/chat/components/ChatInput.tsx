'use client';

import { inferAttachmentKind } from '@/lib/gateway-api';
import {
  Textarea,
  Alert,
  Select,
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
import { countImages, type ChatAttachment } from '../types';
import { compatible, type AttachmentSupport, type PdfParser } from '../utils/chatContext';
import { AttachmentUpload } from './AttachmentUpload';

interface ChatInputProps {
  onSendMessage: (message: string, attachments?: ChatAttachment[]) => boolean;
  isStreaming: boolean;
  onStopStreaming: () => void;
  disabled?: boolean;
  support: AttachmentSupport;
  history: ChatAttachment[];
  parser: PdfParser;
  onParserChange: (parser: PdfParser) => void;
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
  support, history, parser, onParserChange,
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

  const draftOk = compatible(attachments, support);
  const historyOk = compatible(history, support);
  const hasPdf = [...history, ...attachments].some(item => inferAttachmentKind(item) === 'pdf');
  useEffect(() => {
    if (!hasPdf) onParserChange('auto');
  }, [hasPdf, onParserChange]);

  const canSend = draftOk && historyOk && !disabled && !isStreaming && (!!message.trim() || attachments.length > 0);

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

  return (
    <Stack gap="xs">
      <AttachmentUpload
        attachments={attachments}
        onAttachmentsChange={setAttachments}
        disabled={disabled}
        supportsImage={support.image}
        supportsPdf={support.pdf}
        supportsAudio={support.audio}
        supportsVideo={support.video}
      />
      {!draftOk && <Alert color="orange">Remove unsupported attachments or select a compatible model.</Alert>}
      {!historyOk && <Alert color="orange">
        History contains attachments this model cannot use. Turn off history or select a compatible model.
      </Alert>}
      {hasPdf && support.pdf && (
        <>
          <Select
            label="PDF parser"
            description="Applies to every PDF sent with this request, including history."
            size="xs"
            value={parser}
            allowDeselect={false}
            onChange={value => onParserChange(value as PdfParser)}
            data={[
              { value: 'auto', label: 'Auto (native, then Cloudflare AI)' },
              { value: 'native', label: 'Native model processing' },
              { value: 'cloudflare-ai', label: 'Cloudflare AI (free text extraction)' },
              { value: 'mistral-ocr', label: 'Mistral OCR (paid per page)' },
            ]}
          />
          {parser === 'mistral-ocr' && (
            <Alert color="yellow">Mistral OCR adds OpenRouter per-page charges for all included PDFs, including BYOK requests.</Alert>
          )}
        </>
      )}
      {attachments.length > 0 && <Divider />}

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
                aria-label="Send with history"
                aria-pressed={sendHistoryEnabled}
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
