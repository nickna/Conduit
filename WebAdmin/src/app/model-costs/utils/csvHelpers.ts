import { isBatchTokenRate, isChatPriceType } from './batchTokenRate';
import { ModelTypeUtils } from '@/lib/admin-api/models/modelType';
import { PricingModel, type CreateModelCostDto } from '@/lib/admin-api/models/modelCost';
import { decimalIdentity } from '@/lib/admin-api/utils/exactPricing';
import { modelCostFormValidation } from './modelCostForm';
import type { ModelCost } from '../types/modelCost';
import { downloadBlob } from '@/lib/utils/export';

export interface ParsedModelCost {
  costName: string;
  modelAliases: string[];
  modelType: string;
  pricingModel: PricingModel;
  pricingConfiguration?: string;
  associationIds?: number[];
  snapshot: boolean;
  audioCostPerMinute?: number;
  audioCostPerThousandCharacters?: number;
  inputCostPerMillion: number;
  outputCostPerMillion: number;
  cachedInputCostPerMillion?: number;
  cachedInputWriteCostPerMillion?: number;
  reasoningCostPerMillion?: number;
  embeddingCostPerMillion?: number;
  batchProcessingMultiplier?: number;
  supportsBatchProcessing: boolean;
  searchUnitCostPer1K?: number;
  priority: number;
  active: boolean;
  description?: string;
  // Validation
  isValid: boolean;
  errors: string[];
  // Tracking
  rowNumber: number;
  isSkipped?: boolean;
  skipReason?: string;
}

export const parseCSVLine = (line: string): string[] => {
  const result: string[] = [];
  let current = '';
  let inQuotes = false;
  
  for (let i = 0; i < line.length; i++) {
    const char = line[i];
    const nextChar = line[i + 1];
    
    if (char === '"' && nextChar === '"' && inQuotes) {
      current += '"';
      i++; // Skip next quote
    } else if (char === '"') {
      inQuotes = !inQuotes;
    } else if (char === ',' && !inQuotes) {
      result.push(current.trim());
      current = '';
    } else {
      current += char;
    }
  }
  
  result.push(current.trim());
  return result;
};

// Split records only outside quoted fields. Descriptions and JSON may span lines.
function csvRecords(text: string) {
  const lines: string[] = [];
  let start = 0;
  let quoted = false;
  for (let i = 0; i < text.length; i++) {
    if (text[i] === '"') quoted = !quoted;
    if (!quoted && text[i] === '\n') {
      if (text.slice(start, i).trim()) lines.push(text.slice(start, i));
      start = i + 1;
    }
  }
  if (quoted) throw new Error('Unclosed quoted field in pricing CSV.');
  if (text.slice(start).trim()) lines.push(text.slice(start));
  return lines;
}

