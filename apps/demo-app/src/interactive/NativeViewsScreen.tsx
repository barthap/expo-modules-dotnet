import { useRef, useState } from 'react';
import { StyleSheet, Text } from 'react-native';

import {
  ExampleCardView,
  ExampleSliderView,
  type ExampleCardRef,
  type ExampleSliderRef,
} from 'example-module/src/views';
import { Button } from '../views/Button';
import { Choice, Group, Result, useAction } from './controls';

const GREEN = [
  { color: '#059669', position: 0 },
  { color: '#FACC15', position: 1 },
];

export function NativeViewsScreen() {
  return (
    <>
      <Card />
      <Slider />
    </>
  );
}

function Card() {
  const ref = useRef<ExampleCardRef>(null);
  const [mounted, setMounted] = useState<'yes' | 'no'>('yes');
  const [shape, setShape] = useState<'default' | 'Square' | 'Rounded'>('default');
  const [gradient, setGradient] = useState<'default' | 'green'>('default');
  const [update, setUpdate] = useState('');
  const [presses, setPresses] = useState(0);
  const [angle, run] = useAction<number>();

  return (
    <Group title="Composition view">
      <Choice label="Mounted" options={['yes', 'no']} value={mounted} onChange={setMounted} testID="api-views-mounted" />
      <Choice label="Shape" options={['default', 'Square', 'Rounded']} value={shape} onChange={setShape} testID="api-views-shape" />
      <Choice label="Gradient" options={['default', 'green']} value={gradient} onChange={setGradient} testID="api-views-gradient" />
      {mounted === 'yes' ? (
        <ExampleCardView
          ref={ref}
          gradient={gradient === 'green' ? GREEN : undefined}
          onPropsUpdate={({ nativeEvent }) =>
            setUpdate(`${nativeEvent.initial ? 'first' : 'next'}: ${nativeEvent.changed.join(', ')}`)
          }
          shape={shape === 'default' ? undefined : shape}
          style={styles.card}
          testID="api-views-card">
          <Text style={styles.cardText}>React children</Text>
          <Button title={`Pressed ${presses}`} testID="api-views-child" onPress={() => setPresses(presses + 1)} />
        </ExampleCardView>
      ) : null}
      <Text style={styles.note}>Last props update: {update}</Text>
      <Button
        title="Spin"
        testID="api-views-spin"
        disabled={angle.status === 'running'}
        onPress={() => run(() => ref.current!.spinAsync(90))}
      />
      <Result state={angle} testID="api-views-spin-result" />
    </Group>
  );
}

function Slider() {
  const ref = useRef<ExampleSliderRef>(null);
  const [header, setHeader] = useState<'none' | 'Volume'>('none');
  const [event, setEvent] = useState<number>();
  const [value, run] = useAction<number>();

  return (
    <Group title="WinUI view">
      <Choice label="Header" options={['none', 'Volume']} value={header} onChange={setHeader} testID="api-views-header" />
      <ExampleSliderView
        ref={ref}
        header={header === 'none' ? null : header}
        onValueChange={({ nativeEvent }) => setEvent(nativeEvent.payload)}
        style={styles.slider}
        testID="api-views-slider"
        value={40}
      />
      <Text style={styles.note}>Last value event: {event}</Text>
      <Button title="Read value" testID="api-views-read" onPress={() => run(() => ref.current!.getValue())} />
      <Button
        title="Reset"
        testID="api-views-reset"
        onPress={() =>
          run(async () => {
            await ref.current!.reset();
            return ref.current!.getValue();
          })
        }
      />
      <Result state={value} testID="api-views-value" />
    </Group>
  );
}

const styles = StyleSheet.create({
  card: { alignSelf: 'stretch', gap: 8, height: 140, padding: 20 },
  cardText: { color: 'white', fontSize: 20, fontWeight: '700' },
  note: { color: 'gray', fontSize: 14 },
  slider: { alignSelf: 'stretch' },
});
