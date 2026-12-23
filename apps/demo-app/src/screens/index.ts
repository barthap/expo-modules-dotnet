import type { Screen } from '../checks/gallery';
import { assetScreen } from './asset';
import { buffersScreen } from './buffers';
import { callbacksScreen } from './callbacks';
import { constantsScreen } from './constants';
import { cryptoScreen } from './crypto';
import { errorsScreen } from './errors';
import { eventsScreen } from './events';
import { fileSystemScreen } from './fileSystem';
import { functionsScreen } from './functions';
import { recordsScreen } from './records';
import { sharedObjectsScreen } from './sharedObjects';

// The order of the screens in the list.
export const screens: Screen[] = [
  functionsScreen,
  recordsScreen,
  callbacksScreen,
  eventsScreen,
  sharedObjectsScreen,
  buffersScreen,
  errorsScreen,
  assetScreen,
  constantsScreen,
  cryptoScreen,
  fileSystemScreen,
];
