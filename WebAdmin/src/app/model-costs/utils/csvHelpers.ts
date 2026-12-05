import { isBatchTokenRate, isChatPriceType } from './batchTokenRate';
import type { ModelCost } from '../types/modelCost';
import { downloadBlob } from '@/lib/utils/export';

export interface ParsedModelCost {
  costName: string;
  modelAliases: string[];
  modelType: string;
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

// Compare exact decimal values without expanding the exponent or converting the
// source significand to a JS number. Formatting differences are immaterial.
function decimalIdentity(text: string): string | undefined {
  const match = /^([+-]?)([0-9]*)(?:\.([0-9]*))?(?:[eE]([+-]?[0-9]+))?$/.exec(text);
  if (!match || !(match[2] || match[3])) return undefined;
  const fraction = match[3] ?? '';
  const digits = (match[2] + fraction).replace(/^0+/, '');
  if (!digits) return '0';
  const significant = digits.replace(/0+$/, '');
  const power = Number(match[4] ?? 0) - fraction.length + digits.length - significant.length;
  return `${match[1] === '-' ? '-' : ''}${significant}e${power}`;
}

export const parseCSVContent = (text: string): ParsedModelCost[] => {
  const lines = text.split('\n').filter(line => line.trim());
  
  if (lines.length < 2) {
    throw new Error('CSV file must contain headers and at least one data row');
  }

  // Parse headers
  const headers = parseCSVLine(lines[0]).map(h => h.trim().toLowerCase());
  const requiredHeaders = ['cost name', 'associated model aliases', 'model type'];
  
  for (const required of requiredHeaders) {
    if (!headers.some(h => h.includes(required))) {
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
        errors.push(`The browser cannot preserve the exact amount in ${column}. Use the Admin API model-cost file import for full precision.`);
      } else return value;
      return defaultValue;
    };

    // Priority is not a monetary input.
    const parseNumericValue = (value: string | undefined, defaultValue?: number): number | undefined => {
      if (!value || value.trim() === '') return defaultValue;
      const parsed = parseFloat(value);
      return isNaN(parsed) ? defaultValue : parsed;
    };

    const cost: ParsedModelCost = {
      costName: row['cost name']?.trim() ?? '',
      modelAliases: row['associated model aliases']?.split(',').map(a => a.trim()).filter(a => a) ?? [],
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
      priority: parseNumericValue(row['priority'], 0) ?? 0,
      active: row['active']?.toLowerCase() === 'yes' || row['active']?.toLowerCase() === 'true',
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
    if (cost.priority < 0) errors.push('Priority must be non-negative');
    
    // Cost validation
    if (cost.inputCostPerMillion < 0) errors.push('Input cost cannot be negative');
    if (cost.outputCostPerMillion < 0) errors.push('Output cost cannot be negative');
    if (cost.cachedInputCostPerMillion !== undefined && cost.cachedInputCostPerMillion < 0) errors.push('Cached input cost cannot be negative');
    if (cost.cachedInputWriteCostPerMillion !== undefined && cost.cachedInputWriteCostPerMillion < 0) errors.push('Cache write cost cannot be negative');
    if (cost.embeddingCostPerMillion !== undefined && cost.embeddingCostPerMillion < 0) errors.push('Embedding cost cannot be negative');
    if (cost.batchProcessingMultiplier !== undefined && (!(cost.batchProcessingMultiplier > 0 && cost.batchProcessingMultiplier < 1) ||
        Number(cost.batchProcessingMultiplier.toFixed(4)) !== cost.batchProcessingMultiplier)) errors.push('Batch multiplier must be strictly between 0 and 1 with at most four decimals.');
    if (cost.searchUnitCostPer1K !== undefined && cost.searchUnitCostPer1K < 0) errors.push('Search unit cost cannot be negative');
    
    // Batch-enabled token prices follow the same database bounds as the API.
    const native = cost.supportsBatchProcessing && cost.modelType === 'chat';
    if (native && (!(cost.inputCostPerMillion > 0 && cost.outputCostPerMillion > 0) ||
        ![cost.inputCostPerMillion, cost.outputCostPerMillion, cost.cachedInputCostPerMillion,
          cost.cachedInputWriteCostPerMillion, cost.reasoningCostPerMillion].every(n => n === undefined || isBatchTokenRate(n))))
      errors.push('Invalid batch token rate. Use positive input/output and nonnegative rates below 100,000,000 with at most ten decimals.');
    if (!native && cost.inputCostPerMillion > 1000000) errors.push('Input cost seems unreasonably high (>$1,000,000 per million tokens)');
    if (!native && cost.outputCostPerMillion > 1000000) errors.push('Output cost seems unreasonably high (>$1,000,000 per million tokens)');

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
    cost.associatedModelAliases.join(','),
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
  ]);

  return [MODEL_COST_EXPORT_HEADERS, ...rows]
    .map(row => row.map(escapeCsvValue).join(','))
    .join('\r\n');
}
