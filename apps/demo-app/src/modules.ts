import type { ComponentType } from 'react';

import type { Screen } from './checks/gallery';
import { AssetScreen } from './interactive/AssetScreen';
import { ConstantsScreen } from './interactive/ConstantsScreen';
import { CoreScreen } from './interactive/CoreScreen';
import { CryptoScreen } from './interactive/CryptoScreen';
import { FileSystemScreen } from './interactive/FileSystemScreen';
import { coreScreen } from './screens/core';
import { sectionsOf } from './sources/apiSource';
import { assetSources } from './sources/asset';
import { constantsSources } from './sources/constants';
import { cryptoSources } from './sources/crypto';
import { fileSystemSources } from './sources/fileSystem';
import { nativeViewsModules } from './sources/nativeViews';

// Both tabs read this list.
export type DemoModule = Screen & { Interactive: ComponentType };

// The order of the screens in both lists.
export const modules: DemoModule[] = [
  { ...coreScreen, Interactive: CoreScreen },
  {
    id: 'asset',
    title: 'Asset',
    sections: sectionsOf('asset', assetSources),
    Interactive: AssetScreen,
  },
  {
    id: 'constants',
    title: 'Constants',
    sections: sectionsOf('constants', constantsSources),
    Interactive: ConstantsScreen,
  },
  {
    id: 'crypto',
    title: 'Crypto',
    sections: sectionsOf('crypto', cryptoSources),
    Interactive: CryptoScreen,
  },
  {
    id: 'file-system',
    title: 'File system',
    sections: sectionsOf('file-system', fileSystemSources),
    Interactive: FileSystemScreen,
  },
  ...nativeViewsModules,
];
