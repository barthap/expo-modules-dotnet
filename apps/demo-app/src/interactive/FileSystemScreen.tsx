import { useCallback, useEffect, useMemo, useState } from 'react';
import { StyleSheet, Text, View } from 'react-native';

import type { InteractiveFileSystemApi } from '../screens/fileSystemChecks';
import { fileSystemSources } from '../sources/fileSystem';
import { Button } from '../views/Button';
import type { Palette } from '../views/palettes';
import { useTheme } from '../views/theme';
import { Field, Group, Result, useAction } from './controls';
import { createFileStore, folderName, type FileEntry } from './fileStore';
import { SourceScreen } from './SourceScreen';

export function FileSystemScreen() {
  return <SourceScreen screenId="file-system" sources={fileSystemSources} Body={Files} />;
}

function Files({ api }: { api: InteractiveFileSystemApi }) {
  const styles = useTheme(makeStyles);
  const store = useMemo(() => createFileStore(api), [api]);
  const [newName, setNewName] = useState('a.txt');
  const [editor, setEditor] = useState<{ name: string; text: string } | null>(null);
  // Two states, so that a new list does not replace the error of a change.
  const [outcome, run] = useAction<string>();
  const [files, read] = useAction<FileEntry[]>();
  const refresh = useCallback(() => read(() => store.list()), [read, store]);
  const running = outcome.status === 'running';

  useEffect(refresh, [refresh]);

  function change(done: string, body: () => Promise<unknown>) {
    run(async () => {
      try {
        await body();
        return done;
      } finally {
        refresh();
      }
    });
  }

  // The editor must not save under a name that is gone.
  function closeEditorOf(name: string) {
    setEditor((open) => (open?.name === name ? null : open));
  }

  function openFile(name: string) {
    change(`Opened ${name}`, async () => {
      setEditor(null);
      setEditor({ name, text: await store.read(name) });
    });
  }

  return (
    <>
      <Group title="Files">
        {/* Create, Copy, and Rename use this name. */}
        <Field
          label="New name"
          value={newName}
          onChange={setNewName}
          testID="api-file-system-name"
        />
        <View style={styles.actions}>
          <Button
            title="Create"
            label="Create a file with the new name"
            testID="api-file-system-create"
            disabled={running}
            onPress={() => change(`Created ${newName}`, () => store.create(newName))}
          />
          <Button
            title="Delete all"
            label="Delete all files"
            testID="api-file-system-remove-all"
            disabled={running}
            onPress={() =>
              change('Deleted all files', async () => {
                await store.removeAll();
                setEditor(null);
              })
            }
          />
        </View>
        <Result state={outcome} testID="api-file-system-result" />
      </Group>
      {editor && (
        <Group title={`Edit ${editor.name}`}>
          <Field
            label="Text"
            accessibilityLabel={`Text of ${editor.name}`}
            value={editor.text}
            onChange={(text) => setEditor({ name: editor.name, text })}
            testID="api-file-system-text"
            multiline
          />
          <Button
            title="Save"
            label={`Save ${editor.name}`}
            testID="api-file-system-save"
            disabled={running}
            onPress={() =>
              change(`Saved ${editor.name}`, () => store.save(editor.name, editor.text))
            }
          />
        </Group>
      )}
      <Group title={`Folder ${folderName}`}>
        {files.status !== 'done' ? (
          <Result state={files} testID="api-file-system-list" />
        ) : files.value.length === 0 ? (
          <Result
            state={{ status: 'done', value: 'No files' }}
            testID="api-file-system-list"
          />
        ) : (
          files.value.map(({ name, size }) => {
            const details = size === null ? 'size unknown' : `${size} B`;
            const button = (
              title: string,
              action: string,
              onPress: () => void,
              label = `${title} ${name}`
            ) => (
              <Button
                title={title}
                label={label}
                compact
                testID={`api-file-system-${action}-${name}`}
                disabled={running}
                onPress={onPress}
              />
            );
            return (
              <View key={name} style={styles.file}>
                {/* iOS drops the testID of a Text, so an accessible View carries it. */}
                <View
                  accessible
                  accessibilityLabel={`${name}, ${details}`}
                  testID={`api-file-system-file-${name}`}>
                  <Text style={styles.name}>{name}</Text>
                  <Text style={styles.details}>{details}</Text>
                </View>
                <View style={styles.actions}>
                  {button('Open', 'open', () => openFile(name))}
                  {button(
                    'Copy',
                    'copy',
                    () => change(`Copied ${name} to ${newName}`, () => store.copy(name, newName)),
                    `Copy ${name} to the new name`
                  )}
                  {button(
                    'Rename',
                    'rename',
                    () =>
                      change(`Renamed ${name} to ${newName}`, async () => {
                        await store.rename(name, newName);
                        closeEditorOf(name);
                      }),
                    `Rename ${name} to the new name`
                  )}
                  {button('Delete', 'delete', () =>
                    change(`Deleted ${name}`, async () => {
                      await store.remove(name);
                      closeEditorOf(name);
                    })
                  )}
                </View>
              </View>
            );
          })
        )}
      </Group>
    </>
  );
}

const makeStyles = (colors: Palette) =>
  StyleSheet.create({
    actions: {
      flexDirection: 'row',
      flexWrap: 'wrap',
      gap: 8,
    },
    file: {
      alignSelf: 'stretch',
      gap: 4,
    },
    name: {
      color: colors.text,
      fontSize: 16,
    },
    details: {
      color: colors.subtitle,
      fontSize: 13,
    },
  });
