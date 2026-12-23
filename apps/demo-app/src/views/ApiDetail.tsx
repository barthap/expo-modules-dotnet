import { useEffect, useState, type ComponentType } from 'react';
import {
  Keyboard,
  KeyboardAvoidingView,
  Platform,
  StyleSheet,
} from 'react-native';

import { DetailHeader } from './DetailHeader';
import { DetailScroll } from './DetailScroll';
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
  const keyboardOpen = useKeyboardOpen();

  return (
    <>
      <DetailHeader title={title} onBack={onBack} />
      {/* The keyboard must not cover the active field. Android shrinks the view, and iOS
          adds insets to the scroll view. With edge-to-edge, KeyboardAvoidingView keeps a
          padding of the height of the system bars after the keyboard closes. */}
      <KeyboardAvoidingView
        behavior={Platform.OS === 'android' && keyboardOpen ? 'padding' : undefined}
        style={styles.body}>
        <DetailScroll
          title={title}
          automaticallyAdjustKeyboardInsets
          contentContainerStyle={styles.content}
          keyboardShouldPersistTaps="handled">
          <Interactive />
        </DetailScroll>
      </KeyboardAvoidingView>
    </>
  );
}

function useKeyboardOpen(): boolean {
  const [open, setOpen] = useState(false);

  useEffect(() => {
    const show = Keyboard.addListener('keyboardDidShow', () => setOpen(true));
    const hide = Keyboard.addListener('keyboardDidHide', () => setOpen(false));
    return () => {
      show.remove();
      hide.remove();
    };
  }, []);

  return open;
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
