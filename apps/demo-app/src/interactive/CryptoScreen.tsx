import { useState } from 'react';

import { cryptoSources } from '../sources/crypto';
import type { InteractiveCryptoApi } from '../screens/cryptoChecks';
import { Button } from '../views/Button';
import { Choice, Field, Group, Result, useAction } from './controls';
import { hexBytes, parseInteger } from './input';
import { SourceScreen } from './SourceScreen';

export function CryptoScreen() {
  return <SourceScreen screenId="crypto" sources={cryptoSources} Body={Crypto} />;
}

function Crypto({ api }: { api: InteractiveCryptoApi }) {
  return (
    <>
      <Digest api={api} />
      <RandomBytes api={api} />
      <Uuid api={api} />
    </>
  );
}

function Digest({ api }: { api: InteractiveCryptoApi }) {
  const { SHA1, SHA256, SHA384, SHA512, MD5 } = api.CryptoDigestAlgorithm;
  const { HEX, BASE64 } = api.CryptoEncoding;
  const [text, setText] = useState('hello');
  const [algorithm, setAlgorithm] = useState(SHA256);
  const [encoding, setEncoding] = useState(HEX);
  const [digest, run] = useAction<string>();

  return (
    <Group title="Digest">
      <Field label="Text" value={text} onChange={setText} testID="api-crypto-text" />
      <Choice
        label="Algorithm"
        options={[SHA1, SHA256, SHA384, SHA512, MD5]}
        value={algorithm}
        onChange={setAlgorithm}
        testID="api-crypto-algorithm"
      />
      <Choice
        label="Encoding"
        options={[HEX, BASE64]}
        value={encoding}
        onChange={setEncoding}
        testID="api-crypto-encoding"
      />
      <Button
        title="Digest"
        testID="api-crypto-digest"
        disabled={digest.status === 'running'}
        onPress={() => run(() => api.digestStringAsync(algorithm, text, { encoding }))}
      />
      <Result state={digest} testID="api-crypto-digest-result" />
    </Group>
  );
}

function RandomBytes({ api }: { api: InteractiveCryptoApi }) {
  const [count, setCount] = useState('16');
  const [bytes, run] = useAction<Uint8Array>();

  return (
    <Group title="Random bytes">
      <Field label="Count" value={count} onChange={setCount} testID="api-crypto-count" />
      <Button
        title="Generate"
        testID="api-crypto-generate"
        disabled={bytes.status === 'running'}
        onPress={() => run(() => api.getRandomBytes(parseInteger(count, 'Count', 0, 1024)))}
      />
      <Result
        state={bytes}
        testID="api-crypto-bytes-result"
        render={(value) => (value.length > 0 ? hexBytes(value) : 'No bytes')}
      />
    </Group>
  );
}

function Uuid({ api }: { api: InteractiveCryptoApi }) {
  const [uuid, run] = useAction<string>();

  return (
    <Group title="UUID">
      <Button
        title="New UUID"
        testID="api-crypto-uuid"
        disabled={uuid.status === 'running'}
        onPress={() => run(() => api.randomUUID())}
      />
      <Result state={uuid} testID="api-crypto-uuid-result" />
    </Group>
  );
}
