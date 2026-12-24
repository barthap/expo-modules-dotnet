import { expectEqual, expectMatch } from '../checks/expect';
import type { Check } from '../checks/gallery';

export type CryptoApi<A extends string> = {
  CryptoDigestAlgorithm: { SHA256: A; SHA512: A };
  digestStringAsync(algorithm: A, data: string): Promise<string>;
  digest(algorithm: A, data: Uint8Array<ArrayBuffer>): Promise<ArrayBuffer>;
  getRandomBytes(byteCount: number): Uint8Array;
  getRandomValues(target: Uint8Array): Uint8Array;
  randomUUID(): string;
};

// What the interactive screen calls, in the smallest form that both packages have.
export type InteractiveCryptoApi = CryptoApi<string> & {
  CryptoDigestAlgorithm: { SHA1: string; SHA384: string; MD5: string };
  CryptoEncoding: { HEX: string; BASE64: string };
  digestStringAsync(
    algorithm: string,
    data: string,
    options?: { encoding: string }
  ): Promise<string>;
};

const uuidV4 = /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;

function hex(bytes: Uint8Array): string {
  return Array.from(bytes, (byte) => byte.toString(16).padStart(2, '0')).join('');
}

export function cryptoChecks<A extends string>(api: CryptoApi<A>): Check[] {
  return [
    {
      id: 'sha256',
      title: 'digestStringAsync() returns the SHA-256 of a string',
      run: async () => {
        const digest = await api.digestStringAsync(api.CryptoDigestAlgorithm.SHA256, 'abc');
        expectEqual(digest, 'ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad');
      },
    },
    {
      id: 'sha512',
      title: 'digest() returns the SHA-512 of bytes',
      run: async () => {
        const data = new Uint8Array([0x61, 0x62, 0x63]); // 'abc'
        const digest = await api.digest(api.CryptoDigestAlgorithm.SHA512, data);
        expectEqual(
          hex(new Uint8Array(digest)),
          'ddaf35a193617abacc417349ae20413112e6fa4e89a97ea20a9eeee64b55d39a' +
            '2192992a274fc1a836ba3c23a3feebbd454d4423643ce80e2a9ac94fa54ca49f'
        );
      },
    },
    {
      id: 'random-bytes',
      title: 'getRandomBytes() returns new bytes on each call',
      run: () => {
        const bytes = api.getRandomBytes(32);
        expectEqual(bytes.length, 32);
        expectEqual(hex(bytes) === hex(api.getRandomBytes(32)), false);
      },
    },
    {
      id: 'random-values',
      title: 'getRandomValues() fills an array in place',
      run: () => {
        const bytes = new Uint8Array(32);
        api.getRandomValues(bytes);
        expectEqual(
          bytes.some((byte) => byte !== 0),
          true
        );
      },
    },
    {
      id: 'uuid',
      title: 'randomUUID() returns a new version 4 UUID',
      run: () => {
        const uuid = api.randomUUID();
        expectMatch(uuid, uuidV4);
        expectEqual(uuid === api.randomUUID(), false);
      },
    },
  ];
}
