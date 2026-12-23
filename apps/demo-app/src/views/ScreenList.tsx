import { Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';

import { summarize, type GallerySnapshot, type Screen } from '../checks/gallery';
import { Button } from './Button';
import type { Palette } from './palettes';
import { scrollBottomPadding, useTheme } from './theme';

export function ScreenList({
  platform,
  screens,
  snapshot,
  onRunAll,
  onOpen,
}: {
  platform: string;
  screens: Screen[];
  snapshot: GallerySnapshot;
  onRunAll: () => void;
  onOpen: (screenId: string) => void;
}) {
  const styles = useTheme(makeStyles);
  const total = summarize(
    screens.flatMap((screen) => screen.sections),
    snapshot
  );

  const notRun = total.total - total.passed - total.failed;
  const totalText =
    notRun === total.total
      ? 'Not run yet'
      : `All checks: ${total.passed} passed, ${total.failed} failed` +
        (notRun > 0 ? `, ${notRun} not run` : '');

  return (
    <>
      <View style={styles.header}>
        <View style={styles.titleRow}>
          <Text style={styles.title}>Demo App · {platform}</Text>
          <Button title="Run all" testID="run-all" disabled={snapshot.running} onPress={onRunAll} />
        </View>
        {/* iOS drops the testID of a Text, so an accessible View carries it. */}
        <View accessible accessibilityLabel={totalText} testID="run-all-result">
          <Text style={styles.total}>{totalText}</Text>
        </View>
      </View>
      <ScrollView contentContainerStyle={styles.list}>
        {screens.map((screen) => {
          const summary = summarize(screen.sections, snapshot);
          const sources = [...new Set(screen.sections.map((section) => section.source))];
          const count = `${summary.passed}/${summary.total}`;
          const failed = summary.failed > 0 ? 'FAILED' : '';
          return (
            <Pressable
              key={screen.id}
              accessibilityLabel={[screen.title, count, failed].filter(Boolean).join(', ')}
              accessibilityRole="button"
              onPress={() => onOpen(screen.id)}
              style={styles.row}
              testID={`open-${screen.id}`}>
              <View style={styles.name}>
                <Text style={styles.screenTitle}>{screen.title}</Text>
                <Text style={styles.sources}>{sources.join(' · ')}</Text>
              </View>
              <Text style={styles.failed}>{failed}</Text>
              <Text style={styles.count}>{count}</Text>
            </Pressable>
          );
        })}
      </ScrollView>
    </>
  );
}

const makeStyles = (colors: Palette) =>
  StyleSheet.create({
    header: {
      borderBottomWidth: 1,
      borderColor: colors.border,
      paddingBottom: 12,
      paddingHorizontal: 24,
    },
    titleRow: {
      alignItems: 'center',
      flexDirection: 'row',
      gap: 12,
      justifyContent: 'space-between',
      marginBottom: 6,
    },
    title: {
      color: colors.title,
      flexShrink: 1,
      fontSize: 24,
      fontWeight: '700',
    },
    total: {
      color: colors.subtitle,
      fontSize: 15,
    },
    list: {
      paddingBottom: scrollBottomPadding,
      paddingHorizontal: 24,
    },
    row: {
      alignItems: 'center',
      borderBottomWidth: 1,
      borderColor: colors.border,
      flexDirection: 'row',
      paddingVertical: 14,
    },
    name: {
      flex: 1,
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
    count: {
      color: colors.text,
      fontSize: 16,
      marginLeft: 12,
    },
    failed: {
      color: colors.failed,
      fontSize: 13,
      fontWeight: '700',
    },
  });
