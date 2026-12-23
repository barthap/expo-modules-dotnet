import * as Crypto from 'expo-crypto';

import type { Screen } from '../checks/gallery';
import { cryptoChecks } from './cryptoChecks';

export const cryptoScreen: Screen = {
  id: 'crypto',
  title: 'Crypto',
  sections: [
    {
      id: 'crypto-upstream',
      title: 'expo-crypto',
      source: 'upstream Expo',
      checks: cryptoChecks(Crypto),
    },
  ],
};
