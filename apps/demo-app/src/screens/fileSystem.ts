import { Directory, File, Paths } from 'expo-file-system';

import type { Screen } from '../checks/gallery';
import { fileSystemChecks } from './fileSystemChecks';

export const fileSystemScreen: Screen = {
  id: 'file-system',
  title: 'File system',
  sections: [
    {
      id: 'file-system-upstream',
      title: 'expo-file-system',
      source: 'upstream Expo',
      checks: fileSystemChecks({ Directory, File, Paths }),
    },
  ],
};
