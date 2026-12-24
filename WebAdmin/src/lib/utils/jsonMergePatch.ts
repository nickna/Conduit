function isObject(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

/** Parse a JSON object from an editor. A blank editor removes all original fields. */
export function parseJsonObject(text: string): Record<string, unknown> {
  if (!text.trim()) return {};
  const value: unknown = JSON.parse(text);
  if (!isObject(value)) throw new Error('Enter a JSON object.');
  return value;
}

/** Build an Admin JSON merge patch. Arrays are replaced as a unit and null removes a member. */
export function jsonMergePatch(
  original: Record<string, unknown> | null | undefined,
  edited: Record<string, unknown>,
): Record<string, unknown> {
  const changes = new Map<string, unknown>();
  for (const key of Object.keys(original ?? {})) {
    if (!Object.hasOwn(edited, key)) changes.set(key, null);
  }
  for (const [key, value] of Object.entries(edited)) {
    const previous = original && Object.hasOwn(original, key) ? original[key] : undefined;
    if (isObject(value) && isObject(previous)) {
      const nested = jsonMergePatch(previous, value);
      if (Object.keys(nested).length) changes.set(key, nested);
    } else if (JSON.stringify(previous) !== JSON.stringify(value)) {
      changes.set(key, value);
    }
  }
  return Object.fromEntries(changes);
}
