import type { MediaRecord } from '../types';

export function mediaUrlFor(item: MediaRecord): string | undefined {
  return [item.publicUrl?.trim(), item.storageUrl?.trim()].find(url => !!url);
}

export function startMediaDownload(item: MediaRecord): boolean {
  const url = mediaUrlFor(item);
  if (!url || item.deletedAt) return false;
  const link = document.createElement('a');
  link.href = url;
  link.download = `${item.mediaType}-${item.id}`;
  document.body.appendChild(link);
  link.click();
  link.remove();
  return true;
}
