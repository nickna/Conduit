import { useState, useCallback } from 'react';
import { useVideoStore } from './useVideoStore';
import { getBrowserGatewayClient } from '@/lib/client/browserGatewayClient';
import type { VideoSettings, VideoTask } from '../types';
import { MediaGenerationStatus, mapGenerationStatus } from '@/app/types/media';
import {
  createToastErrorHandler, 
  shouldShowBalanceWarning,
  type VideoProgressCallbacks
} from '@/lib/gateway-api';
import {
  ConduitError,
  InsufficientBalanceError,
} from '@/lib/conduit-common';
import { notify } from '@/lib/notifications';
import { notifications } from '@mantine/notifications'; // Required by createToastErrorHandler SDK callback

interface GenerateVideoParams {
  prompt: string;
  settings: VideoSettings;
  dynamicParameters?: Record<string, unknown>;
}

/**
 * Video generation hook that delegates progress transport, including SignalR and polling
 * fallback behavior, to the SDK's generateWithProgress implementation.
 */
export function useEnhancedVideoGeneration() {
  const [activeCount, setActiveCount] = useState(0);
  const { addTask, updateTask, setError } = useVideoStore();
  
  // Create error handler with toast notifications
  const handleError = createToastErrorHandler(notifications.show);

  const generateVideo = useCallback(async ({ prompt, settings, dynamicParameters }: GenerateVideoParams) => {
    setActiveCount(count => count + 1);
    setError(null);

    try {
      // Get the SDK client with ephemeral key
      const client = await getBrowserGatewayClient();
      
      // Prepare the video generation request - only model and dynamic parameters
      const request = {
        prompt,
        model: settings.model,
        // Include all dynamic parameters from the UI (duration, size, fps, style, etc.)
        ...dynamicParameters,
      };

      // Track the task ID for use in callbacks
      let currentTaskId = '';
      
      // Define progress callbacks for the SDK
      const progressCallbacks: VideoProgressCallbacks = {
        onStarted: (taskId, estimatedSeconds) => {
          currentTaskId = taskId;
          
          const task: VideoTask = {
            id: taskId,
            prompt,
            status: MediaGenerationStatus.Pending,
            progress: 0,
            estimatedTimeToCompletion: estimatedSeconds,
            createdAt: new Date().toISOString(),
            updatedAt: new Date().toISOString(),
            settings,
            retryCount: 0,
            retryHistory: [],
          };
          addTask(task);
        },
        onProgress: (progress) => {
          const taskStatus = mapGenerationStatus(progress.status);
          
          updateTask(currentTaskId, {
            progress: progress.percentage,
            status: taskStatus,
            message: progress.message,
            updatedAt: new Date().toISOString(),
          });
        },
        onCompleted: (result) => {
          updateTask(currentTaskId, {
            status: MediaGenerationStatus.Completed,
            progress: 100,
            result,
            updatedAt: new Date().toISOString(),
          });
          
          // Show success notification
          notify.success('Your video has been generated successfully!', 'Video Generated');
        },
        onCancelled: () => {
          updateTask(currentTaskId, { status: MediaGenerationStatus.Cancelled });
          notify.info(`Task ${currentTaskId} was cancelled.`, 'Video cancelled');
        },
        onIndeterminate: message => {
          updateTask(currentTaskId, { status: MediaGenerationStatus.Indeterminate, error: message });
        },
        onFailed: error => {
          updateTask(currentTaskId, { status: MediaGenerationStatus.Failed, error });
        },
      };

      // Use SDK's generateWithProgress method which handles SignalR + polling
      const { result } = await client.videos.generateWithProgress(
        request,
        progressCallbacks
      );

      // Wait for the result (this promise is already being tracked by callbacks)
      await result;
      
    } catch (error) {
      // Use enhanced error handler with toast notifications
      const errorMessage = handleError(error, 'generate video');
      setError(
        error instanceof Error
          ? error
          : new ConduitError(errorMessage, 500, 'VIDEO_GENERATION_ERROR'),
      );
      
      // Special handling for balance errors
      if (shouldShowBalanceWarning(error)) {
        setError(new InsufficientBalanceError(
          'Please add credits to your account to generate videos.',
        ));
      }
    } finally {
      setActiveCount(count => count - 1);
    }
  }, [
    addTask,
    updateTask,
    setError,
    handleError
  ]);

  const cancelGeneration = useCallback(async (taskId: string) => {
    try {
      // Get the SDK client with ephemeral key
      const client = await getBrowserGatewayClient();
      
      // The task's status read owns the final transition, including cancellation.
      await client.videos.cancelTask(taskId);
    } catch (error) {
      console.error('Error cancelling task:', error);
      setError(
        error instanceof Error
          ? error
          : new ConduitError(
              'Failed to cancel task',
              500,
              'VIDEO_CANCELLATION_ERROR',
            ),
      );
    }
  }, [setError]);

  return {
    generateVideo,
    cancelGeneration,
    isGenerating: activeCount > 0,
  };
}
