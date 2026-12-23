import type { RefObject } from 'react';
import { Pressable, ScrollView, StyleSheet, Text } from 'react-native';

import { sourcesOf, type Screen } from '../checks/gallery';
import { focusView, useKeptPosition } from './keyboard';
import type { Palette } from './palettes';
import { scrollBottomPadding, useTheme } from './theme';

export function ApiList({
  screens,
  focusedId,
  position,
  onOpen,
}: {
  screens: Screen[];
  // The row that gets the focus when the list appears.
  focusedId: string | null;
  // The scroll position. It outlives the list, which is gone while a screen is open.
  position: RefObject<number>;
  onOpen: (screenId: string) => void;
}) {
  const styles = useTheme(makeStyles);
  const keptPosition = useKeptPosition(position);

  return (
    <ScrollView {...keptPosition} contentContainerStyle={styles.list}>
      {screens.map((screen) => {
        const sources = sourcesOf(screen);
        return (
          <Pressable
            key={screen.id}
            accessibilityLabel={[screen.title, ...sources].join(', ')}
            accessibilityRole="button"
            onPress={() => onOpen(screen.id)}
            ref={screen.id === focusedId ? focusView : undefined}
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
