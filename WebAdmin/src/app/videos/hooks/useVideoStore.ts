import { create } from 'zustand';
import { createMediaStore, type MediaStore } from '@/app/hooks/createMediaStore';
import type { VideoTask, VideoSettings } from '../types';
import { isActiveStatus, MediaGenerationStatus } from '@/app/types/media';

const LOCAL_STORAGE_KEY = 'conduit-video-generation';

function requiresStatusCheck(task: VideoTask) {
  return isActiveStatus(task.status) || task.status === MediaGenerationStatus.Indeterminate;
}

// Reload loses the live tracker. Keep the operation identity without copying
// the prompt, provider error, input media or generation parameters.
function forReload(task: VideoTask): VideoTask {
  if (!requiresStatusCheck(task)) return task;
  return {
    id: task.id,
    createdAt: task.createdAt,
    updatedAt: task.updatedAt,
    status: MediaGenerationStatus.Indeterminate,
    settings: { model: task.settings.model },
    prompt: '',
    progress: 0,
    retryCount: 0,
    retryHistory: [],
  };
}

// Create the base store configuration
const videoStoreConfig = createMediaStore<VideoTask, VideoSettings>({
  name: LOCAL_STORAGE_KEY,
  initialSettings: {
    model: '',
  },
  persistHistory: true,
  preserveTask: requiresStatusCheck,
  partializeState: (state) => ({
    settings: state.settings,
    taskHistory: state.taskHistory.filter(
      task => task.status !== MediaGenerationStatus.Cancelled
    ).map(forReload),
  }),
});

// Extend the base store type with any video-specific functionality if needed
export type VideoStoreState = MediaStore<VideoTask, VideoSettings>;

// Create the actual store
export const useVideoStore = create<VideoStoreState>()(videoStoreConfig);
