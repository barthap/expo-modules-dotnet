import * as Crypto from 'expo-crypto';
import * as DotnetCrypto from 'expo-crypto-dotnet';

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
    {
      id: 'crypto-dotnet',
      title: 'expo-crypto-dotnet',
      source: '.NET',
      checks: cryptoChecks(DotnetCrypto),
    },
  ],
};
