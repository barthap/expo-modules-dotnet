// No `react-native` import here: the unit tests load this file.

export type ConstantRow = { name: string; text: string };

// Upstream returns the same config under several names. Its JSON is in the first row only.
export function constantRows(values: Record<string, unknown>): ConstantRow[] {
  const firstNames = new Map<string, string>();

  return Object.entries(values)
    .filter(([, value]) => typeof value !== 'function')
    .map(([name, value]) => {
      if (value === null || typeof value !== 'object') {
        return { name, text: String(value) };
      }
      const json = JSON.stringify(value, null, 2);
      const first = firstNames.get(json);
      if (first !== undefined) {
        return { name, text: `Same value as ${first}` };
      }
      firstNames.set(json, name);
      return { name, text: json };
    });
}
