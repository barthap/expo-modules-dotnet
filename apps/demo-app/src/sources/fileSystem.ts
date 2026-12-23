import { Directory, File, Paths } from 'expo-file-system';

import { fileSystemChecks, type InteractiveFileSystemApi } from '../screens/fileSystemChecks';
import type { ApiSource } from './apiSource';

export const fileSystemSources: ApiSource<InteractiveFileSystemApi>[] = [
  {
    id: 'upstream',
    title: 'expo-file-system',
    source: 'upstream Expo',
    api: { Directory, File, Paths },
    checks: fileSystemChecks({ Directory, File, Paths }),
  },
];
