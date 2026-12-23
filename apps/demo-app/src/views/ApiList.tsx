import { Pressable, ScrollView, StyleSheet, Text } from 'react-native';

import type { Screen } from '../checks/gallery';
import type { Palette } from './palettes';
import { scrollBottomPadding, useTheme } from './theme';

export function ApiList({
  screens,
  onOpen,
}: {
  screens: Screen[];
  onOpen: (screenId: string) => void;
}) {
  const styles = useTheme(makeStyles);

  return (
    <ScrollView contentContainerStyle={styles.list}>
      {screens.map((screen) => {
        const sources = [...new Set(screen.sections.map((section) => section.source))];
        return (
          <Pressable
            key={screen.id}
            accessibilityLabel={[screen.title, ...sources].join(', ')}
            accessibilityRole="button"
            onPress={() => onOpen(screen.id)}
            style={styles.row}
            testID={`open-api-${screen.id}`}>
            <Text style={styles.screenTitle}>{screen.title}</Text>
            <Text style={styles.sources}>{sources.join(' · ')}</Text>
          </Pressable>
        );
      })}
    </ScrollView>
  );
}

const makeStyles = (colors: Palette) =>
  StyleSheet.create({
    list: {
      paddingBottom: scrollBottomPadding,
      paddingHorizontal: 24,
    },
    row: {
      borderBottomWidth: 1,
      borderColor: colors.border,
      paddingVertical: 14,
    },
    screenTitle: {
      color: colors.text,
      fontSize: 18,
      fontWeight: '600',
    },
    sources: {
      color: colors.subtitle,
      fontSize: 13,
    },
  });
