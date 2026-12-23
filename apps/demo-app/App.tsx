import { useEffect, useState, useSyncExternalStore } from 'react';
import { BackHandler, Platform, StatusBar, StyleSheet, View } from 'react-native';

import { createGallery } from './src/checks/gallery';
import { modules } from './src/modules';
import { ScreenDetail } from './src/views/ScreenDetail';
import { ScreenList } from './src/views/ScreenList';
import type { Palette } from './src/views/palettes';
import { useTheme } from './src/views/theme';

const gallery = createGallery({ screens: modules, platform: Platform.OS, log: console.log });

export default function App() {
  const { statusBarStyle, styles } = useTheme(makeStyles);
  const snapshot = useSyncExternalStore(gallery.subscribe, gallery.getSnapshot);
  const [openScreenId, setOpenScreenId] = useState<string | null>(null);
  const openScreen = modules.find((screen) => screen.id === openScreenId);

  // The Android back button closes an open screen instead of the app.
  useEffect(() => {
    if (openScreenId === null) {
      return;
    }
    const subscription = BackHandler.addEventListener('hardwareBackPress', () => {
      setOpenScreenId(null);
      return true;
    });
    return () => subscription.remove();
  }, [openScreenId]);

  return (
    <View style={styles.root}>
      <StatusBar barStyle={statusBarStyle} />
      {openScreen ? (
        <ScreenDetail
          screen={openScreen}
          snapshot={snapshot}
          onRun={() => void gallery.run(openScreen.sections)}
          onBack={() => setOpenScreenId(null)}
        />
      ) : (
        <ScreenList
          platform={Platform.OS}
          screens={modules}
          snapshot={snapshot}
          onRunAll={() => void gallery.runAll()}
          onOpen={setOpenScreenId}
        />
      )}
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
