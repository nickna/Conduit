/** PostgreSQL numeric(18,10), as serialized in a JSON number by the Admin client. */
export function isBatchTokenRate(value: unknown): boolean {
  return typeof value === 'number' && value >= 0 && value < 100_000_000 && Number(value.toFixed(10)) === value;
}

export const isChatPriceType = (type: string) => ['chat', 'text'].includes(type.toLowerCase());
