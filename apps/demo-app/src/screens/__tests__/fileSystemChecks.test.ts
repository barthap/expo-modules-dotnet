import { describe, expect, it } from 'vitest';

import { fileSystemChecks } from '../fileSystemChecks';

// An in-memory FileSystemApi. A folder URI ends with a slash, as in the real packages.
function fakeFileSystem(
  failures: { write?: Error; deleteFolder?: Error; folderNeverExists?: boolean } = {}
) {
  const files = new Map<string, Uint8Array>();
  const folders = new Set<string>();

  const join = (uris: string[]) => uris.map((uri) => uri.replace(/\/$/, '')).join('/');
  const nameOf = (uri: string) => uri.replace(/\/$/, '').split('/').pop() as string;

  class File {
    uri: string;
    constructor(...uris: string[]) {
      this.uri = join(uris);
    }
    get name() {
      return nameOf(this.uri);
    }
    get exists() {
      return files.has(this.uri);
    }
    create() {
      files.set(this.uri, new Uint8Array());
    }
    // Asynchronous, so a check that does not await it reads the old content.
    async write(content: string | Uint8Array) {
      if (failures.write) {
        throw failures.write;
      }
      await Promise.resolve();
      files.set(
        this.uri,
        typeof content === 'string' ? new TextEncoder().encode(content) : content.slice()
      );
    }
    async text() {
      return new TextDecoder().decode(await this.bytes());
    }
    async bytes() {
      const content = files.get(this.uri);
      if (!content) {
        throw new Error(`no file ${this.uri}`);
      }
      return content.slice();
    }
    async copy(destination: File) {
      const content = await this.bytes();
      files.set(destination.uri, content);
    }
    async move(destination: File) {
      await this.copy(destination);
      files.delete(this.uri);
      this.uri = destination.uri;
    }
    delete() {
      if (!files.delete(this.uri)) {
        throw new Error(`no file ${this.uri}`);
      }
    }
  }

  class Directory {
    uri: string;
    constructor(...uris: string[]) {
      this.uri = `${join(uris)}/`;
    }
    get name() {
      return nameOf(this.uri);
    }
    get exists() {
      return !failures.folderNeverExists && folders.has(this.uri);
    }
    create() {
      if (folders.has(this.uri)) {
        throw new Error(`folder exists ${this.uri}`);
      }
      folders.add(this.uri);
    }
    // Newest first, so a check must sort the names itself.
    list() {
      return [...files.keys()]
        .filter((uri) => uri.startsWith(this.uri))
        .reverse()
        .map((uri) => ({ name: nameOf(uri) }));
    }
    delete() {
      if (failures.deleteFolder) {
        throw failures.deleteFolder;
      }
      if (!folders.delete(this.uri)) {
        throw new Error(`no folder ${this.uri}`);
      }
      [...files.keys()].filter((uri) => uri.startsWith(this.uri)).forEach((uri) => files.delete(uri));
    }
  }

  const api = { File, Directory, Paths: { cache: { uri: 'file:///cache/' } } };
  return { api, files, folders };
}

function textCheck(api: ReturnType<typeof fakeFileSystem>['api']) {
  return fileSystemChecks(api).find((check) => check.id === 'text')!;
}

describe('fileSystemChecks', () => {
  it('passes every check and leaves nothing in the cache folder', async () => {
    const { api, files, folders } = fakeFileSystem();
    const checks = fileSystemChecks(api);

    expect(checks.map((check) => check.id)).toEqual([
      'text',
      'bytes',
      'copy',
      'move',
      'list',
      'delete',
    ]);
    for (const check of checks) {
      await check.run();
    }
    expect([...files.keys()]).toEqual([]);
    expect([...folders]).toEqual([]);
  });

  it('removes the folder when a write fails', async () => {
    const { api, folders } = fakeFileSystem({ write: new Error('disk full') });

    await expect(textCheck(api).run()).rejects.toThrow('disk full');
    expect([...folders]).toEqual([]);
  });

  it('reports the write error when the cleanup also fails', async () => {
    const { api } = fakeFileSystem({
      write: new Error('disk full'),
      deleteFolder: new Error('folder busy'),
    });

    await expect(textCheck(api).run()).rejects.toThrow('disk full');
  });

  // Without this, a broken delete() would leave folders behind and still pass.
  it('fails a check when only the cleanup fails', async () => {
    const { api } = fakeFileSystem({ deleteFolder: new Error('folder busy') });

    await expect(textCheck(api).run()).rejects.toThrow('folder busy');
  });

  // The cleanup trusts exists, so a package that always says false would leave every folder.
  it('fails the delete check when a folder never exists', async () => {
    const { api } = fakeFileSystem({ folderNeverExists: true });
    const check = fileSystemChecks(api).find((candidate) => candidate.id === 'delete')!;

    await expect(check.run()).rejects.toThrow('expected true, got false');
  });
});
