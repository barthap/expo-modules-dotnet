import type { ComponentType } from 'react';

import type { Screen } from '../checks/gallery';
import { NativeViewsScreen } from '../interactive/NativeViewsScreen';

// A check has no rendered view, so this screen has no checks.
export const nativeViewsModules: (Screen & { Interactive: ComponentType })[] = [
  { id: 'native-views', title: 'Native views', sections: [], Interactive: NativeViewsScreen },
];
