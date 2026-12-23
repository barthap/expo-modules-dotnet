export function expectEqual(actual: unknown, expected: unknown): void {
  if (!equals(actual, expected)) {
    throw mismatch(format(expected), actual);
  }
}

export function expectMatch(actual: string, pattern: RegExp): void {
  // A global pattern keeps its position between calls.
  pattern.lastIndex = 0;
  // RegExp.test converts other types to text, so a number would match.
  if (typeof actual !== 'string' || !pattern.test(actual)) {
    throw mismatch(String(pattern), actual);
  }
}

/** Returns the thrown or rejected value. Fails when nothing is thrown. */
export async function expectError(action: () => unknown): Promise<unknown> {
  try {
    await action();
  } catch (error) {
    return error;
  }
  throw new Error('expected an error, got none');
}

/**
 * Returns the value that the action throws before it returns. A rejected promise
 * does not count.
 */
export function expectThrow(action: () => unknown): unknown {
  try {
    // Handles a rejection, so that a returned promise does not leave an unhandled one.
    Promise.resolve(action()).catch(() => {});
  } catch (error) {
    return error;
  }
  throw new Error('expected a synchronous error, got none');
}

function mismatch(expected: string, actual: unknown): Error {
  return new Error(`expected ${expected}, got ${format(actual)}`);
}

function equals(actual: unknown, expected: unknown): boolean {
  assertSupported(actual);
  assertSupported(expected);

  // === covers 0 and -0, Object.is covers NaN.
  if (actual === expected || Object.is(actual, expected)) {
    return true;
  }
  if (!isObject(actual) || !isObject(expected)) {
    return false;
  }
  if (actual instanceof Uint8Array || expected instanceof Uint8Array) {
    return (
      actual instanceof Uint8Array &&
      expected instanceof Uint8Array &&
      actual.length === expected.length &&
      actual.every((byte, index) => byte === expected[index])
    );
  }
  if (Array.isArray(actual) || Array.isArray(expected)) {
    return (
      Array.isArray(actual) &&
      Array.isArray(expected) &&
      actual.length === expected.length &&
      // every() skips holes, so Array.from turns them into undefined first.
      Array.from(actual).every((item, index) => equals(item, expected[index]))
    );
  }

  const keys = ownKeys(actual);
  return (
    keys.length === ownKeys(expected).length &&
    keys.every(
      (key) =>
        Object.prototype.propertyIsEnumerable.call(expected, key) &&
        equals(
          (actual as Record<PropertyKey, unknown>)[key],
          (expected as Record<PropertyKey, unknown>)[key]
        )
    )
  );
}

// Other kinds, such as Date or Map, have no own keys, so any two would look equal.
function assertSupported(value: unknown): void {
  if (
    typeof value === 'function' ||
    (isObject(value) &&
      !Array.isArray(value) &&
      !(value instanceof Uint8Array) &&
      !isPlainObject(value))
  ) {
    const kind = Object.prototype.toString.call(value).slice('[object '.length, -1);
    throw new Error(`expectEqual does not support ${kind} values`);
  }
}

function isObject(value: unknown): value is object {
  return typeof value === 'object' && value !== null;
}

function isPlainObject(value: object): boolean {
  const prototype = Object.getPrototypeOf(value);
  return prototype === Object.prototype || prototype === null;
}

function ownKeys(value: object): PropertyKey[] {
  return Reflect.ownKeys(value).filter((key) =>
    Object.prototype.propertyIsEnumerable.call(value, key)
  );
}

// JSON.stringify would drop undefined and show NaN as null.
function format(value: unknown): string {
  if (typeof value === 'string') {
    return JSON.stringify(value);
  }
  if (typeof value === 'function') {
    return '[function]';
  }
  if (!isObject(value)) {
    return String(value);
  }
  if (value instanceof Uint8Array) {
    return `Uint8Array [${value.join(', ')}]`;
  }
  if (Array.isArray(value)) {
    return `[${Array.from(value, format).join(', ')}]`;
  }
  if (!isPlainObject(value)) {
    return Object.prototype.toString.call(value);
  }
  const entries = ownKeys(value).map((key) => {
    const name = typeof key === 'string' ? JSON.stringify(key) : String(key);
    return `${name}: ${format((value as Record<PropertyKey, unknown>)[key])}`;
  });
  return `{${entries.join(', ')}}`;
}
