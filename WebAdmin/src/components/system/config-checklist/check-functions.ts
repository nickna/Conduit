import {
  IconServer,
  IconKey,
  IconRobot,
  IconCurrencyDollar,
  IconDatabase
} from '@tabler/icons-react';
import { withAdminClient } from '@/lib/client/adminClient';
import { formatters } from '@/lib/utils/formatters';
import { isChatPriceType } from '@/app/model-costs/utils/batchTokenRate';
import { PricingModel } from '@/lib/admin-api/models/modelCost';
import type { CheckResult, ConfigData } from './types';

// Pure functions for checks - no side effects
export function checkEnabledProviders(data: ConfigData): CheckResult {
  const enabledProviders = data.providers.filter(p => p.isEnabled);
  
  if (enabledProviders.length === 0) {
    return {
      id: 'enabled-providers',
      title: 'Enabled Providers',
      status: 'error',
      message: 'No providers are enabled',
      details: ['At least one provider must be enabled to process requests'],
      icon: IconServer
    };
  }

  return {
    id: 'enabled-providers',
    title: 'Enabled Providers',
    status: 'success',
    message: `${enabledProviders.length} provider(s) enabled`,
    details: enabledProviders.map(p => p.providerName ?? p.providerType?.toString() ?? 'Unknown'),
    icon: IconServer
  };
}

export function checkEnabledProviderKeys(data: ConfigData): CheckResult {
  const enabledKeys = data.allProviderKeys.filter(k => k.isEnabled);
  
  if (enabledKeys.length === 0) {
    return {
      id: 'enabled-keys',
      title: 'Enabled Provider Keys',
      status: 'error',
      message: 'No provider keys are enabled',
      details: ['At least one provider key must be enabled to authenticate with providers'],
      icon: IconKey
    };
  }

  return {
    id: 'enabled-keys',
    title: 'Enabled Provider Keys',
    status: 'success',
    message: `${enabledKeys.length} provider key(s) enabled`,
    icon: IconKey
  };
}

export function checkModelMappings(data: ConfigData): CheckResult {
  if (data.modelMappings.length === 0) {
    return {
      id: 'model-mappings',
      title: 'Model Mappings',
      status: 'error',
      message: 'No models are mapped',
      details: ['At least one model must be mapped to handle requests'],
      icon: IconRobot
    };
  }

  const enabledMappings = data.modelMappings.filter(m => m.isEnabled);
  if (enabledMappings.length === 0) {
    return {
      id: 'model-mappings',
      title: 'Model Mappings',
      status: 'error',
      message: 'No enabled model mappings',
      details: ['At least one model mapping must be enabled'],
      icon: IconRobot
    };
  }

  return {
    id: 'model-mappings',
    title: 'Model Mappings',
    status: 'success',
    message: `${enabledMappings.length} model(s) mapped and enabled`,
    icon: IconRobot
  };
}

export function checkModelCosts(data: ConfigData): CheckResult {
  if (data.modelCosts.length === 0) {
    return {
      id: 'model-costs',
      title: 'Model Cost Configuration',
      status: 'error',
      message: 'No model costs configured',
      details: ['In Models, check for catalog updates to import models and prices. You can also add pricing manually in Model Costs.'],
      icon: IconCurrencyDollar
    };
  }

  // Provider rates vary widely. A single token price floor also flags audio and embedding rates.
  const missing = data.modelCosts.filter(cost => cost.isActive && cost.pricingModel === PricingModel.Standard &&
    isChatPriceType(cost.modelType) && cost.inputCostPerMillionTokens <= 0 && cost.outputCostPerMillionTokens <= 0);
  return {
    id: 'model-costs',
    title: 'Model Cost Configuration',
    status: missing.length ? 'warning' : 'success',
    message: missing.length
      ? `${missing.length} active chat prices have no positive input or output rate`
      : `${data.modelCosts.length} cost configuration(s) defined`,
    details: missing.length ? missing.map(cost => cost.costName) : undefined,
    icon: IconCurrencyDollar
  };
}

export function checkModelCategoriesMapping(data: ConfigData): CheckResult {
  const enabledMappings = data.modelMappings.filter(m => m.isEnabled);
  
  const categories = {
    chat: enabledMappings.filter(m => 
      m.modelAlias.toLowerCase().includes('chat') || 
      m.modelAlias.toLowerCase().includes('gpt') ||
      m.modelAlias.toLowerCase().includes('claude') ||
      m.modelAlias.toLowerCase().includes('llama')
    ),
    image: enabledMappings.filter(m => 
      m.modelAlias.toLowerCase().includes('dall') ||
      m.modelAlias.toLowerCase().includes('image') ||
      m.modelAlias.toLowerCase().includes('midjourney') ||
      m.modelAlias.toLowerCase().includes('stable')
    ),
    video: enabledMappings.filter(m => 
      m.modelAlias.toLowerCase().includes('video') ||
      m.modelAlias.toLowerCase().includes('sora')
    )
  };

  const missingCategories = [];
  if (categories.chat.length === 0) missingCategories.push('Chat');
  if (categories.image.length === 0) missingCategories.push('Image');
  if (categories.video.length === 0) missingCategories.push('Video');

  if (missingCategories.length > 0) {
    return {
      id: 'model-categories',
      title: 'Model Category Coverage',
      status: 'warning',
      message: `Missing models for: ${missingCategories.join(', ')}`,
      details: [
        'Consider adding models for each category to provide full service coverage',
        ...missingCategories.map(cat => `• No ${cat.toLowerCase()} models configured`)
      ],
      icon: IconRobot
    };
  }

  return {
    id: 'model-categories',
    title: 'Model Category Coverage',
    status: 'success',
    message: 'All major model categories covered',
    details: [
      `Chat: ${categories.chat.length} model(s)`,
      `Image: ${categories.image.length} model(s)`,
      `Video: ${categories.video.length} model(s)`
    ],
    icon: IconRobot
  };
}

// Standalone async function for S3 check
export async function checkS3Configuration(): Promise<CheckResult> {
  try {
    const stats = await withAdminClient(async (client) => {
      return client.media.getMediaStats('overall');
    });

    return {
      id: 's3-config',
      title: 'S3 Storage Configuration',
      status: 'success',
      message: 'S3 storage is working',
      details: [
        'Successfully connected to media storage service',
        `Total files: ${stats.totalFiles}`,
        `Total size: ${formatters.fileSize(stats.totalSizeBytes, { binary: true })}`
      ],
      icon: IconDatabase
    };
  } catch (error) {
    return {
      id: 's3-config',
      title: 'S3 Storage Configuration', 
      status: 'warning',
      message: 'Unable to verify S3 storage status',
      details: [
        'Could not test media storage connectivity',
        'S3 may be configured but not accessible',
        'Check S3 credentials and bucket permissions',
        `Error: ${error instanceof Error ? error.message : 'Unknown error'}`
      ],
      icon: IconDatabase
    };
  }
}
