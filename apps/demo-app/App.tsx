import { Asset } from 'expo-asset';
import UpstreamConstants from 'expo-constants';
import {
  add,
  addStatusListener,
  createCounter,
  echoCounter,
  describeUser,
  emitStatusAsync,
  getMessageAsync,
  transformWithCallback,
} from 'example-module';
import { useEffect, useState } from 'react';
import { Platform, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';

import dotnetConstants from './src/dotnetConstants';

type CapabilityKey = 'add' | 'async' | 'record' | 'callback' | 'event' | 'shared' | 'asset';

type Capability = {
  key: CapabilityKey;
  label: string;
  button: string;
};

const capabilities: Capability[] = [
  { key: 'add', label: 'Add', button: 'Run add' },
  { key: 'async', label: 'Async function', button: 'Call async' },
  { key: 'record', label: 'Record', button: 'Send record' },
  { key: 'callback', label: 'Callback', button: 'Invoke callback' },
  { key: 'event', label: 'Event', button: 'Emit event' },
  { key: 'shared', label: 'Shared object', button: 'Run counter' },
  { key: 'asset', label: 'Upstream expo-asset', button: 'Download asset' },
];

const initialResults: Record<CapabilityKey, string> = {
  add: 'Not run yet',
  async: 'Tap to call getMessageAsync()',
  record: 'Tap to send a JS object into a C# record',
  callback: 'Tap to let C# invoke a JS function',
  event: 'Tap to emit the status event from C#',
  shared: 'Tap to construct and release a shared counter',
  asset: 'Tap to download a bundled image through upstream expo-asset',
};

// The bundled image that upstream expo-asset downloads. On Windows with the
// withDotnetModules opt-in, the download runs in ExpoAssetDotnet.
const sampleAsset = require('./assets/sample.png');

export default function App() {
  const [results, setResults] = useState(initialResults);

  function setResult(key: CapabilityKey, value: string) {
    setResults(previous => ({ ...previous, [key]: value }));
  }

  function markStillWaiting(key: CapabilityKey, waitingValue: string, nextValue: string) {
    setTimeout(() => {
      setResults(previous =>
        previous[key] === waitingValue ? { ...previous, [key]: nextValue } : previous
      );
    }, 1500);
  }

  function runAdd() {
    try {
      const result = add(22, 20);
      if (result !== 42) {
        throw new Error(`Unexpected C# module result: ${String(result)}`);
      }

      console.log('[ExampleModule] C# add(22, 20) returned', result);
      setResult('add', `22 + 20 = ${result}`);
    } catch (caught) {
      console.error('[ExampleModule] add failed', caught);
      setResult('add', caught instanceof Error ? caught.message : String(caught));
    }
  }

  async function runAsync() {
    const waiting = 'Waiting for Promise...';
    setResult('async', waiting);
    markStillWaiting('async', waiting, 'Still waiting for getMessageAsync()');

    try {
      setResult('async', await getMessageAsync());
    } catch (caught) {
      setResult('async', caught instanceof Error ? caught.message : String(caught));
    }
  }

  function runRecord() {
    try {
      const user = describeUser({ age: 37, name: 'Ada' });
      setResult('record', `${user.name}, ${user.age}: ${user.summary}`);
    } catch (caught) {
      setResult('record', caught instanceof Error ? caught.message : String(caught));
    }
  }

  function runCallback() {
    try {
      const result = transformWithCallback(
        'JS',
        value => `JS callback received "${value}"`
      );
      setResult('callback', result);
    } catch (caught) {
      setResult('callback', caught instanceof Error ? caught.message : String(caught));
    }
  }

  function runEvent() {
    const waiting = 'Waiting for the status event...';
    setResult('event', waiting);
    markStillWaiting('event', waiting, 'Still waiting for the status event');
    emitStatusAsync('button').catch(caught => {
      setResult('event', caught instanceof Error ? caught.message : String(caught));
    });
  }


  function runSharedObject() {
    try {
      const counter = createCounter(40);
      let message: string;
      try {
        const value = counter.increment(2);
        const echoed = echoCounter(counter);
        message = `count = ${value}, identity ${echoed === counter ? 'kept' : 'lost'}`;
      } finally {
        counter.release();
      }
      try {
        counter.increment(1);
        message += '; released counter unexpectedly usable';
      } catch (caught) {
        message += `; after release: ${caught instanceof Error ? caught.message : String(caught)}`;
      }
      setResult('shared', message);
    } catch (caught) {
      setResult('shared', caught instanceof Error ? caught.message : String(caught));
    }
  }

  async function runAsset() {
    setResult('asset', 'Downloading...');
    try {
      const asset = Asset.fromModule(sampleAsset);
      await asset.downloadAsync();
      console.log('[expo-asset] upstream downloadAsync returned', asset.localUri);
      setResult('asset', asset.localUri ?? 'Downloaded, but localUri is null');
    } catch (caught) {
      console.error('[expo-asset] upstream downloadAsync failed', caught);
      setResult('asset', caught instanceof Error ? caught.message : String(caught));
    }
  }

  function runCapability(key: CapabilityKey) {
    switch (key) {
      case 'add':
        runAdd();
        return;
      case 'async':
        void runAsync();
        return;
      case 'record':
        runRecord();
        return;
      case 'callback':
        runCallback();
        return;
      case 'event':
        runEvent();
        return;
      case 'shared':
        runSharedObject();
        return;
      case 'asset':
        void runAsset();
        return;
    }
  }

  useEffect(() => {
    let removeStatusListener = () => {};
    try {
      const subscription = addStatusListener(payload => {
        setResult('event', payload);
      });
      removeStatusListener = () => subscription.remove();
    } catch (caught) {
      setResult('event', caught instanceof Error ? caught.message : String(caught));
    }

    runAdd();
    console.log(
      '[expo-constants] upstream sessionId',
      UpstreamConstants.sessionId,
      ...(dotnetConstants === null
        ? []
        : [
            UpstreamConstants.sessionId === dotnetConstants.sessionId
              ? 'matches .NET'
              : 'does not match .NET',
          ]),
      '| executionEnvironment',
      UpstreamConstants.executionEnvironment,
      '| expoConfig',
      UpstreamConstants.expoConfig === null
        ? 'null'
        : `name=${UpstreamConstants.expoConfig.name} slug=${UpstreamConstants.expoConfig.slug}`
    );
    void runAsset();

    return () => {
      removeStatusListener();
    };
  }, []);

  return (
    <View style={styles.screen}>
      <ScrollView contentContainerStyle={styles.container}>
        <Text style={styles.title}>Expo.ModulesCore {Platform.OS}</Text>
        <Text style={styles.subtitle}>ExampleModule interactive showcase</Text>
        <View style={styles.rows}>
          {dotnetConstants !== null && (
            <View style={styles.row}>
              <Text style={styles.label}>Constants</Text>
              <Text style={styles.value}>
                {dotnetConstants.platform} · app {dotnetConstants.nativeAppVersion ?? 'null'} ·
                build {dotnetConstants.nativeBuildVersion ?? 'null'}
              </Text>
              <Text style={styles.value}>session {dotnetConstants.sessionId}</Text>
            </View>
          )}
          <View style={styles.row}>
            <Text style={styles.label}>Upstream expo-constants</Text>
            <Text style={styles.value}>
              session {UpstreamConstants.sessionId ?? 'undefined'}
              {dotnetConstants !== null &&
                (UpstreamConstants.sessionId === dotnetConstants.sessionId
                  ? ' (from .NET)'
                  : ' (not from .NET)')}
            </Text>
            <Text style={styles.value}>
              {UpstreamConstants.executionEnvironment} · expoConfig{' '}
              {UpstreamConstants.expoConfig?.name ?? 'null'}
            </Text>
          </View>
          {capabilities.map(capability => (
            <View key={capability.key} style={styles.row}>
              <View style={styles.rowHeader}>
                <Text style={styles.label}>{capability.label}</Text>
                <Pressable
                  accessibilityRole="button"
                  onPress={() => runCapability(capability.key)}
                  style={({ pressed }) => [
                    styles.button,
                    pressed ? styles.buttonPressed : null,
                  ]}>
                  <Text style={styles.buttonText}>{capability.button}</Text>
                </Pressable>
              </View>
              <Text style={styles.value}>{results[capability.key]}</Text>
            </View>
          ))}
        </View>
      </ScrollView>
    </View>
  );
}

const styles = StyleSheet.create({
  screen: {
    flex: 1,
    backgroundColor: '#f4f6f1',
  },
  container: {
    flexGrow: 1,
    justifyContent: 'center',
    padding: 24,
  },
  title: {
    color: '#24515c',
    fontSize: 24,
    fontWeight: '700',
    marginBottom: 6,
  },
  subtitle: {
    color: '#5b6170',
    fontSize: 15,
    marginBottom: 24,
  },
  rows: {
    borderColor: '#cfd8dc',
    borderTopWidth: 1,
  },
  row: {
    borderBottomWidth: 1,
    borderColor: '#cfd8dc',
    paddingVertical: 14,
  },
  rowHeader: {
    alignItems: 'center',
    flexDirection: 'row',
    justifyContent: 'space-between',
    marginBottom: 6,
  },
  label: {
    color: '#716033',
    fontSize: 13,
    fontWeight: '700',
    textTransform: 'uppercase',
  },
  value: {
    color: '#111827',
    fontSize: 18,
    fontWeight: '600',
  },
  button: {
    alignItems: 'center',
    backgroundColor: '#24515c',
    borderRadius: 6,
    minHeight: 36,
    minWidth: 112,
    justifyContent: 'center',
    paddingHorizontal: 14,
  },
  buttonPressed: {
    backgroundColor: '#183a42',
  },
  buttonText: {
    color: '#fff',
    fontSize: 13,
    fontWeight: '700',
  },
});