export const parseCSVContent = (text: string): ParsedModelCost[] => {
  const lines = csvRecords(text);
  if (lines.length < 2) {
    throw new Error('CSV file must contain headers and at least one data row');
  }

  // Parse headers
  const headers = parseCSVLine(lines[0]).map(h => h.trim().toLowerCase());
  if (new Set(headers).size !== headers.length) throw new Error('Duplicate CSV column.');
  const snapshot = headers.some(h => ['pricing model', 'pricing configuration', 'association ids',
    'audio cost (per minute)', 'audio cost (per thousand characters)'].includes(h));
  const requiredHeaders = snapshot ? MODEL_COST_EXPORT_HEADERS.map(h => h.toLowerCase())
    : ['cost name', 'associated model aliases', 'model type', 'input cost (per million tokens)', 'output cost (per million tokens)'];
  
  for (const required of requiredHeaders) {
    if (!headers.includes(required)) {
      throw new Error(`Missing required column: ${required}`);
    }
  }

  // Parse data rows
  const parsed: ParsedModelCost[] = [];
  
  for (let i = 1; i < lines.length; i++) {
    const values = parseCSVLine(lines[i]);
    const rowNumber = i + 1;
    
    // Handle malformed rows
    if (values.length !== headers.length) {
      parsed.push({
        costName: '',
        modelAliases: [],
        modelType: '',
        pricingModel: PricingModel.Standard,
        snapshot,
        inputCostPerMillion: 0,
        outputCostPerMillion: 0,
        priority: 0,
        active: false,
        supportsBatchProcessing: false,
        isValid: false,
        errors: [`Row has ${values.length} columns but expected ${headers.length}`],
        rowNumber,
        isSkipped: true,
        skipReason: `Malformed row: expected ${headers.length} columns, got ${values.length}`,
      });
      continue;
    }

    const row: Record<string, string> = {};
    headers.forEach((header, index) => {
      row[header] = values[index];
    });

    const errors: string[] = [];
    const parseRate = (column: string, defaultValue?: number): number | undefined => {
      const text = row[column]?.trim();
      if (!text) return defaultValue;
      const value = Number(text);
      const exact = decimalIdentity(text);
      if (exact === undefined || !Number.isFinite(value)) {
        errors.push(`Invalid decimal in ${column}.`);
      } else if (exact !== decimalIdentity(JSON.stringify(value))) {
        errors.push(`The browser cannot preserve the exact amount in ${column}. Use a decimal-aware client with the Admin JSON API.`);
      } else return value;
      return defaultValue;
    };

    const pricingModel = Object.values(PricingModel).find(m => m === row['pricing model']) ?? PricingModel.Standard;
    if (snapshot && pricingModel !== row['pricing model']) errors.push('Unknown or missing pricing model.');
    const pricingConfiguration = row['pricing configuration'] || undefined;
    const configError = modelCostFormValidation.pricingConfiguration(pricingConfiguration ?? '', { pricingModel });
    if (configError) errors.push(configError);
    const associationIds = row['association ids']?.split(',').map(id => Number(id.trim()));
    if (associationIds?.some(id => !Number.isSafeInteger(id) || id < 1)) errors.push('Invalid association IDs.');
    for (const column of ['active', 'supports batch processing']) {
      if ((snapshot || row[column]) && !['true', 'yes', 'false', 'no'].includes(row[column].toLowerCase())) {
        errors.push(`Invalid ${column}. Use true or false.`);
      }
    }
    if (!row['input cost (per million tokens)'] || !row['output cost (per million tokens)']) {
      errors.push('Input and output token rates are required. Enter zero when unused.');
    }
    const cost: ParsedModelCost = {
      snapshot,
      pricingModel,
      pricingConfiguration,
      associationIds,
      audioCostPerMinute: parseRate('audio cost (per minute)'),
      audioCostPerThousandCharacters: parseRate('audio cost (per thousand characters)'),
      costName: row['cost name']?.trim() ?? '',
      modelAliases: parseCSVLine(row['associated model aliases']).filter(Boolean),
      modelType: isChatPriceType(row['model type'] ?? 'chat') ? 'chat' : row['model type']?.trim().toLowerCase(),
      inputCostPerMillion: parseRate('input cost (per million tokens)', 0) ?? 0,
      outputCostPerMillion: parseRate('output cost (per million tokens)', 0) ?? 0,
      cachedInputCostPerMillion: parseRate('cached input cost (per million tokens)'),
      cachedInputWriteCostPerMillion: parseRate('cache write cost (per million tokens)'),
      reasoningCostPerMillion: parseRate('reasoning cost (per million tokens)'),
      embeddingCostPerMillion: parseRate('embedding cost (per million tokens)'),
      batchProcessingMultiplier: parseRate('batch processing multiplier'),
      supportsBatchProcessing: row['supports batch processing']?.toLowerCase() === 'yes' || row['supports batch processing']?.toLowerCase() === 'true',
      searchUnitCostPer1K: parseRate('search unit cost (per 1k units)'),
      priority: Number(row['priority'] || 0),
      active: !row['active'] || row['active']?.toLowerCase() === 'yes' || row['active']?.toLowerCase() === 'true',
      description: row['description']?.trim(),
      isValid: true,
      errors: [],
      rowNumber,
    };

    // Validate row
    if (!cost.costName) errors.push('Cost name is required');
    if (cost.modelAliases.length === 0) errors.push('At least one model alias is required');
    if (!['chat', 'embedding', 'image', 'audio', 'video'].includes(cost.modelType)) {
      errors.push(`Invalid model type: ${cost.modelType}. Must be one of: chat, embedding, image, audio, video`);
    }
    if (!Number.isInteger(cost.priority) || cost.priority < 0 || cost.priority > 2147483647) errors.push('Priority must be a non-negative integer.');
    if (!snapshot && cost.modelType !== 'chat') errors.push('Use the current CSV export to include the full pricing configuration.');
    const tokenRates = [cost.inputCostPerMillion, cost.outputCostPerMillion, cost.cachedInputCostPerMillion,
      cost.cachedInputWriteCostPerMillion, cost.reasoningCostPerMillion, cost.embeddingCostPerMillion];
    if (tokenRates.some(rate => rate !== undefined && !isBatchTokenRate(rate))) {
      errors.push('Token rates must be nonnegative, below 100,000,000 and have at most ten decimals.');
    }
    const otherRates = [cost.audioCostPerMinute, cost.audioCostPerThousandCharacters, cost.searchUnitCostPer1K];
    if (otherRates.some(rate => rate !== undefined && (rate < 0 || rate >= 1e10 || Number(rate.toFixed(8)) !== rate))) {
      errors.push('Audio and search rates must be nonnegative, below 10,000,000,000 and have at most eight decimals.');
    }
    if (cost.batchProcessingMultiplier !== undefined && (!(cost.batchProcessingMultiplier > 0 && cost.batchProcessingMultiplier < 1) ||
        Number(cost.batchProcessingMultiplier.toFixed(4)) !== cost.batchProcessingMultiplier)) errors.push('Batch multiplier must be strictly between 0 and 1 with at most four decimals.');
    if (cost.supportsBatchProcessing && cost.modelType === 'chat' && pricingModel === PricingModel.Standard &&
      (!cost.inputCostPerMillion || !cost.outputCostPerMillion)) errors.push('Batch token prices require positive input and output rates.');

    cost.isValid = errors.length === 0;
    cost.errors = errors;

    parsed.push(cost);
  }

  // Check for duplicates
  const seenCostNames = new Set<string>();
  parsed.forEach(cost => {
    if (cost.isValid && seenCostNames.has(cost.costName)) {
      cost.isValid = false;
      cost.errors.push(`Duplicate cost name: ${cost.costName}`);
    } else if (cost.isValid) {
      seenCostNames.add(cost.costName);
    }
  });

  return parsed;
};

