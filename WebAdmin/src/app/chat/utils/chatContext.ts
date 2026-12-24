import { inferAttachmentKind, type PdfParser } from '@/lib/gateway-api';
import { messageAttachments, type ChatAttachment, type ChatMessage } from '../types';
import type { DiscoveryModel } from '../hooks/useDiscoveryModels';

export type { PdfParser };
type AttachmentKind = NonNullable<ChatAttachment['kind']>;
export type AttachmentSupport = Record<AttachmentKind, boolean>;

export function attachmentSupport(model: DiscoveryModel | undefined): AttachmentSupport {
  const caps = model?.capabilities;
  return {
    image: caps?.image_input === true || caps?.vision === true,
    pdf: caps?.pdf_input === true || caps?.file_input === true,
    video: caps?.video_input === true,
    audio: caps?.audio_input === true,
  };
}

export function compatible(attachments: ChatAttachment[], support: AttachmentSupport) {
  return attachments.every(item => support[inferAttachmentKind(item)]);
}

export function requestHistory(messages: ChatMessage[], enabled: boolean) {
  return enabled
    ? messages.filter((item): item is ChatMessage & { role: 'user' | 'assistant' | 'system' } =>
      item.role !== 'function' && !item.error)
    : [];
}

export function historyAttachments(history: ChatMessage[]) {
  return history.flatMap(item => messageAttachments(item) ?? []);
}
