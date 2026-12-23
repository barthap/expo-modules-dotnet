import { Pressable, StyleSheet, Text } from 'react-native';

import { colors } from './theme';

export function Button({
  title,
  onPress,
  disabled = false,
  testID,
}: {
  title: string;
  onPress: () => void;
  disabled?: boolean;
  testID?: string;
}) {
  return (
    <Pressable
      accessibilityLabel={title}
      accessibilityRole="button"
      accessibilityState={{ disabled }}
      disabled={disabled}
      onPress={onPress}
      style={({ pressed }) => [
        styles.button,
        pressed && styles.pressed,
        disabled && styles.disabled,
      ]}
      testID={testID}>
      <Text style={styles.text}>{title}</Text>
    </Pressable>
  );
}

const styles = StyleSheet.create({
  button: {
    alignItems: 'center',
    backgroundColor: colors.button,
    borderRadius: 6,
    justifyContent: 'center',
    minHeight: 36,
    minWidth: 96,
    paddingHorizontal: 14,
  },
  pressed: {
    backgroundColor: colors.buttonPressed,
  },
  disabled: {
    opacity: 0.5,
  },
  text: {
    color: colors.buttonText,
    fontSize: 13,
    fontWeight: '700',
  },
});
