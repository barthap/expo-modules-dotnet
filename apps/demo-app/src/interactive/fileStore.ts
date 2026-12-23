// No `react-native` import here: the unit tests load this file.
import type { InteractiveFileSystemApi } from '../screens/fileSystemChecks';
import { checkFileName, InputError } from './input';

export const folderName = 'demo-app-files';

export type FileEntry = { name: string; size: number | null };

// The files of one folder in the app cache. Each name is checked before the first call.
export function createFileStore({ Directory, File, Paths }: InteractiveFileSystemApi) {
  const folder = () => new Directory(Paths.cache.uri, folderName);

  function fileAt(name: string) {
    checkFileName(name);
    return new File(folder().uri, name);
  }

  // The target of a change. An existing file stays as it is.
  function newFileAt(name: string) {
    const file = fileAt(name);
    if (file.exists) {
      throw new InputError(`A file with the name "${name}" exists.`);
    }
    return file;
  }

  return {
    list(): FileEntry[] {
      const directory = folder();
      if (!directory.exists) {
        return [];
      }
      return directory
        .list()
        .map(({ name }) => ({ name, size: new File(directory.uri, name).size }))
        .sort((a, b) => a.name.localeCompare(b.name));
    },
    async create(name: string) {
      const file = newFileAt(name);
      const directory = folder();
      if (!directory.exists) {
        directory.create();
      }
      file.create();
    },
    async read(name: string) {
      return fileAt(name).text();
    },
    async save(name: string, text: string) {
      await fileAt(name).write(text);
    },
    async copy(name: string, newName: string) {
      checkFileName(name);
      const target = newFileAt(newName);
      await fileAt(name).copy(target);
    },
    async rename(name: string, newName: string) {
      checkFileName(name);
      // `rename` takes the new name, not a file. This call checks that name.
      newFileAt(newName);
      fileAt(name).rename(newName);
    },
    async remove(name: string) {
      fileAt(name).delete();
    },
    async removeAll() {
      const directory = folder();
      if (directory.exists) {
        directory.delete();
      }
    },
  };
}
