import type { Screen } from './checks/gallery';
import { coreScreen } from './screens/core';
import { sectionsOf } from './sources/apiSource';
import { assetSources } from './sources/asset';
import { constantsSources } from './sources/constants';
import { cryptoSources } from './sources/crypto';
import { fileSystemSources } from './sources/fileSystem';

export type DemoModule = Screen;

// The order of the screens in the list.
export const modules: DemoModule[] = [
  coreScreen,
  { id: 'asset', title: 'Asset', sections: sectionsOf('asset', assetSources) },
  { id: 'constants', title: 'Constants', sections: sectionsOf('constants', constantsSources) },
  { id: 'crypto', title: 'Crypto', sections: sectionsOf('crypto', cryptoSources) },
  {
    id: 'file-system',
    title: 'File system',
    sections: sectionsOf('file-system', fileSystemSources),
  },
];
