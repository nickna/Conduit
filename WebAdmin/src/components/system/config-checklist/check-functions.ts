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
  const routes = enabledRoutes(data);
  const providers = new Map(data.providers.map(provider => [provider.id, provider.providerName]));
  const missing = routes.filter(route => !data.providersWithCredentials.has(route.providerId));
  return {
    id: 'enabled-keys',
    title: 'Provider credentials',
    status: missing.length || !routes.length ? 'error' : 'success',
    message: !routes.length ? 'No enabled routes to check' :
      `${routes.length - missing.length} of ${routes.length} enabled routes have credentials`,
    details: missing.map(route =>
      `${route.modelAlias} needs an enabled credential for ${providers.get(route.providerId) ?? 'provider'} (#${route.providerId})`),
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

  const enabledMappings = enabledRoutes(data);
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

  // Imported catalog entries can be inactive, unpriced or unrelated to a configured route.
  const enabled = enabledRoutes(data);
  const now = Date.now();
  const current = data.modelCosts.filter(cost => cost.isActive &&
    Date.parse(cost.effectiveDate) <= now && (!cost.expiryDate || Date.parse(cost.expiryDate) > now));
  const issues = new Set<string>();
  for (const mapping of enabled) {
    const price = current.find(cost =>
      cost.modelProviderTypeAssociationIds.includes(mapping.modelProviderTypeAssociationId));
    if (!price) {
      issues.add(`${mapping.modelAlias} has no current price`);
    } else if (price.pricingModel === PricingModel.Standard && isChatPriceType(price.modelType) &&
      price.inputCostPerMillionTokens <= 0 && price.outputCostPerMillionTokens <= 0) {
      issues.add(`${mapping.modelAlias} has no positive input or output rate`);
    }
  }

  return {
    id: 'model-costs',
    title: 'Model Cost Configuration',
    status: issues.size ? 'warning' : 'success',
    message: issues.size
      ? `${issues.size} pricing issue(s) on enabled routes`
      : `${enabled.length} enabled route(s) priced`,
    details: issues.size ? [...issues] : undefined,
    icon: IconCurrencyDollar
  };
}

export function enabledRoutes(data: Pick<ConfigData, 'modelMappings' | 'providers'>) {
  const disabled = new Set(data.providers.filter(provider => !provider.isEnabled).map(provider => provider.id));
  return data.modelMappings.filter(mapping => mapping.isEnabled &&
    mapping.provider?.isEnabled !== false && !disabled.has(mapping.providerId));
}

export function checkModelCategoriesMapping(data: ConfigData): CheckResult {
  const routes = enabledRoutes(data);
  const missing: string[] = [];
  if (!routes.some(m => m.capabilities?.supportsChat)) missing.push('Chat');
  if (!routes.some(m => m.capabilities?.supportsImageGeneration)) missing.push('Image');
  if (!routes.some(m => m.capabilities?.supportsVideoGeneration)) missing.push('Video');

  return {
    id: 'model-categories',
    title: 'Model Category Coverage',
    status: missing.length ? 'warning' : 'success',
    message: missing.length ? `Missing models for: ${missing.join(', ')}` : 'All major model categories covered',
    details: missing.map(category => `Enable a mapping with ${category.toLowerCase()} support`),
    icon: IconRobot
  };
}

export async function checkS3Configuration(): Promise<CheckResult> {
  try {
    const [stats, cleanup] = await withAdminClient(client => Promise.all([
      client.media.getMediaStats('overall'),
      client.media.getCleanupServiceStatus()
    ]));
    const blocked = cleanup.storageBackend === 'InMemory' && stats.totalFiles > 0;
    const mode = cleanup.isDryRunMode ? 'dry run' : 'enabled';
    return {
      id: 's3-config',
      title: 'Media Storage',
      status: blocked ? 'warning' : 'success',
      message: blocked ? 'Configure persistent storage before media cleanup' : `Storage backend: ${cleanup.storageBackend}`,
      details: [
        `Total files: ${stats.totalFiles}`,
        `Total size: ${formatters.fileSize(stats.totalSizeBytes, { binary: true })}`,
        `Cleanup: ${cleanup.isEnabled ? mode : 'disabled'}`
      ],
      icon: IconDatabase
    };
  } catch {
    return {
      id: 's3-config',
      title: 'Media Storage',
      status: 'warning',
      message: 'Unable to verify media storage configuration',
      icon: IconDatabase
    };
  }
}
