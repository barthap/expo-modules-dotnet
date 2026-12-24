import { describe, expect, it } from 'vitest';

import { fakeFileSystem } from '../../screens/__tests__/fakeFileSystem';
import type { InteractiveFileSystemApi } from '../../screens/fileSystemChecks';
import { createFileStore } from '../fileStore';
import { InputError } from '../input';

const folder = 'file:///cache/demo-app-files/';

function newStore() {
  const fake = fakeFileSystem();
  return { ...fake, store: createFileStore(fake.api) };
}

async function storeWith(files: Record<string, string>) {
  const fake = newStore();
  for (const [name, text] of Object.entries(files)) {
    await fake.store.create(name);
    await fake.store.save(name, text);
  }
  return fake;
}

// Each use of this API throws an error that is not an InputError.
function untouchableApi(): InteractiveFileSystemApi {
  const fail = () => {
    throw new Error('the API was called');
  };
  return {
    File: fail,
    Directory: fail,
    Paths: {
      get cache() {
        return fail();
      },
    },
  } as unknown as InteractiveFileSystemApi;
}

describe('createFileStore', () => {
  it('lists nothing before the folder exists, and does not create it', () => {
    const { store, folders } = newStore();

    expect(store.list()).toEqual([]);
    expect([...folders]).toEqual([]);
  });

  it('creates an empty file in its folder', async () => {
    const { store, files, folders } = newStore();

    await store.create('a.txt');

    expect([...folders]).toEqual([folder]);
    expect([...files.keys()]).toEqual([`${folder}a.txt`]);
    expect(store.list()).toEqual([{ name: 'a.txt', size: 0 }]);
  });

  it('lists the name and size of each file, sorted by name', async () => {
    const { store } = await storeWith({ 'b.txt': 'zażółć', 'a.txt': 'a' });

    expect(store.list()).toEqual([
      { name: 'a.txt', size: 1 },
      { name: 'b.txt', size: 10 },
    ]);
  });

  it('reads the saved text', async () => {
    const { store } = await storeWith({ 'a.txt': 'zażółć' });

    await expect(store.read('a.txt')).resolves.toBe('zażółć');
  });

  it('copies and renames a file', async () => {
    const { store } = await storeWith({ 'a.txt': 'one' });

    await store.copy('a.txt', 'b.txt');
    await store.rename('a.txt', 'c.txt');

    expect(store.list().map((file) => file.name)).toEqual(['b.txt', 'c.txt']);
    await expect(store.read('b.txt')).resolves.toBe('one');
    await expect(store.read('c.txt')).resolves.toBe('one');
  });

  it('removes one file', async () => {
    const { store } = await storeWith({ 'a.txt': 'one', 'b.txt': 'two' });

    await store.remove('a.txt');

    expect(store.list().map((file) => file.name)).toEqual(['b.txt']);
  });

  // A name such as `../a.txt` would change a file outside the folder of the store.
  it.each(['', '..', '../a.txt', 'a/b', 'a\\b'])(
    'rejects the name %j before it calls the API',
    async (name) => {
      const store = createFileStore(untouchableApi());

      await expect(store.create(name)).rejects.toThrow(InputError);
      await expect(store.read(name)).rejects.toThrow(InputError);
      await expect(store.save(name, 'text')).rejects.toThrow(InputError);
      await expect(store.copy(name, 'b.txt')).rejects.toThrow(InputError);
      await expect(store.copy('a.txt', name)).rejects.toThrow(InputError);
      await expect(store.rename(name, 'b.txt')).rejects.toThrow(InputError);
      await expect(store.rename('a.txt', name)).rejects.toThrow(InputError);
      await expect(store.remove(name)).rejects.toThrow(InputError);
    }
  );

  it.each([
    ['create', (store: ReturnType<typeof createFileStore>) => store.create('b.txt')],
    ['copy', (store: ReturnType<typeof createFileStore>) => store.copy('a.txt', 'b.txt')],
    ['rename', (store: ReturnType<typeof createFileStore>) => store.rename('a.txt', 'b.txt')],
  ])('does not let %s overwrite a file', async (_, change) => {
    const { store } = await storeWith({ 'a.txt': 'one', 'b.txt': 'two' });

    await expect(change(store)).rejects.toThrow('"b.txt" exists');

    await expect(store.read('a.txt')).resolves.toBe('one');
    await expect(store.read('b.txt')).resolves.toBe('two');
  });

  // On upstream iOS and macOS, `File.create` removes a folder that has the name, with its files.
  it.each([
    ['create', (store: ReturnType<typeof createFileStore>) => store.create('b.txt')],
    ['copy', (store: ReturnType<typeof createFileStore>) => store.copy('a.txt', 'b.txt')],
    ['rename', (store: ReturnType<typeof createFileStore>) => store.rename('a.txt', 'b.txt')],
  ])('does not let %s take the name of a folder', async (_, change) => {
    const { api, store, files } = await storeWith({ 'a.txt': 'one' });
    new api.Directory(folder, 'b.txt').create();

    await expect(change(store)).rejects.toThrow('A file or folder with the name "b.txt" exists.');

    expect([...files.keys()]).toEqual([`${folder}a.txt`]);
  });

  it('does not write a file that was removed, and says that it is gone', async () => {
    const { api, store, files } = await storeWith({ 'a.txt': 'one' });
    new api.File(folder, 'a.txt').delete();

    await expect(store.save('a.txt', 'two')).rejects.toThrow(
      new InputError('The file "a.txt" is gone. It was not saved.')
    );

    expect([...files.keys()]).toEqual([]);
  });

  // A file can disappear between the list call and the size read.
  it('lists a file that has no size', async () => {
    const { api } = await storeWith({ 'a.txt': 'one' });
    class StaleDirectory extends api.Directory {
      list() {
        return [...super.list(), { name: 'gone.txt' }];
      }
    }

    expect(createFileStore({ ...api, Directory: StaleDirectory }).list()).toEqual([
      { name: 'a.txt', size: 3 },
      { name: 'gone.txt', size: null },
    ]);
  });

  it('rejects the read of a missing file', async () => {
    const { store } = await storeWith({ 'a.txt': 'one' });

    await expect(store.read('b.txt')).rejects.toThrow('no file');
  });

  it('removes only its own folder', async () => {
    const { api, store, files, folders } = await storeWith({ 'a.txt': 'one' });
    new api.Directory('file:///cache/other').create();
    new api.File('file:///cache/other', 'b.txt').create();

    await store.removeAll();

    expect([...folders]).toEqual(['file:///cache/other/']);
    expect([...files.keys()]).toEqual(['file:///cache/other/b.txt']);
    expect(store.list()).toEqual([]);
  });

  // "Delete all" is there before the first file.
  it('removes nothing when the folder does not exist', async () => {
    const { store } = newStore();

    await expect(store.removeAll()).resolves.toBeUndefined();
  });
});
