// No `react-native` import here: the unit tests load this file.
import { errorText as checkErrorText } from '../checks/gallery';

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

// The text of a check error, with the code that the user needs to look it up.
export function errorText(error: unknown): string {
  if (!(error instanceof Error)) {
    return checkErrorText(error);
  }
  const { code } = error as Error & { code?: string };
  // An error with no message would show as an empty line.
  const message = checkErrorText(error) || error.name;
  return code ? `${message} (${code})` : message;
}

// Some platforms send no error text for an image that does not load.
export function imageErrorText(error: unknown): string {
  const failure = 'The image did not load';
  return error ? `${failure}: ${errorText(error)}` : `${failure}.`;
}

// A path in the name would let a call change a file outside the folder of the screen.
// @ref docs/specs/demo-app.md "Demo File Changes Stay In One Folder"
export function checkFileName(name: string): string {
  if (name.trim() === '' || name === '.' || name === '..' || /[/\\]/.test(name)) {
    throw new InputError(
      'A file name cannot be empty, ".", or "..", and cannot contain "/" or "\\".'
    );
  }
  return name;
}
