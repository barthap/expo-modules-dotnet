import { ScrollView, StyleSheet, Text, View } from 'react-native';

import {
  checkTestId,
  type CheckState,
  type GallerySnapshot,
  type Screen,
} from '../checks/gallery';
import { Button } from './Button';
import type { Palette } from './palettes';
import { scrollBottomPadding, useTheme } from './theme';

const stateWords: Record<CheckState['status'], string> = {
  idle: 'NOT RUN',
  running: 'RUNNING',
  passed: 'PASS',
  failed: 'FAIL',
};

export function ScreenDetail({
  screen,
  snapshot,
  onRun,
  onBack,
}: {
  screen: Screen;
  snapshot: GallerySnapshot;
  onRun: () => void;
  onBack: () => void;
}) {
  const styles = useTheme(makeStyles);

  return (
    <>
      <View style={styles.header}>
        <Button title="Back" testID="back" onPress={onBack} />
        <Text style={styles.title}>{screen.title}</Text>
        <Button title="Run" testID="run" disabled={snapshot.running} onPress={onRun} />
      </View>
      <ScrollView contentContainerStyle={styles.sections}>
        {screen.sections.map((section) => (
          <View key={section.id}>
            <Text style={styles.sectionTitle}>
              {section.title} · {section.source}
            </Text>
            {section.checks.map((check) => {
              const id = checkTestId(section.id, check.id);
              const state = snapshot.states[id];
              const word = stateWords[state.status];
              const error = state.status === 'failed' ? state.error : undefined;
              return (
                // iOS drops the testID of a Text, so an accessible View carries it and the text.
                <View
                  key={check.id}
                  accessible
                  accessibilityLabel={[word, check.title, error].filter(Boolean).join(', ')}
                  style={styles.check}
                  testID={id}>
                  <Text style={styles.text}>
                    <Text
                      style={[
                        styles.state,
                        state.status === 'passed' && styles.passed,
                        state.status === 'failed' && styles.failed,
                      ]}>
                      {word}
                    </Text>
                    {`  ${check.title}`}
                  </Text>
                  {error !== undefined && (
                    <Text style={[styles.text, styles.failed]}>{error}</Text>
                  )}
                </View>
              );
            })}
          </View>
        ))}
      </ScrollView>
    </>
  );
}

const makeStyles = (colors: Palette) =>
  StyleSheet.create({
    header: {
      alignItems: 'center',
      borderBottomWidth: 1,
      borderColor: colors.border,
      flexDirection: 'row',
      gap: 12,
      paddingBottom: 12,
      paddingHorizontal: 24,
    },
    title: {
      color: colors.title,
      flex: 1,
      fontSize: 20,
      fontWeight: '700',
    },
    sections: {
      paddingBottom: scrollBottomPadding,
      paddingHorizontal: 24,
    },
    sectionTitle: {
      color: colors.label,
      fontSize: 13,
      fontWeight: '700',
      marginTop: 16,
    },
    check: {
      borderBottomWidth: 1,
      borderColor: colors.border,
      paddingVertical: 12,
    },
    text: {
      color: colors.text,
      fontSize: 16,
    },
    state: {
      color: colors.subtitle,
      fontWeight: '700',
    },
    passed: {
      color: colors.passed,
    },
    failed: {
      color: colors.failed,
    },
  });
