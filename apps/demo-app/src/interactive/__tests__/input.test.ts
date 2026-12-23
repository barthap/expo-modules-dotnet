import { describe, expect, it } from 'vitest';

import {
  checkFileName,
  errorText,
  hexBytes,
  imageErrorText,
  InputError,
  parseInteger,
  parseNumber,
} from '../input';

describe('parseNumber', () => {
  it('reads a decimal number with a dot', () => {
    expect(parseNumber('2', 'A')).toBe(2);
    expect(parseNumber(' -1.5 ', 'A')).toBe(-1.5);
  });

  // `Number` turns some of these into 0 or NaN, and the call would run with a value nobody typed.
  it.each(['', '  ', '1,5', 'abc', 'Infinity', '0x10', '9'.repeat(400)])(
    'rejects %j and names the field',
    (text) => {
      expect(() => parseNumber(text, 'Dividend')).toThrow(InputError);
      expect(() => parseNumber(text, 'Dividend')).toThrow(/Dividend/);
    }
  );
});

describe('parseInteger', () => {
  it('reads a whole number in the range', () => {
    expect(parseInteger('16', 'Count', 0, 1024)).toBe(16);
    expect(parseInteger('0', 'Count', 0, 1024)).toBe(0);
    expect(parseInteger('1024', 'Count', 0, 1024)).toBe(1024);
  });

  it.each(['1.5', '-1', '1025', ''])('rejects %j and names the field', (text) => {
    expect(() => parseInteger(text, 'Count', 0, 1024)).toThrow(InputError);
    expect(() => parseInteger(text, 'Count', 0, 1024)).toThrow(/Count/);
  });
});

describe('checkFileName', () => {
  it.each(['a.txt', 'zażółć.txt'])('accepts %j', (name) => {
    expect(checkFileName(name)).toBe(name);
  });

  it.each(['', '  ', '.', '..', '../a.txt', 'a/b', 'a\\b'])('rejects %j', (name) => {
    expect(() => checkFileName(name)).toThrow(InputError);
  });
});

describe('hexBytes', () => {
  it('writes two digits for each byte', () => {
    expect(hexBytes(new Uint8Array([0, 255]))).toBe('00 ff');
  });
});

describe('errorText', () => {
  it('adds the code of an error', () => {
    const error = Object.assign(new Error('Cannot divide by zero.'), {
      code: 'ERR_DIVISION_BY_ZERO',
    });
    expect(errorText(error)).toBe('Cannot divide by zero. (ERR_DIVISION_BY_ZERO)');
  });

  it('shows only the message of an error without a code', () => {
    expect(errorText(new Error('Broken'))).toBe('Broken');
  });

  // An empty line looks like a button that does nothing.
  it('shows the name of an error that has no message and no code', () => {
    expect(errorText(new TypeError())).toBe('TypeError');
  });

  it('shows the name and the code of an error that has no message', () => {
    const error = Object.assign(new Error(), { code: 'ERR_UNEXPECTED' });
    expect(errorText(error)).toBe('Error (ERR_UNEXPECTED)');
  });

  it('shows a thrown string as it is', () => {
    expect(errorText('Broken')).toBe('Broken');
  });

  it('does not throw for an object without a prototype', () => {
    expect(errorText(Object.create(null))).toBe('[object Object]');
  });
});

describe('imageErrorText', () => {
  it('adds the error text of the platform', () => {
    expect(imageErrorText('Unknown image format')).toBe(
      'The image did not load: Unknown image format'
    );
  });

  it.each([undefined, null, ''])('ends the sentence when the platform sends %j', (error) => {
    expect(imageErrorText(error)).toBe('The image did not load.');
  });
});
