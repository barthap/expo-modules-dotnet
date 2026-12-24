import { useColorScheme } from 'react-native';

import { palettes, type Palette } from './palettes';

const cache = new WeakMap<(colors: Palette) => unknown, Map<Palette, unknown>>();

// Returns `makeStyles` of the palette that matches the system appearance. Pass a
// function that is declared outside of a component: its results are cached.
export function useTheme<T>(makeStyles: (colors: Palette) => T): T {
  const colors = useColorScheme() === 'dark' ? palettes.dark : palettes.light;
  let results = cache.get(makeStyles);
  if (!results) {
    results = new Map();
    cache.set(makeStyles, results);
  }
  if (!results.has(colors)) {
    results.set(colors, makeStyles(colors));
  }
  return results.get(colors) as T;
}

// The Android navigation bar and the React Native warning bar cover the end of a long list.
export const scrollBottomPadding = 96;
