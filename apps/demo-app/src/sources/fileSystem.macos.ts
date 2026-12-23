import { Directory, File, Paths } from 'expo-file-system';
import {
  Directory as DotnetDirectory,
  File as DotnetFile,
  Paths as DotnetPaths,
} from 'expo-file-system-dotnet';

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
  {
    id: 'dotnet',
    title: 'expo-file-system-dotnet',
    source: '.NET',
    api: { Directory: DotnetDirectory, File: DotnetFile, Paths: DotnetPaths },
    checks: fileSystemChecks({ Directory: DotnetDirectory, File: DotnetFile, Paths: DotnetPaths }),
  },
];
