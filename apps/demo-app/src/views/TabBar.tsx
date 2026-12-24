import { Pressable, StyleSheet, Text, View } from 'react-native';

import type { Palette } from './palettes';
import { useTheme } from './theme';

export type Tab = 'tests' | 'apis';

const tabs: { id: Tab; title: string }[] = [
  { id: 'tests', title: 'Tests' },
  { id: 'apis', title: 'APIs' },
];

// The tabs are at the top: the warning bar and the Android navigation bar cover the bottom.
export function TabBar({
  platform,
  tab,
  onChange,
}: {
  platform: string;
  tab: Tab;
  onChange: (tab: Tab) => void;
}) {
  const styles = useTheme(makeStyles);

  return (
    <View style={styles.bar}>
      <Text style={styles.title}>Demo App · {platform}</Text>
      <View accessibilityRole="tablist" style={styles.tabs}>
        {tabs.map(({ id, title }) => {
          const selected = id === tab;
          return (
            <Pressable
              key={id}
              accessibilityLabel={title}
              accessibilityRole="tab"
              accessibilityState={{ selected }}
              onPress={() => onChange(id)}
              style={[styles.tab, selected && styles.selected]}
              testID={`tab-${id}`}>
              <Text style={[styles.text, selected && styles.selectedText]}>{title}</Text>
            </Pressable>
          );
        })}
      </View>
    </View>
  );
}

const makeStyles = (colors: Palette) =>
  StyleSheet.create({
    bar: {
      gap: 8,
      paddingBottom: 12,
      paddingHorizontal: 24,
    },
    title: {
      color: colors.title,
      fontSize: 24,
      fontWeight: '700',
    },
    tabs: {
      flexDirection: 'row',
      gap: 8,
    },
    tab: {
      alignItems: 'center',
      borderColor: colors.border,
      borderRadius: 6,
      borderWidth: 1,
      justifyContent: 'center',
      minHeight: 36,
      minWidth: 72,
      paddingHorizontal: 14,
    },
    selected: {
      backgroundColor: colors.button,
      borderColor: colors.button,
    },
    text: {
      color: colors.text,
      fontSize: 13,
      fontWeight: '700',
    },
    selectedText: {
      color: colors.buttonText,
    },
  });
