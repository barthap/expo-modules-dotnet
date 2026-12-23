import { describe, expect, it } from 'vitest';

import { expectEqual, expectError, expectMatch, expectThrow } from '../expect';

describe('expectEqual', () => {
  it.each([
    ['numbers', 32, 32],
    ['strings', 'a', 'a'],
    ['undefined', undefined, undefined],
    ['NaN', NaN, NaN],
    ['zero and negative zero', -0, 0],
    ['objects with other key order', { a: 1, b: { c: 'x' } }, { b: { c: 'x' }, a: 1 }],
    ['arrays', [1, [2, 'x']], [1, [2, 'x']]],
    ['bytes', new Uint8Array([1, 2]), new Uint8Array([1, 2])],
  ])('passes for equal %s', (_, actual, expected) => {
    expect(() => expectEqual(actual, expected)).not.toThrow();
  });

  // Each pair is one that a loose comparison would report as a pass.
  it.each([
    ['a number and a string', 1, '1'],
    ['NaN and null', NaN, null],
    ['bytes and an array', new Uint8Array([1]), [1]],
    ['an array and bytes', [1], new Uint8Array([1])],
    ['an undefined value and a missing key', { a: undefined }, {}],
    ['a missing key and an undefined value', {}, { a: undefined }],
    ['other keys with undefined values', { a: undefined }, { b: undefined }],
    ['an array and an object', [1], { 0: 1 }],
    ['arrays of different length', [1], [1, 2]],
    ['a hole and a value', new Array(1), [5]],
    ['bytes with one difference', new Uint8Array([1, 2]), new Uint8Array([1, 3])],
    ['bytes of different length', new Uint8Array([1]), new Uint8Array([1, 0])],
    ['a nested difference', { a: [{ b: 1 }] }, { a: [{ b: 2 }] }],
    ['different symbol keys', { [Symbol.for('a')]: 1 }, {}],
  ])('fails for %s', (_, actual, expected) => {
    expect(() => expectEqual(actual, expected)).toThrow(/^expected .*, got /);
  });

  it('names the expected and the actual value', () => {
    expect(() => expectEqual(0, 32)).toThrow(new Error('expected 32, got 0'));
  });

  it('shows values that JSON would hide or change', () => {
    expect(() => expectEqual({ a: undefined, b: [NaN, 'x'] }, new Uint8Array([1, 2]))).toThrow(
      new Error('expected Uint8Array [1, 2], got {"a": undefined, "b": [NaN, "x"]}')
    );
  });

  // These have no own keys, so a key comparison would report any two as equal.
  it.each([
    ['Date', new Date(0), new Date(1)],
    ['Map', new Map(), new Map()],
    ['ArrayBuffer', new ArrayBuffer(1), new ArrayBuffer(2)],
    ['Date', new Date(0), {}],
    ['Set', {}, new Set()],
    ['Function', () => 1, () => 2],
  ])('rejects the unsupported kind %s', (kind, actual, expected) => {
    expect(() => expectEqual(actual, expected)).toThrow(
      new Error(`expectEqual does not support ${kind} values`)
    );
  });
});

describe('expectMatch', () => {
  it('passes for a match, also a second time with a global pattern', () => {
    const pattern = /b/g;
    expectMatch('abc', pattern);
    expect(() => expectMatch('abc', pattern)).not.toThrow();
  });

  it('names the pattern and the actual text', () => {
    expect(() => expectMatch('abc', /^x/)).toThrow(new Error('expected /^x/, got "abc"'));
  });

  it('fails for a value that is not a string', () => {
    // A native call can return another type than its declaration says.
    expect(() => expectMatch(5 as unknown as string, /5/)).toThrow(new Error('expected /5/, got 5'));
  });
});

describe('expectError', () => {
  it('returns the error of a sync throw', async () => {
    const error = new Error('sync');
    await expect(
      expectError(() => {
        throw error;
      })
    ).resolves.toBe(error);
  });

  it('returns the error of a rejection', async () => {
    const error = new Error('async');
    await expect(expectError(() => Promise.reject(error))).resolves.toBe(error);
  });

  it.each([
    ['returns', () => 1],
    ['resolves', () => Promise.resolve()],
  ])('fails for an action that %s', async (_, action) => {
    await expect(expectError(action)).rejects.toThrow(new Error('expected an error, got none'));
  });
});

describe('expectThrow', () => {
  it('returns the thrown value', () => {
    const error = new Error('boom');
    const thrown = expectThrow(() => {
      throw error;
    });
    expect(thrown).toBe(error);
  });

  it('fails when nothing is thrown', () => {
    expect(() => expectThrow(() => 1)).toThrow('expected a synchronous error, got none');
  });

  // Vitest fails the run when the rejection stays unhandled.
  it('fails for a rejected promise', async () => {
    expect(() => expectThrow(() => Promise.reject(new Error('late')))).toThrow(
      'expected a synchronous error, got none'
    );
    await new Promise((resolve) => setTimeout(resolve, 0));
  });
});
