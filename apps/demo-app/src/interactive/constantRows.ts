// No `react-native` import here: the unit tests load this file.

export type ConstantRow = { name: string; text: string };

// Upstream returns one config object under several names. Its JSON is in the first row only.
// Simple values come first, so that a long object does not push them far down.
export function constantRows(values: Record<string, unknown>): ConstantRow[] {
  const firstNames = new Map<object, string>();
  const simple: ConstantRow[] = [];
  const objects: ConstantRow[] = [];

  for (const [name, value] of Object.entries(values)) {
    if (typeof value === 'function') {
      continue;
    }
    if (value === null || typeof value !== 'object') {
      simple.push({ name, text: String(value) });
      continue;
    }
    const first = firstNames.get(value);
    if (first === undefined) {
      firstNames.set(value, name);
    }
    objects.push({
      name,
      text: first === undefined ? JSON.stringify(value, null, 2) : `Same value as ${first}`,
    });
  }
  return [...simple, ...objects];
}
