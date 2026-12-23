import * as DotnetCrypto from 'expo-crypto-dotnet';

import type { Screen } from '../checks/gallery';
import { cryptoChecks } from './cryptoChecks';

export const cryptoScreen: Screen = {
  id: 'crypto',
  title: 'Crypto',
  sections: [
    {
      id: 'crypto-dotnet',
      title: 'expo-crypto-dotnet',
      source: '.NET',
      checks: cryptoChecks(DotnetCrypto),
    },
  ],
};