export const downloadFile = (blob: Blob, filename: string) => {
  downloadBlob(blob, filename);
};

const MODEL_COST_EXPORT_HEADERS = [
  'Cost Name',
  'Associated Model Aliases',
  'Model Type',
  'Input Cost (per million tokens)',
  'Output Cost (per million tokens)',
  'Cached Input Cost (per million tokens)',
  'Cache Write Cost (per million tokens)',
  'Embedding Cost (per million tokens)',
  'Search Unit Cost (per 1K units)',
  'Supports Batch Processing',
  'Batch Processing Multiplier',
  'Priority',
  'Active',
  'Description',
  'Reasoning Cost (per million tokens)',
  'Pricing Model',
  'Pricing Configuration',
  'Association IDs',
  'Audio Cost (per minute)',
  'Audio Cost (per thousand characters)',
] as const;

function escapeCsvValue(value: unknown): string {
  let text = '';
  if (typeof value === 'string') text = value;
  else if (typeof value === 'number' || typeof value === 'boolean' || typeof value === 'bigint') text = String(value);
  else if (value !== null && value !== undefined) text = JSON.stringify(value);
  return /[",\r\n]/.test(text) ? `"${text.replaceAll('"', '""')}"` : text;
}

/** Serialize current model-cost data using the same columns accepted by the importer. */
export function serializeModelCostsToCsv(costs: ModelCost[]): string {
  const rows = costs.map(cost => [
    cost.costName,
    cost.associatedModelAliases.map(escapeCsvValue).join(','),
    cost.modelType,
    cost.inputCostPerMillionTokens,
    cost.outputCostPerMillionTokens,
    cost.cachedInputCostPerMillionTokens,
    cost.cachedInputWriteCostPerMillionTokens,
    cost.embeddingCostPerMillionTokens,
    cost.costPerSearchUnit,
    cost.supportsBatchProcessing,
    cost.batchProcessingMultiplier,
    cost.priority,
    cost.isActive,
    cost.description,
    cost.reasoningCostPerMillionTokens,
    cost.pricingModel,
    cost.pricingConfiguration,
    cost.modelProviderTypeAssociationIds.join(','),
    cost.audioCostPerMinute,
    cost.audioCostPerThousandCharacters,
  ]);

  return [MODEL_COST_EXPORT_HEADERS, ...rows]
    .map(row => row.map(escapeCsvValue).join(','))
    .join('\r\n');
}

export function priceForImport(item: ParsedModelCost): CreateModelCostDto {
  if (!item.isValid || !ModelTypeUtils.isValidModelType(item.modelType)) throw new Error('Correct invalid CSV rows before importing.');
  return {
    costName: item.costName,
    modelType: item.modelType,
    pricingModel: item.pricingModel,
    pricingConfiguration: item.pricingConfiguration,
    inputCostPerMillionTokens: item.inputCostPerMillion,
    outputCostPerMillionTokens: item.outputCostPerMillion,
    cachedInputCostPerMillionTokens: item.cachedInputCostPerMillion,
    cachedInputWriteCostPerMillionTokens: item.cachedInputWriteCostPerMillion,
    reasoningCostPerMillionTokens: item.reasoningCostPerMillion,
    embeddingCostPerMillionTokens: item.embeddingCostPerMillion,
    audioCostPerMinute: item.audioCostPerMinute,
    audioCostPerThousandCharacters: item.audioCostPerThousandCharacters,
    costPerSearchUnit: item.searchUnitCostPer1K,
    supportsBatchProcessing: item.supportsBatchProcessing,
    batchProcessingMultiplier: item.batchProcessingMultiplier,
    priority: item.priority,
    description: item.description,
    isActive: item.active,
  };
}
