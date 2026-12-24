import { useCallback, useEffect } from 'react';
import { StyleSheet, Text, View } from 'react-native';

import type { ConstantsApi } from '../sources/apiSource';
import { constantsSources } from '../sources/constants';
import { Button } from '../views/Button';
import type { Palette } from '../views/palettes';
import { useTheme } from '../views/theme';
import { constantRows, type ConstantRow } from './constantRows';
import { Group, Result, useAction } from './controls';
import { SourceScreen } from './SourceScreen';

export function ConstantsScreen() {
  return <SourceScreen screenId="constants" sources={constantsSources} Body={Constants} />;
}

function Constants({ api }: { api: ConstantsApi }) {
  const styles = useTheme(makeStyles);
  const [rows, run] = useAction<ConstantRow[]>();
  const read = useCallback(() => run(() => constantRows(api.read())), [api, run]);

  useEffect(read, [read]);

  return (
    <Group title="Constants">
      <Button
        title="Read again"
        testID="api-constants-read"
        disabled={rows.status === 'running'}
        onPress={read}
      />
      {rows.status === 'done' ? (
        rows.value.map(({ name, text }) => (
          // iOS drops the testID of a Text, so an accessible View carries it and the text.
          <View
            key={name}
            accessible
            accessibilityLabel={`${name}: ${text}`}
            style={styles.row}
            testID={`api-constants-${name}`}>
            <Text style={styles.name}>{name}</Text>
            <Text style={styles.value}>{text}</Text>
          </View>
        ))
      ) : (
        <Result state={rows} testID="api-constants-result" />
      )}
    </Group>
  );
}

const makeStyles = (colors: Palette) =>
  StyleSheet.create({
    row: {
      alignSelf: 'stretch',
    },
    name: {
      color: colors.subtitle,
      fontSize: 13,
    },
    value: {
      color: colors.text,
      fontSize: 16,
    },
  });
