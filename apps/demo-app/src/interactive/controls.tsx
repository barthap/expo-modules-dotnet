import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react';
import { Pressable, StyleSheet, Text, TextInput, View } from 'react-native';

import { useFocusFallback } from '../views/keyboard';
import type { Palette } from '../views/palettes';
import { useTheme } from '../views/theme';
import { runAction, type ActionState } from './action';

export function Group({ title, children }: { title: string; children: ReactNode }) {
  const styles = useTheme(makeStyles);

  return (
    <View style={styles.group}>
      <Text accessibilityRole="header" style={styles.groupTitle}>
        {title}
      </Text>
      {children}
    </View>
  );
}

export function Field({
  label,
  accessibilityLabel = label,
  value,
  onChange,
  testID,
  multiline = false,
}: {
  label: string;
  accessibilityLabel?: string;
  value: string;
  onChange: (value: string) => void;
  testID: string;
  multiline?: boolean;
}) {
  const styles = useTheme(makeStyles);
  const focusFallback = useFocusFallback();

  return (
    <View style={styles.row}>
      <Text style={styles.label}>{label}</Text>
      <TextInput
        {...focusFallback}
        accessibilityLabel={accessibilityLabel}
        autoCapitalize="none"
        autoCorrect={false}
        multiline={multiline}
        onChangeText={onChange}
        style={[styles.input, multiline && styles.multiline]}
        testID={testID}
        value={value}
      />
    </View>
  );
}

export function Choice<T extends string>({
  label,
  options,
  value,
  onChange,
  testID,
}: {
  label: string;
  options: readonly T[];
  value: T;
  onChange: (value: T) => void;
  testID: string;
}) {
  const styles = useTheme(makeStyles);
  const focusFallback = useFocusFallback();

  return (
    <View style={styles.row}>
      <Text style={styles.label}>{label}</Text>
      <View {...focusFallback} style={styles.options}>
        {options.map((option) => {
          const selected = option === value;
          return (
            <Pressable
              key={option}
              accessibilityLabel={`${label}: ${option}`}
              accessibilityRole="button"
              accessibilityState={{ selected }}
              onPress={() => onChange(option)}
              style={[styles.option, selected && styles.selected]}
              testID={`${testID}-${option}`}>
              <Text style={[styles.text, selected && styles.selectedText]}>{option}</Text>
            </Pressable>
          );
        })}
      </View>
    </View>
  );
}

// Shows nothing before the first call.
export function Result<T>({
  state,
  testID,
  render = String,
}: {
  state: ActionState<T>;
  testID: string;
  render?: (value: T) => string;
}) {
  const styles = useTheme(makeStyles);

  if (state.status === 'idle') {
    return null;
  }
  const text =
    state.status === 'done'
      ? render(state.value)
      : state.status === 'failed'
        ? state.error
        : 'Running…';

  return (
    // iOS drops the testID of a Text, so an accessible View carries it and the text.
    <View accessible accessibilityLabel={text} style={styles.result} testID={testID}>
      <Text style={[styles.text, state.status === 'failed' && styles.failed]}>{text}</Text>
    </View>
  );
}

// A result that arrives after unmount or after a newer call changes nothing.
export function useAction<T>() {
  const [state, setState] = useState<ActionState<T>>({ status: 'idle' });
  const latest = useRef(0);
  useEffect(
    () => () => {
      latest.current += 1;
    },
    []
  );

  const run = useCallback((body: () => T | Promise<T>) => {
    const call = ++latest.current;
    setState({ status: 'running' });
    void runAction(body).then((result) => {
      if (call === latest.current) {
        setState(result);
      }
    });
  }, []);

  return [state, run] as const;
}

const makeStyles = (colors: Palette) =>
  StyleSheet.create({
    group: {
      alignItems: 'flex-start',
      borderBottomWidth: 1,
      borderColor: colors.border,
      gap: 8,
      paddingVertical: 16,
    },
    groupTitle: {
      color: colors.label,
      fontSize: 13,
      fontWeight: '700',
    },
    row: {
      alignItems: 'center',
      alignSelf: 'stretch',
      flexDirection: 'row',
      gap: 8,
    },
    label: {
      color: colors.text,
      fontSize: 16,
      width: 88,
    },
    input: {
      borderColor: colors.border,
      borderRadius: 6,
      borderWidth: 1,
      color: colors.text,
      flex: 1,
      fontSize: 16,
      minHeight: 36,
      paddingHorizontal: 10,
      paddingVertical: 6,
    },
    multiline: {
      minHeight: 96,
      textAlignVertical: 'top',
    },
    options: {
      flex: 1,
      flexDirection: 'row',
      flexWrap: 'wrap',
      gap: 8,
    },
    option: {
      borderColor: colors.border,
      borderRadius: 6,
      borderWidth: 1,
      justifyContent: 'center',
      minHeight: 36,
      paddingHorizontal: 12,
    },
    selected: {
      backgroundColor: colors.button,
      borderColor: colors.button,
    },
    selectedText: {
      color: colors.buttonText,
    },
    result: {
      alignSelf: 'stretch',
    },
    text: {
      color: colors.text,
      fontSize: 16,
    },
    failed: {
      color: colors.failed,
    },
  });
