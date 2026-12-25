import { useEffect, useRef, useState, useSyncExternalStore } from 'react';
import { BackHandler, Platform, StatusBar, StyleSheet, View } from 'react-native';

import { createGallery } from './src/checks/gallery';
import { modules } from './src/modules';
import { ApiDetail } from './src/views/ApiDetail';
import { ApiList } from './src/views/ApiList';
import { escapeProps } from './src/views/keyboard';
import { ScreenDetail } from './src/views/ScreenDetail';
import { ScreenList } from './src/views/ScreenList';
import { TabBar, type Tab } from './src/views/TabBar';
import type { Palette } from './src/views/palettes';
import { useTheme } from './src/views/theme';

const gallery = createGallery({ screens: modules, platform: Platform.OS, log: console.log });

export default function App() {
  const { statusBarStyle, styles } = useTheme(makeStyles);
  const snapshot = useSyncExternalStore(gallery.subscribe, gallery.getSnapshot);
  const [tab, setTab] = useState<Tab>('tests');
  const [openId, setOpenId] = useState<string | null>(null);
  const [closedId, setClosedId] = useState<string | null>(null);
  const listPosition = useRef(0);
  const openScreen = modules.find((screen) => screen.id === openId);
  const close = () => {
    setClosedId(openId);
    setOpenId(null);
  };
  const changeTab = (next: Tab) => {
    if (next !== tab) {
      setClosedId(null);
      listPosition.current = 0;
      setTab(next);
    }
  };

  // The Android back button closes an open screen instead of the app.
  useEffect(() => {
    if (openId === null) {
      return;
    }
    const subscription = BackHandler.addEventListener('hardwareBackPress', () => {
      close();
      return true;
    });
    return () => subscription.remove();
  }, [openId]);

  function content() {
    if (openScreen) {
      return tab === 'apis' ? (
        <ApiDetail
          title={openScreen.title}
          Interactive={openScreen.Interactive}
          onBack={close}
        />
      ) : (
        <ScreenDetail
          screen={openScreen}
          snapshot={snapshot}
          onRun={() => void gallery.run(openScreen.sections)}
          onBack={close}
        />
      );
    }
    return (
      <>
        <TabBar platform={Platform.OS} tab={tab} onChange={changeTab} />
        {tab === 'tests' ? (
          <ScreenList
            screens={modules.filter((screen) => screen.sections.length > 0)}
            focusedId={closedId}
            position={listPosition}
            snapshot={snapshot}
            onRunAll={() => void gallery.runAll()}
            onOpen={setOpenId}
          />
        ) : (
          <ApiList
            screens={modules}
            focusedId={closedId}
            position={listPosition}
            onOpen={setOpenId}
          />
        )}
      </>
    );
  }

  return (
    <View {...(openScreen && escapeProps(close))} style={styles.root}>
      <StatusBar barStyle={statusBarStyle} />
      {content()}
    </View>
  );
}

const makeStyles = (colors: Palette) => ({
  statusBarStyle: colors.statusBarStyle,
  styles: StyleSheet.create({
    root: {
      backgroundColor: colors.background,
      flex: 1,
      paddingTop: Platform.select({ ios: 60, android: 48, default: 24 }),
    },
  }),
});
