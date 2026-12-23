import { Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';

import { summarize, type GallerySnapshot, type Screen } from '../checks/gallery';
import { Button } from './Button';
import { colors } from './theme';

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
  const total = summarize(
    screens.flatMap((screen) => screen.sections),
    snapshot
  );

  const totalText =
    total.passed + total.failed === 0
      ? 'Not run yet'
      : `All checks: ${total.passed} passed, ${total.failed} failed`;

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
          return (
            <Pressable
              key={screen.id}
              accessibilityRole="button"
              onPress={() => onOpen(screen.id)}
              style={styles.row}>
              <View style={styles.name}>
                <Text style={styles.screenTitle}>{screen.title}</Text>
                <Text style={styles.sources}>{sources.join(' · ')}</Text>
              </View>
              <Text style={styles.count}>
                {summary.passed}/{summary.total}
              </Text>
              <Text style={styles.failed}>{summary.failed > 0 ? 'FAILED' : ''}</Text>
            </Pressable>
          );
        })}
      </ScrollView>
    </>
  );
}

const styles = StyleSheet.create({
  header: {
    borderBottomWidth: 1,
    borderColor: colors.border,
    paddingBottom: 12,
    paddingHorizontal: 24,
  },
  titleRow: {
    alignItems: 'center',
    flexDirection: 'row',
    justifyContent: 'space-between',
    marginBottom: 6,
  },
  title: {
    color: colors.title,
    fontSize: 24,
    fontWeight: '700',
  },
  total: {
    color: colors.subtitle,
    fontSize: 15,
  },
  list: {
    paddingBottom: 24,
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
  },
  failed: {
    color: colors.failed,
    fontSize: 13,
    fontWeight: '700',
    minWidth: 64,
    textAlign: 'right',
  },
});
