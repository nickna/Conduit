import { ProviderType, type ProviderConfigurationDefinition } from '@/lib/admin-api';
import { batchPreviewRates } from './BatchPricePreview';

const config = (type: ProviderType, multiplier?: number, uniform = false): ProviderConfigurationDefinition => ({
  providerType: type, displayName: type, providerTypeId: 1, requiresApiKey: true,
  requiresEndpoint: false, supportsCustomEndpoint: true, settings: [],
  defaultBatchProcessingMultiplier: multiplier, batchUsesStandardInputForCache: uniform,
});

describe('batch pricing preview from the Admin catalog', () => {
  const rates = { input: 10, output: 20, cached: 2, write: 14, reasoning: 30 };
  it.each([
    [ProviderType.OpenAI, 0.5, false, 1, 7],
    [ProviderType.Groq, 0.5, true, 5, 5],
    [ProviderType.DeepInfra, 0.8, false, 1.6, 11.2],
  ] as const)('shows the provider default and applicable cache rates for %s', (type, m, uniform, read, write) => {
    const result = batchPreviewRates(config(type, m, uniform), rates);
    expect(result?.input).toBeCloseTo(10 * m);
    expect(result?.cached).toBeCloseTo(read);
    expect(result?.write).toBeCloseTo(write);
    expect(result?.reasoning).toBeCloseTo(30 * m);
  });
  it('preserves an explicit override, an explicit free cache rate and ineligibility', () => {
    const price = { ...rates, override: .75, cached: 0 };
    expect(batchPreviewRates(config(ProviderType.DeepInfra, .8), price)).toMatchObject({ input: 7.5, cached: 0 });
    expect(batchPreviewRates(config(ProviderType.OpenAICompatible), price)).toBeNull();
    expect(batchPreviewRates(config(ProviderType.Groq, .5), { ...price, input: 0 })).toBeNull();
    expect(batchPreviewRates(config(ProviderType.Groq, .5), { ...price, write: 1e-11 })).toBeNull();
  });
});
