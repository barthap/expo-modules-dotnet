import type { Screen } from '../checks/gallery';
import { assetScreen } from './asset';
import { constantsScreen } from './constants';
import { coreScreen } from './core';
import { cryptoScreen } from './crypto';
import { fileSystemScreen } from './fileSystem';

// The order of the screens in the list.
export const screens: Screen[] = [
  coreScreen,
  assetScreen,
  constantsScreen,
  cryptoScreen,
  fileSystemScreen,
];
