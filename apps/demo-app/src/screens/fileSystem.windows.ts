import {
  Directory as DotnetDirectory,
  File as DotnetFile,
  Paths as DotnetPaths,
} from 'expo-file-system-dotnet';

import type { Screen } from '../checks/gallery';
import { fileSystemChecks } from './fileSystemChecks';

export const fileSystemScreen: Screen = {
  id: 'file-system',
  title: 'File system',
  sections: [
    {
      id: 'file-system-dotnet',
      title: 'expo-file-system-dotnet',
      source: '.NET',
      checks: fileSystemChecks({ Directory: DotnetDirectory, File: DotnetFile, Paths: DotnetPaths }),
    },
  ],
};
