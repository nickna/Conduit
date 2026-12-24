// Compare exact decimal values without expanding the exponent or converting the
// source significand to a JS number. Formatting differences are immaterial.
export function decimalIdentity(text: string): string | undefined {
  const match = /^([+-]?)([0-9]*)(?:\.([0-9]*))?(?:[eE]([+-]?[0-9]+))?$/.exec(text);
  if (!match || !(match[2] || match[3])) return undefined;
  const fraction = match[3] ?? '';
  const digits = (match[2] + fraction).replace(/^0+/, '');
  if (!digits) return '0';
  const significant = digits.replace(/0+$/, '');
  const power = Number(match[4] ?? 0) - fraction.length + digits.length - significant.length;
  return `${match[1] === '-' ? '-' : ''}${significant}e${power}`;
}

// Check before parsing the JSON loses digits. Ignore quoted strings, including
// embedded numeric aliases and escaped quotes in pricing rule descriptions.
export function parseExactPricingJson(text: string): unknown {
  const parsed: unknown = JSON.parse(text);
  const tokens = /"(?:[^"\\]|\\.)*"|-?\d+(?:\.\d+)?(?:[eE][+-]?\d+)?/g;
  for (const [token] of text.matchAll(tokens)) {
    if (token.startsWith('"')) continue;
    const value = Number(token);
    if (!Number.isFinite(value) || decimalIdentity(token) !== decimalIdentity(JSON.stringify(value))) {
      throw new Error('The browser cannot preserve the exact amount. Use a decimal-aware client with the Admin JSON API.');
    }
  }
  return parsed;
}
