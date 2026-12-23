import type { ReactNode } from 'react';
import { StyleSheet, Text, View } from 'react-native';

import { Button } from './Button';
import type { Palette } from './palettes';
import { useTheme } from './theme';

// The header of an open screen: Back, the title, and the action of the screen.
export function DetailHeader({
  title,
  onBack,
  children,
}: {
  title: string;
  onBack: () => void;
  children?: ReactNode;
}) {
  const styles = useTheme(makeStyles);

  return (
    <View style={styles.header}>
      <Button title="Back" testID="back" compact onPress={onBack} />
      <Text style={styles.title}>{title}</Text>
      {children}
    </View>
  );
}

const makeStyles = (colors: Palette) =>
  StyleSheet.create({
    header: {
      alignItems: 'center',
      borderBottomWidth: 1,
      borderColor: colors.border,
      flexDirection: 'row',
      gap: 8,
      paddingBottom: 12,
      paddingHorizontal: 24,
    },
    title: {
      color: colors.title,
      flex: 1,
      fontSize: 20,
      fontWeight: '700',
    },
  });
