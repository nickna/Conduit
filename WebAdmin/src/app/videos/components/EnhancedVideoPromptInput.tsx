'use client';

import { useState, useCallback } from 'react';
import { Button, Group, Text, Stack } from '@mantine/core';
import { IconVideo } from '@tabler/icons-react';
import { useVideoStore } from '../hooks/useVideoStore';
import { useEnhancedVideoGeneration } from '../hooks/useEnhancedVideoGeneration';
import { MediaPromptInput } from '@/app/components/media';
import { MediaGenerationStatus } from '@/app/types/media';
interface VideoPromptInputProps {
  modelAvailable: boolean;
  dynamicParameters?: Record<string, unknown>;
}

export default function EnhancedVideoPromptInput({ dynamicParameters, modelAvailable }: VideoPromptInputProps) {
  const [prompt, setPrompt] = useState('');
  const { settings, currentTask } = useVideoStore();
  
  const { generateVideo, isGenerating } = useEnhancedVideoGeneration();

  const isDisabled = isGenerating || !!(currentTask && (currentTask.status === MediaGenerationStatus.Pending || currentTask.status === MediaGenerationStatus.Generating));
  const canSubmit = modelAvailable && !isDisabled && !!prompt.trim();

  const handleSubmit = useCallback(async () => {
    if (!canSubmit) return;
    const completed = await generateVideo({ prompt: prompt.trim(), settings, dynamicParameters });
    if (completed) setPrompt('');
  }, [canSubmit, prompt, settings, generateVideo, dynamicParameters]);

  return (
    <form onSubmit={(e) => { e.preventDefault(); void handleSubmit(); }}>
      <Stack gap="md">
        <MediaPromptInput
          value={prompt}
          onChange={setPrompt}
          onSubmit={() => void handleSubmit()}
          label="Video Prompt"
          placeholder="Describe the video you want to generate..."
          disabled={isDisabled}
          isLoading={isGenerating}
          submitShortcut="enter"
          showCharCount={true}
          additionalInfo={
            isDisabled && (
              <Text size="sm" c="blue" fw={500}>
                Video generation in progress...
              </Text>
            )
          }
        />
        
        <Group justify="flex-end">
          <Button
            type="submit"
            disabled={!canSubmit}
            leftSection={<IconVideo size={16} />}
            loading={isGenerating}
          >
            {isGenerating ? 'Generating...' : 'Generate Video'}
          </Button>
        </Group>
      </Stack>
    </form>
  );
}
