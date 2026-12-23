import { Directory, File, Paths } from 'expo-file-system';
import {
  Directory as DotnetDirectory,
  File as DotnetFile,
  Paths as DotnetPaths,
} from 'expo-file-system-dotnet';

import { fileSystemChecks, type InteractiveFileSystemApi } from '../screens/fileSystemChecks';
import type { ApiSource } from './apiSource';

const upstream = { Directory, File, Paths };
const dotnet = { Directory: DotnetDirectory, File: DotnetFile, Paths: DotnetPaths };

export const fileSystemSources: ApiSource<InteractiveFileSystemApi>[] = [
  {
    id: 'upstream',
    title: 'expo-file-system',
    source: 'upstream Expo',
    api: upstream,
    checks: fileSystemChecks(upstream),
  },
  {
    id: 'dotnet',
    title: 'expo-file-system-dotnet',
    source: '.NET',
    api: dotnet,
    checks: fileSystemChecks(dotnet),
  },
];
