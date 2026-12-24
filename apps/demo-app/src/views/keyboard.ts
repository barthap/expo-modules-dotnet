import {
  createContext,
  useContext,
  useEffect,
  useLayoutEffect,
  useRef,
  type RefObject,
} from 'react';
import {
  Platform,
  type NativeSyntheticEvent,
  type ScrollView,
  type ScrollViewProps,
  type ViewProps,
} from 'react-native';

const isMacOS = Platform.OS === 'macos';
const isDesktop = isMacOS || Platform.OS === 'windows';

// The types of react-native do not have the key props of react-native-macos and
// react-native-windows.
type DesktopViewProps = ViewProps & {
  enableFocusRing?: boolean;
  keyDownEvents?: { key: string }[];
  onKeyDown?: (event: NativeSyntheticEvent<{ key: string }>) => void;
};

// The props of a view that calls `onEscape` when the user presses Escape in it. A key
// goes to the view that has the focus and then to its parents, so it is lost when
// nothing has the focus.
export function escapeProps(onEscape: () => void): ViewProps {
  const props: DesktopViewProps = {
    // Without this, macOS plays the sound for a key that nothing handles.
    keyDownEvents: isMacOS ? [{ key: 'Escape' }] : undefined,
    onKeyDown: (event) => {
      if (event.nativeEvent.key === 'Escape') {
        onEscape();
      }
    },
  };
  return isDesktop ? props : {};
}

// Phones keep their focus: there, `focus` is for text fields.
export function focusView(view: { focus: () => void } | null | undefined) {
  if (isDesktop) {
    view?.focus();
  }
}

// The props of a scroll view that starts at the position in `position` and keeps it up to
// date. Windows scrolls to a view that gets the focus, but macOS does not, so there a list
// must return to the position where the user opened the row.
export function useKeptPosition(position: RefObject<number>) {
  const ref = useRef<ScrollView>(null);
  useEffect(() => {
    if (isMacOS) {
      ref.current?.scrollTo({ y: position.current, animated: false });
    }
  }, [position]);
  const onScroll: ScrollViewProps['onScroll'] = (event) => {
    position.current = event.nativeEvent.contentOffset.y;
  };
  return isMacOS ? { onScroll, ref } : {};
}

// Where the focus of an open screen is when no control has it. The scroll keys must reach
// the native scroll view. On Windows, that view can have the focus. On macOS, it gets the
// keys of the views inside it only, so its content has the focus. The content fills the
// screen, so a focus ring around it would say nothing.
export const focusesContent = isMacOS;

export function scrollViewProps(title: string): ViewProps {
  return Platform.OS === 'windows' ? { accessibilityLabel: title, focusable: true } : {};
}

const macOSContentProps: DesktopViewProps = { enableFocusRing: false, focusable: true };
export const scrollContentProps: ViewProps = isMacOS ? macOSContentProps : {};

// Moves the focus to the open screen.
export const FocusScreen = createContext(() => {});

// A control that disappears while it has the focus takes the focus with it, and then no
// view gets Escape. Spread the result on each control that can disappear.
// @ref docs/specs/demo-app.md "Demo App Follows The System Appearance And Keyboard"
export function useFocusFallback() {
  const focusScreen = useContext(FocusScreen);
  const focused = useRef(false);
  useLayoutEffect(
    () => () => {
      if (focused.current) {
        focusScreen();
      }
    },
    [focusScreen]
  );
  return {
    onBlur: () => {
      focused.current = false;
    },
    onFocus: () => {
      focused.current = true;
    },
  };
}
