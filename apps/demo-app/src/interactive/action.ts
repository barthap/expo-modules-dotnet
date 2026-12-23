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

// Returns a function that runs a call and gives its states to `onState`. A result that arrives
// after a newer call changes nothing.
// @ref docs/specs/demo-app.md "Interactive Screens Show Each Result"
export function createAction<T>(onState: (state: ActionState<T>) => void) {
  let latest = 0;
  return (body: () => T | Promise<T>) => {
    const call = ++latest;
    onState({ status: 'running' });
    void runAction(body).then((result) => {
      if (call === latest) {
        onState(result);
      }
    });
  };
}
