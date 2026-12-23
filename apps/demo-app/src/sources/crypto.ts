import * as Crypto from 'expo-crypto';

import { cryptoChecks, type InteractiveCryptoApi } from '../screens/cryptoChecks';
import type { ApiSource } from './apiSource';

export const cryptoSources: ApiSource<InteractiveCryptoApi>[] = [
  {
    id: 'upstream',
    title: 'expo-crypto',
    source: 'upstream Expo',
    api: Crypto,
    checks: cryptoChecks(Crypto),
  },
];
