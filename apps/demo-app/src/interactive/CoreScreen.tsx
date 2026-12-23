import {
  add,
  addCounterChangeListener,
  addStatusListener,
  createCounter,
  describeUser,
  divide,
  divideAsync,
  emitStatusAsync,
  invertBytes,
  joinBytes,
  transformWithCallback,
  type EventSubscription,
  type ExampleCounter,
  type ExampleUserSummary,
} from 'example-module';
import { useEffect, useRef, useState } from 'react';
import { StyleSheet, Switch, Text, View } from 'react-native';

import { Button } from '../views/Button';
import type { Palette } from '../views/palettes';
import { useTheme } from '../views/theme';
import { Field, Group, Result, useAction } from './controls';
import { hexBytes, parseInteger, parseNumber } from './input';

export function CoreScreen() {
  const styles = useTheme(makeStyles);

  return (
    <>
      <Text style={styles.source}>example-module · .NET</Text>
      <Functions />
      <Records />
      <Callbacks />
      <Events />
      <SharedObjects />
      <Buffers />
      <Errors />
    </>
  );
}

function Functions() {
  const [a, setA] = useState('22');
  const [b, setB] = useState('20');
  const [sum, run] = useAction<number>();

  return (
    <Group title="Functions">
      <Field label="A" value={a} onChange={setA} testID="api-core-add-a" />
      <Field label="B" value={b} onChange={setB} testID="api-core-add-b" />
      <Button
        title="Add"
        testID="api-core-add"
        disabled={sum.status === 'running'}
        onPress={() => run(() => add(parseNumber(a, 'A'), parseNumber(b, 'B')))}
      />
      <Result state={sum} testID="api-core-add-result" />
    </Group>
  );
}

function Records() {
  const [name, setName] = useState('Ada');
  const [age, setAge] = useState('37');
  const [user, run] = useAction<ExampleUserSummary>();

  return (
    <Group title="Records">
      <Field label="Name" value={name} onChange={setName} testID="api-core-user-name" />
      <Field label="Age" value={age} onChange={setAge} testID="api-core-user-age" />
      <Button
        title="Describe user"
        testID="api-core-describe"
        disabled={user.status === 'running'}
        onPress={() =>
          run(() => describeUser({ name, age: parseInteger(age, 'Age', 0, 150) }))
        }
      />
      <Result
        state={user}
        testID="api-core-describe-result"
        render={(value) => JSON.stringify(value, null, 2)}
      />
    </Group>
  );
}

function Callbacks() {
  const [text, setText] = useState('JS');
  const [transformed, run] = useAction<string>();

  return (
    <Group title="Callbacks">
      <Field label="Text" value={text} onChange={setText} testID="api-core-callback-text" />
      <Button
        title="Transform with callback"
        testID="api-core-transform"
        disabled={transformed.status === 'running'}
        onPress={() => run(() => transformWithCallback(text, (value) => `${value}!`))}
      />
      <Result state={transformed} testID="api-core-transform-result" />
    </Group>
  );
}

function Events() {
  const styles = useTheme(makeStyles);
  const [listening, setListening] = useState(false);
  const [label, setLabel] = useState('demo');
  const [events, setEvents] = useState<string[]>([]);
  const [emitted, run] = useAction<string>();

  useEffect(() => {
    if (!listening) {
      return;
    }
    const subscription = addStatusListener((payload) =>
      setEvents((previous) => [...previous, payload])
    );
    return () => subscription.remove();
  }, [listening]);

  return (
    <Group title="Events">
      <View style={styles.actions}>
        <Text style={styles.text}>Status listener</Text>
        <Switch
          accessibilityLabel="Status listener"
          onValueChange={setListening}
          testID="api-core-status-listener"
          value={listening}
        />
      </View>
      <Field label="Label" value={label} onChange={setLabel} testID="api-core-status-label" />
      <Button
        title="Emit status"
        testID="api-core-emit"
        disabled={emitted.status === 'running'}
        onPress={() =>
          run(async () => {
            await emitStatusAsync(label);
            return 'Emitted';
          })
        }
      />
      <Result state={emitted} testID="api-core-emit-result" />
      <Log lines={events} testID="api-core-status-log" />
    </Group>
  );
}

type CounterHandle = { counter: ExampleCounter; subscription?: EventSubscription };

// Keeps the released counter, so that a later call shows its error.
function releaseCounter(handle: CounterHandle) {
  handle.subscription?.remove();
  handle.subscription = undefined;
  handle.counter.release();
}

