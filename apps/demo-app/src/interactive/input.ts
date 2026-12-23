// No `react-native` import here: the unit tests load this file.

// Its message is for the user. A screen shows it and makes no native call.
export class InputError extends Error {}

export function parseNumber(text: string, name: string): number {
  const trimmed = text.trim();
  const value = Number(trimmed);
  // `Number` alone also accepts an empty text, `0x10`, and `Infinity`.
  if (!/^-?(\d+(\.\d*)?|\.\d+)$/.test(trimmed) || !Number.isFinite(value)) {
    throw new InputError(`${name} must be a number, with a dot as the decimal separator.`);
  }
  return value;
}

export function parseInteger(text: string, name: string, min: number, max: number): number {
  const value = parseNumber(text, name);
  if (!Number.isInteger(value) || value < min || value > max) {
    throw new InputError(`${name} must be a whole number from ${min} to ${max}.`);
  }
  return value;
}

export function hexBytes(bytes: Uint8Array): string {
  return Array.from(bytes, (byte) => byte.toString(16).padStart(2, '0')).join(' ');
}

export function errorText(error: unknown): string {
  if (error instanceof Error) {
    const { code } = error as Error & { code?: string };
    return code ? `${error.message} (${code})` : error.message;
  }
  try {
    return String(error);
  } catch {
    // An object without a prototype cannot become a string.
    return Object.prototype.toString.call(error);
  }
}
