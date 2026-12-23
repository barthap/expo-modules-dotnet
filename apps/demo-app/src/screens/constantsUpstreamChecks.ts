import Constants from 'expo-constants';

import { expectEqual, expectMatch } from '../checks/expect';
import type { Check } from '../checks/gallery';

export const constantsUpstreamChecks: Check[] = [
  {
    id: 'session',
    title: 'sessionId is a stable, non-empty string',
    run: () => {
      const sessionId = Constants.sessionId;
      expectMatch(sessionId, /.+/);
      expectEqual(Constants.sessionId, sessionId);
    },
  },
  {
    id: 'config',
    title: 'expoConfig.slug is demo-app',
    run: () => expectEqual(Constants.expoConfig?.slug, 'demo-app'),
  },
];
