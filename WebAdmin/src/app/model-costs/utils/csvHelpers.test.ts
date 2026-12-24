import presets from './pricingPresets.json';
import { preparePriceImport } from '../hooks/useModelCostsApi';
import { parseCSVContent, parseCSVLine, serializeModelCostsToCsv } from './csvHelpers';
import { ModelType, PricingModel } from '@/lib/admin-api';

describe('model cost CSV helpers', () => {
  it('parses quoted aliases and supported pricing fields', () => {
    const csv = `Cost Name,Associated Model Aliases,Model Type,Input Cost (per million tokens),Output Cost (per million tokens),Cached Input Cost (per million tokens),Search Unit Cost (per 1K units),Active\nExample,"model-a,model-b",chat,1.5,2.5,0.5,0.25,true`;
    const [cost] = parseCSVContent(csv);

    expect(cost).toMatchObject({
      costName: 'Example',
      modelAliases: ['model-a', 'model-b'],
      cachedInputCostPerMillion: 0.5,
      searchUnitCostPer1K: 0.25,
      active: true,
      isValid: true,
    });
  });

  it('round-trips the exported columns through the importer', () => {
    const csv = serializeModelCostsToCsv([{
      id: 1,
      costName: 'Pricing, "quoted"',
      pricingModel: PricingModel.Standard,
      associatedModelAliases: ['model-a'],
      modelProviderTypeAssociationIds: [10],
      inputCostPerMillionTokens: 0.0000000001,
      reasoningCostPerMillionTokens: 2.3456789012,
      outputCostPerMillionTokens: 2,
      createdAt: '2026-01-01T00:00:00Z',
      updatedAt: '2026-01-01T00:00:00Z',
      effectiveDate: '2026-01-01T00:00:00Z',
      modelType: ModelType.Chat,
      isActive: true,
      priority: 0,
      supportsBatchProcessing: false,
    }]);

    expect(parseCSVContent(csv)[0]).toMatchObject({
      costName: 'Pricing, "quoted"',
      modelAliases: ['model-a'],
      inputCostPerMillion: 0.0000000001,
      reasoningCostPerMillion: 2.3456789012,
      outputCostPerMillion: 2,
      isValid: true,
    });
  });

  it('refuses a decimal changed by browser JSON serialization but accepts equivalent decimal notation', () => {
    const csv = [
      'Cost Name,Associated Model Aliases,Model Type,Input Cost (per million tokens),Output Cost (per million tokens),Reasoning Cost (per million tokens),Supports Batch Processing',
      'Rounded,alias,chat,1,2,12345678.1234567891,true',
      'Exact,alias,chat,+0001.2500e-1,2.50,1e-10,true',
    ].join('\n');
    const [rounded, exact] = parseCSVContent(csv);
    expect(rounded.isValid).toBe(false);
    expect(rounded.errors.join(' ')).toContain('cannot preserve the exact amount in reasoning cost');
    expect(exact).toMatchObject({ isValid: true, inputCostPerMillion: .125, reasoningCostPerMillion: 1e-10 });
  });

  it('handles escaped quotes', () => {
    expect(parseCSVLine('model,"value with ""quotes"""')).toEqual(['model', 'value with "quotes"']);
  });
});

const media = {
  id: 1, costName: 'Video', modelType: ModelType.Video, pricingModel: PricingModel.PerSecondVideo,
  associatedModelAliases: ['video-v1'], modelProviderTypeAssociationIds: [21],
  pricingConfiguration: JSON.stringify(presets.perSecondVideo, null, 2),
  audioCostPerMinute: 0.00000001, audioCostPerThousandCharacters: 0.056,
  isActive: false, priority: 4, supportsBatchProcessing: false, description: 'First line\n"quoted"',
  inputCostPerMillionTokens: 0, outputCostPerMillionTokens: 0,
  createdAt: '2026-04-12', updatedAt: '2026-04-12', effectiveDate: '2026-04-12',
};
const lookup = { identifiers: new Map([[21, 'video-v1'], [22, 'video-v1']]) };

it('round trips a complete snapshot including multiline JSON, audio, status and assignments', () => {
  const rows = parseCSVContent(serializeModelCostsToCsv([media]));
  expect(rows[0]).toMatchObject({ isValid: true, snapshot: true });
  expect(preparePriceImport(rows, lookup).costs[0]).toMatchObject({
    pricingModel: media.pricingModel, pricingConfiguration: media.pricingConfiguration, modelType: media.modelType,
    costName: media.costName, audioCostPerMinute: media.audioCostPerMinute,
    audioCostPerThousandCharacters: media.audioCostPerThousandCharacters,
    description: media.description, priority: media.priority, isActive: false, modelProviderTypeAssociationIds: [21],
  });
});

it('checks exact IDs even for duplicate names, unrouted identifiers and aliases containing commas', () => {
  const rows = parseCSVContent(serializeModelCostsToCsv([media]));
  expect(preparePriceImport(rows, { identifiers: new Map() }).costs).toHaveLength(0);
  expect(preparePriceImport(rows, { identifiers: new Map([[21, 'different']]) }).costs).toHaveLength(0);
  const identifier = 'video,pro';
  const [complex] = parseCSVContent(serializeModelCostsToCsv([{ ...media, associatedModelAliases: [identifier] }]));
  expect(complex.modelAliases).toEqual([identifier]);
  expect(preparePriceImport(rows, lookup).costs[0].modelProviderTypeAssociationIds).toEqual([21]);
  expect(() => preparePriceImport([...rows, ...rows], lookup)).toThrow(/More than one price/);
});

it('rejects lossy JSON numbers and incomplete legacy media rows', () => {
  const csv = serializeModelCostsToCsv([{ ...media, pricingConfiguration: '{"baseRate":12345678.1234567891}' }]);
  expect(parseCSVContent(csv)[0].errors.join(' ')).toContain('cannot preserve the exact amount');
  const legacy = 'Cost Name,Associated Model Aliases,Model Type,Input Cost (per million tokens),Output Cost (per million tokens)\nMedia,video,video,0,0';
  expect(parseCSVContent(legacy)[0].isValid).toBe(false);
});
