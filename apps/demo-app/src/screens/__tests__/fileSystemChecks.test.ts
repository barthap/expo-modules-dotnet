import { describe, expect, it } from 'vitest';

import { fileSystemChecks } from '../fileSystemChecks';
import { fakeFileSystem } from './fakeFileSystem';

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
