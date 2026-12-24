'use client';

import { Group, Text, Progress, Tooltip, Paper, Stack, Badge } from '@mantine/core';
import { IconCoin, IconAlertTriangle } from '@tabler/icons-react';
import {
  TokenEstimator,
  TokenUtils,
  CHARS_PER_TOKEN_ESTIMATE,
  type EstimatorMessage
} from '@/lib/gateway-api';
import { type ChatMessage, countImages, messageAttachments } from '../types';

const ESTIMATE_DISCLAIMER =
  `Rough estimate (~${CHARS_PER_TOKEN_ESTIMATE} characters per token). Includes text and images only. Provider counts may differ.`;

interface TokenCounterProps {
  messages: ChatMessage[];
  systemPrompt?: string;
  maxTokens?: number;
  compact?: boolean;
  currentInputText?: string;
  currentInputImages?: number;
}


function convertToEstimatorMessage(message: ChatMessage): EstimatorMessage {
  return {
    role: message.role as 'user' | 'assistant' | 'system',
    content: message.content ?? '',
    images: Array.from({ length: countImages(messageAttachments(message)) }, () => ({ detail: 'auto' as const }))
  };
}

export function TokenCounter({
  messages,
  systemPrompt,
  maxTokens,
  compact = false,
  currentInputText,
  currentInputImages = 0
}: TokenCounterProps) {
  const history = messages.map(convertToEstimatorMessage);
  if (systemPrompt) history.unshift({ role: 'system', content: systemPrompt });
  const previous = TokenEstimator.estimateConversationTokens(history);
  const draft = currentInputText?.trim() ?? '';
  const currentInput = draft || currentInputImages > 0
    ? TokenEstimator.estimateConversationTokens([{
        role: 'user',
        content: draft,
        images: Array.from({ length: currentInputImages }, () => ({ detail: 'auto' as const })),
      }]).total
    : 0;
  const total = previous.total + currentInput;
  const analysis = maxTokens && maxTokens > 0
    ? TokenEstimator.analyzeTokenUsage({ prompt: total, completion: 0, total }, maxTokens)
    : undefined;
  const color = analysis ? TokenUtils.getUsageColor(analysis.percentage) : 'blue';
  const icon = analysis?.isCritical ? <IconAlertTriangle size={16} /> : <IconCoin size={16} />;
  const details = (
    <Stack gap={2}>
      <Text size="xs">History and system prompt: ~{TokenUtils.formatTokenCount(previous.total)} tokens</Text>
      {currentInput > 0 && <Text size="xs">Current input: ~{TokenUtils.formatTokenCount(currentInput)} tokens</Text>}
      <Text size="xs">{analysis ? `Remaining: ~${TokenUtils.formatTokenCount(analysis.remaining)} tokens` : 'Context limit unavailable'}</Text>
      <Text size="xs">{ESTIMATE_DISCLAIMER}</Text>
      {analysis?.isNearLimit && (
        <Text size="xs" c={color}>
          {analysis.isCritical ? 'Estimated context limit reached.' : 'Approaching context limit.'} Consider starting a new conversation.
        </Text>
      )}
    </Stack>
  );

  if (compact) {
    return (
      <Tooltip label={details}>
        <Badge size="sm" variant={analysis?.isCritical ? 'filled' : 'light'} color={color} leftSection={icon}>
          ~{TokenUtils.formatTokenCount(total)}
          {analysis && maxTokens ? ` / ${TokenUtils.formatTokenCount(maxTokens)} (${Math.round(analysis.percentage)}%)` : ' tokens'}
        </Badge>
      </Tooltip>
    );
  }

  return (
    <Paper p="sm" withBorder>
      <Stack gap="xs">
        <Group justify="space-between">
          <Group gap="xs">{icon}<Text size="sm" fw={500}>Context Window (Estimated)</Text></Group>
          <Text size="sm">{total.toLocaleString()}{analysis && maxTokens ? ` / ${maxTokens.toLocaleString()}` : ' tokens'}</Text>
        </Group>
        {analysis && <Progress value={analysis.percentage} color={color} size="sm" />}
        {details}
      </Stack>
    </Paper>
  );
}
