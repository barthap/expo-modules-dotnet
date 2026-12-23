import { Directory, File, Paths } from 'expo-file-system';

import { fileSystemChecks, type InteractiveFileSystemApi } from '../screens/fileSystemChecks';
import type { ApiSource } from './apiSource';

const upstream = { Directory, File, Paths };

export const fileSystemSources: ApiSource<InteractiveFileSystemApi>[] = [
  {
    id: 'upstream',
    title: 'expo-file-system',
    source: 'upstream Expo',
    api: upstream,
    checks: fileSystemChecks(upstream),
  },
];