function SharedObjects() {
  const styles = useTheme(makeStyles);
  const [start, setStart] = useState('40');
  const [by, setBy] = useState('2');
  const [changes, setChanges] = useState<string[]>([]);
  const [count, run] = useAction<string>();
  const handle = useRef<CounterHandle | null>(null);

  useEffect(
    () => () => {
      if (handle.current) {
        releaseCounter(handle.current);
      }
    },
    []
  );

  function current(): CounterHandle {
    if (!handle.current) {
      throw new Error('Create a counter first.');
    }
    return handle.current;
  }

  function create() {
    const value = parseNumber(start, 'Start');
    if (handle.current) {
      releaseCounter(handle.current);
    }
    const counter = createCounter(value);
    handle.current = {
      counter,
      subscription: addCounterChangeListener(counter, (changed) =>
        setChanges((previous) => [...previous, `change: ${changed}`])
      ),
    };
    setChanges([]);
    return `Count: ${counter.count}`;
  }

  const running = count.status === 'running';

  return (
    <Group title="Shared objects">
      <Field label="Start" value={start} onChange={setStart} testID="api-core-counter-start" />
      <Field label="By" value={by} onChange={setBy} testID="api-core-counter-by" />
      <View style={styles.actions}>
        <Button
          title="Create"
          testID="api-core-counter-create"
          disabled={running}
          onPress={() => run(create)}
        />
        <Button
          title="Increment"
          testID="api-core-counter-increment"
          disabled={running}
          onPress={() =>
            run(() => {
              const step = parseNumber(by, 'By');
              return `Count: ${current().counter.increment(step)}`;
            })
          }
        />
        <Button
          title="Increment and emit"
          testID="api-core-counter-emit"
          disabled={running}
          onPress={() =>
            run(async () => {
              const step = parseNumber(by, 'By');
              return `Count: ${await current().counter.incrementAndEmitAsync(step)}`;
            })
          }
        />
        <Button
          title="Release"
          testID="api-core-counter-release"
          disabled={running}
          onPress={() =>
            run(() => {
              releaseCounter(current());
              return 'Released';
            })
          }
        />
      </View>
      <Result state={count} testID="api-core-counter-result" />
      <Log lines={changes} testID="api-core-counter-changes" />
    </Group>
  );
}

function Buffers() {
  const [text, setText] = useState('hello');
  const [bytes, run] = useAction<string>();

  return (
    <Group title="Buffers">
      <Field label="Text" value={text} onChange={setText} testID="api-core-buffer-text" />
      <Button
        title="Invert and join"
        testID="api-core-buffer-run"
        disabled={bytes.status === 'running'}
        onPress={() =>
          run(() => {
            const before = new TextEncoder().encode(text);
            const after = before.slice();
            invertBytes(after);
            const joined = new Uint8Array(joinBytes(before, after));
            return [
              `Before: ${hexBytes(before)}`,
              `invertBytes: ${hexBytes(after)}`,
              `joinBytes: ${hexBytes(joined)}`,
            ].join('\n');
          })
        }
      />
      <Result state={bytes} testID="api-core-buffer-result" />
    </Group>
  );
}

function Errors() {
  const [dividend, setDividend] = useState('1');
  const [divisor, setDivisor] = useState('0');
  const [quotient, run] = useAction<number>();
  const [asyncQuotient, runAsync] = useAction<number>();
  const styles = useTheme(makeStyles);
  const numbers = () =>
    [parseNumber(dividend, 'Dividend'), parseNumber(divisor, 'Divisor')] as const;

  return (
    <Group title="Errors">
      <Field label="Dividend" value={dividend} onChange={setDividend} testID="api-core-dividend" />
      <Field label="Divisor" value={divisor} onChange={setDivisor} testID="api-core-divisor" />
      <View style={styles.actions}>
        <Button
          title="Divide"
          testID="api-core-divide"
          disabled={quotient.status === 'running'}
          onPress={() => run(() => divide(...numbers()))}
        />
        <Button
          title="Divide async"
          testID="api-core-divide-async"
          disabled={asyncQuotient.status === 'running'}
          onPress={() => runAsync(() => divideAsync(...numbers()))}
        />
      </View>
      <Result state={quotient} testID="api-core-divide-result" />
      <Result state={asyncQuotient} testID="api-core-divide-async-result" />
    </Group>
  );
}

// The events that arrived, oldest first.
function Log({ lines, testID }: { lines: string[]; testID: string }) {
  return (
    <Result
      state={{ status: 'done', value: lines }}
      testID={testID}
      render={(value) => (value.length > 0 ? value.join('\n') : 'No events')}
    />
  );
}

const makeStyles = (colors: Palette) =>
  StyleSheet.create({
    source: {
      color: colors.subtitle,
      fontSize: 13,
      marginTop: 12,
    },
    actions: {
      alignItems: 'center',
      flexDirection: 'row',
      flexWrap: 'wrap',
      gap: 8,
    },
    text: {
      color: colors.text,
      fontSize: 16,
    },
  });
