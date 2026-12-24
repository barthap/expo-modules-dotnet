import { useCallback, useEffect, useRef } from 'react';
import { ScrollView, StyleSheet, View, type ScrollViewProps } from 'react-native';

import {
  FocusScreen,
  focusesContent,
  focusView,
  scrollContentProps,
  scrollViewProps,
} from './keyboard';
import { scrollBottomPadding } from './theme';

// The scrolling part of an open screen. On macOS and Windows, it takes the focus when the
// screen opens, so that Escape closes the screen and the scroll keys work.
export function DetailScroll({
  title,
  children,
  ...props
}: Omit<ScrollViewProps, 'contentContainerStyle'> & { title: string }) {
  const scrollView = useRef<ScrollView>(null);
  const content = useRef<View>(null);
  const focus = useCallback(() => {
    focusView(focusesContent ? content.current : scrollView.current?.getNativeScrollRef());
  }, []);
  useEffect(focus, [focus]);

  return (
    <FocusScreen value={focus}>
      <ScrollView
        {...props}
        {...scrollViewProps(title)}
        contentContainerStyle={styles.content}
        ref={scrollView}>
        <View {...scrollContentProps} ref={content}>
          {children}
        </View>
      </ScrollView>
    </FocusScreen>
  );
}

const styles = StyleSheet.create({
  content: {
    paddingBottom: scrollBottomPadding,
    paddingHorizontal: 24,
  },
});
