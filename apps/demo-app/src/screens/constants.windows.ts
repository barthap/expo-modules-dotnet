import Constants from 'expo-constants';
import dotnetConstants from 'expo-constants-dotnet';

import { expectEqual } from '../checks/expect';
import type { Screen } from '../checks/gallery';
import { constantsUpstreamChecks } from './constantsUpstreamChecks';

export const constantsScreen: Screen = {
  id: 'constants',
  title: 'Constants',
  sections: [
    {
      id: 'constants-dotnet',
      title: 'Upstream API, answered by .NET',
      source: '.NET',
      checks: [
        ...constantsUpstreamChecks,
        {
          id: 'source',
          title: 'The upstream import reaches .NET',
          // The session ID is new in each module, so equal IDs mean one module.
          run: () => expectEqual(Constants.sessionId, dotnetConstants.sessionId),
        },
      ],
    },
  ],
};
