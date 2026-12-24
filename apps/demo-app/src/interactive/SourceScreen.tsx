import { useState, type ComponentType } from 'react';
import { StyleSheet, Text, View } from 'react-native';

import type { ApiSource } from '../sources/apiSource';
import type { Palette } from '../views/palettes';
import { useTheme } from '../views/theme';
import { Choice } from './controls';

// Names the package that answers the calls of a screen.
export function SourceLabel({ title, source }: Pick<ApiSource<unknown>, 'title' | 'source'>) {
  const styles = useTheme(makeStyles);

  return (
    <Text style={styles.label}>
      {title} · {source}
    </Text>
  );
}

export function SourceScreen<A>({
  screenId,
  sources,
  Body,
}: {
  screenId: string;
  sources: ApiSource<A>[];
  Body: ComponentType<{ api: A }>;
}) {
  const styles = useTheme(makeStyles);
  const [selected, setSelected] = useState(sources[0].source);
  const source = sources.find((each) => each.source === selected) ?? sources[0];

  return (
    <>
      {sources.length > 1 ? (
        <View style={styles.choice}>
          <Choice
            label="Source"
            options={sources.map((each) => each.source)}
            value={selected}
            onChange={setSelected}
            testID={`api-${screenId}-source`}
          />
        </View>
      ) : (
        <SourceLabel title={source.title} source={source.source} />
      )}
      {/*
        The key starts a new source with no results.
        @ref docs/specs/demo-app.md "Interactive Screens Name Their Source"
      */}
      <Body key={source.id} api={source.api} />
    </>
  );
}

const makeStyles = (colors: Palette) =>
  StyleSheet.create({
    label: {
      color: colors.subtitle,
      fontSize: 13,
      marginTop: 12,
    },
    choice: {
      marginTop: 12,
    },
  });
