import constants from 'expo-constants-dotnet';
import { Platform } from 'react-native';

import { expectEqual, expectMatch } from '../checks/expect';
import type { Check } from '../checks/gallery';

export const constantsDotnetChecks: Check[] = [
  {
    id: 'session',
    title: 'sessionId is a stable, non-empty string',
    run: () => {
      const sessionId = constants.sessionId;
      expectMatch(sessionId, /.+/);
      expectEqual(constants.sessionId, sessionId);
    },
  },
  {
    id: 'platform',
    title: 'platform is Platform.OS',
    run: () => expectEqual(constants.platform, Platform.OS),
  },
  {
    id: 'config',
    title: 'The manifest slug is demo-app',
    run: () => expectEqual(JSON.parse(constants.manifest ?? 'null')?.slug, 'demo-app'),
  },
];
