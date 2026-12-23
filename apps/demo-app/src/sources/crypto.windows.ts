import * as DotnetCrypto from 'expo-crypto-dotnet';

import { cryptoChecks, type InteractiveCryptoApi } from '../screens/cryptoChecks';
import type { ApiSource } from './apiSource';

export const cryptoSources: ApiSource<InteractiveCryptoApi>[] = [
  {
    id: 'dotnet',
    title: 'expo-crypto-dotnet',
    source: '.NET',
    api: DotnetCrypto,
    checks: cryptoChecks(DotnetCrypto),
  },
];
