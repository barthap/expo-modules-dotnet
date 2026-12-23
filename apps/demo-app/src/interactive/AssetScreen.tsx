import { useState } from 'react';
import { Image, StyleSheet, View } from 'react-native';

import { sampleAsset } from '../screens/assetUpstreamChecks';
import type { AssetApi } from '../sources/apiSource';
import { assetSources } from '../sources/asset';
import { Button } from '../views/Button';
import type { Palette } from '../views/palettes';
import { useTheme } from '../views/theme';
import { Field, Group, Result, useAction } from './controls';
import { errorText } from './input';
import { SourceScreen } from './SourceScreen';

export function AssetScreen() {
  return <SourceScreen screenId="asset" sources={assetSources} Body={Download} />;
}

function Download({ api }: { api: AssetApi }) {
  const [uri, setUri] = useState(() => sampleAsset().uri);
  const [type, setType] = useState(() => sampleAsset().type);
  const [file, run] = useAction<string>();

  return (
    <Group title="Download">
      {/* The sample URL is long. A single line would hide most of it. */}
      <Field label="URL" value={uri} onChange={setUri} testID="api-asset-url" multiline />
      <Field label="Type" value={type} onChange={setType} testID="api-asset-type" />
      <Button
        title="Download"
        testID="api-asset-download"
        disabled={file.status === 'running'}
        onPress={() => run(() => api.download(uri, type))}
      />
      <Result state={file} testID="api-asset-result" />
      {/* A new call removes the preview, and with it the error of the last image. */}
      {file.status === 'done' && <Preview uri={file.value} />}
    </Group>
  );
}

function Preview({ uri }: { uri: string }) {
  const styles = useTheme(makeStyles);
  const [error, setError] = useState<string | null>(null);

  return (
    <>
      <View style={styles.frame}>
        <Image
          accessibilityLabel="Downloaded image"
          onError={(event) => setError(errorText(event.nativeEvent.error))}
          resizeMode="contain"
          source={{ uri }}
          style={styles.image}
          testID="api-asset-image"
        />
      </View>
      {error !== null && (
        <Result
          state={{ status: 'failed', error: `The image did not load: ${error}` }}
          testID="api-asset-image-error"
        />
      )}
    </>
  );
}

const makeStyles = (colors: Palette) =>
  StyleSheet.create({
    frame: {
      borderColor: colors.border,
      borderWidth: 1,
    },
    image: {
      height: 120,
      width: 120,
    },
  });
