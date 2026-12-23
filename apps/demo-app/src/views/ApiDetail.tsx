import type { ComponentType } from 'react';
import { KeyboardAvoidingView, Platform, ScrollView, StyleSheet } from 'react-native';

import { DetailHeader } from './DetailHeader';
import { scrollBottomPadding } from './theme';

export function ApiDetail({
  title,
  Interactive,
  onBack,
}: {
  title: string;
  Interactive: ComponentType;
  onBack: () => void;
}) {
  return (
    <>
      <DetailHeader title={title} onBack={onBack} />
      {/* The keyboard must not cover the active field. Android shrinks the view, and iOS
          adds insets to the scroll view. */}
      <KeyboardAvoidingView
        behavior={Platform.OS === 'android' ? 'padding' : undefined}
        style={styles.body}>
        <ScrollView
          automaticallyAdjustKeyboardInsets
          contentContainerStyle={styles.content}
          keyboardShouldPersistTaps="handled">
          <Interactive />
        </ScrollView>
      </KeyboardAvoidingView>
    </>
  );
}

const styles = StyleSheet.create({
  body: {
    flex: 1,
  },
  content: {
    paddingBottom: scrollBottomPadding,
    paddingHorizontal: 24,
  },
});
