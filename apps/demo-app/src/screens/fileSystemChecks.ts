import { expectEqual } from '../checks/expect';
import type { Check } from '../checks/gallery';

export type FileLike<F> = {
  readonly uri: string;
  readonly exists: boolean;
  create(): void;
  write(content: string | Uint8Array): void | Promise<void>;
  text(): Promise<string>;
  bytes(): Promise<Uint8Array>;
  copy(destination: F): void | Promise<void>;
  move(destination: F): void | Promise<void>;
  delete(): void;
};

export type DirectoryLike = {
  readonly uri: string;
  readonly exists: boolean;
  create(): void;
  list(): { readonly name: string }[];
  delete(): void;
};

export type FileSystemApi<F extends FileLike<F>> = {
  File: new (...uris: string[]) => F;
  Directory: new (...uris: string[]) => DirectoryLike;
  Paths: { readonly cache: { readonly uri: string } };
};

// What the interactive screen calls, in the smallest form that both packages have.
export interface InteractiveFile extends FileLike<InteractiveFile> {
  readonly name: string;
  // Upstream gives null for a file that disappeared, although its type says `number`.
  readonly size: number | null;
  rename(newName: string): void;
  // Both packages also accept a folder here, so the parameter must cover files and folders.
  copy(destination: { readonly uri: string }): void | Promise<void>;
  move(destination: { readonly uri: string }): void | Promise<void>;
}

export type InteractiveFileSystemApi = FileSystemApi<InteractiveFile>;

const text = 'Zażółć gęślą jaźń';

// Keeps folder names different when two checks start in the same millisecond.
let folderCount = 0;

export function fileSystemChecks<F extends FileLike<F>>(api: FileSystemApi<F>): Check[] {
  const { File, Directory, Paths } = api;
  // A moved object may change its own URI, so a new one reads the disk again.
  const fileExists = (uri: string) => new File(uri).exists;

  async function inNewFolder(body: (folder: DirectoryLike) => Promise<void>) {
    folderCount += 1;
    const folder = new Directory(Paths.cache.uri, `demo-app-${Date.now()}-${folderCount}`);
    folder.create();
    const uri = folder.uri;
    let failed = true;
    try {
      await body(folder);
      failed = false;
    } finally {
      try {
        const left = new Directory(uri);
        if (left.exists) {
          left.delete();
        }
      } catch (error) {
        // The error of the check says more than the error of the cleanup.
        if (!failed) {
          throw error;
        }
      }
    }
  }

  async function newTextFile(folder: DirectoryLike, name: string): Promise<F> {
    const file = new File(folder.uri, name);
    file.create();
    await file.write(text);
    return file;
  }

  return [
    {
      id: 'text',
      title: 'text() reads the written text',
      run: () =>
        inNewFolder(async (folder) => {
          const file = await newTextFile(folder, 'a.txt');
          expectEqual(await file.text(), text);
        }),
    },
    {
      id: 'bytes',
      title: 'bytes() reads the written bytes',
      run: () =>
        inNewFolder(async (folder) => {
          const file = new File(folder.uri, 'a.bin');
          file.create();
          await file.write(new Uint8Array([0, 1, 254, 255]));
          expectEqual(await file.bytes(), new Uint8Array([0, 1, 254, 255]));
        }),
    },
    {
      id: 'copy',
      title: 'copy() keeps the source',
      run: () =>
        inNewFolder(async (folder) => {
          const source = await newTextFile(folder, 'a.txt');
          const sourceUri = source.uri;
          const destination = new File(folder.uri, 'b.txt');
          const destinationUri = destination.uri;
          await source.copy(destination);
          expectEqual(fileExists(sourceUri), true);
          expectEqual(fileExists(destinationUri), true);
          expectEqual(await new File(destinationUri).text(), text);
        }),
    },
    {
      id: 'move',
      title: 'move() removes the source',
      run: () =>
        inNewFolder(async (folder) => {
          const source = await newTextFile(folder, 'a.txt');
          const sourceUri = source.uri;
          const destination = new File(folder.uri, 'b.txt');
          const destinationUri = destination.uri;
          await source.move(destination);
          expectEqual(fileExists(sourceUri), false);
          expectEqual(await new File(destinationUri).text(), text);
        }),
    },
    {
      id: 'list',
      title: 'list() returns the files of a folder',
      run: () =>
        inNewFolder(async (folder) => {
          await newTextFile(folder, 'a.txt');
          await newTextFile(folder, 'b.txt');
          const names = folder.list().map((entry) => entry.name);
          expectEqual(names.sort(), ['a.txt', 'b.txt']);
        }),
    },
    {
      id: 'delete',
      title: 'delete() removes a file and a folder',
      run: () =>
        inNewFolder(async (folder) => {
          const file = await newTextFile(folder, 'a.txt');
          const fileUri = file.uri;
          const folderUri = folder.uri;
          // Without these, an exists that is always false would pass.
          expectEqual(fileExists(fileUri), true);
          file.delete();
          expectEqual(fileExists(fileUri), false);
          expectEqual(new Directory(folderUri).exists, true);
          folder.delete();
          expectEqual(new Directory(folderUri).exists, false);
        }),
    },
  ];
}
