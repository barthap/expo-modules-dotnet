// No `react-native` import here: the unit tests load this file.
import { errorText } from './input';

export type ActionState<T> =
  | { status: 'idle' | 'running' }
  | { status: 'done'; value: T }
  | { status: 'failed'; error: string };

// Calls `body` at once, and never rejects.
export function runAction<T>(body: () => T | Promise<T>): Promise<ActionState<T>> {
  // The executor turns a sync throw into a rejection.
  return new Promise<T>((resolve) => resolve(body())).then(
    (value) => ({ status: 'done', value }),
    (error) => ({ status: 'failed', error: errorText(error) })
  );
}
