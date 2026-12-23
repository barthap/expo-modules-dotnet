import {
  Directory as DotnetDirectory,
  File as DotnetFile,
  Paths as DotnetPaths,
} from 'expo-file-system-dotnet';

import { fileSystemChecks, type InteractiveFileSystemApi } from '../screens/fileSystemChecks';
import type { ApiSource } from './apiSource';

export const fileSystemSources: ApiSource<InteractiveFileSystemApi>[] = [
  {
    id: 'dotnet',
    title: 'expo-file-system-dotnet',
    source: '.NET',
    api: { Directory: DotnetDirectory, File: DotnetFile, Paths: DotnetPaths },
    checks: fileSystemChecks({ Directory: DotnetDirectory, File: DotnetFile, Paths: DotnetPaths }),
  },
];
