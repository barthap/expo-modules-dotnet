// An in-memory FileSystemApi. A folder URI ends with a slash, as in the real packages.
export function fakeFileSystem(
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
    // Upstream gives null for a file that does not exist.
    get size() {
      return files.get(this.uri)?.length ?? null;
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
    // Overwrites an existing file, as `copy` does here, so a caller must check the name itself.
    rename(newName: string) {
      const content = files.get(this.uri);
      if (!content) {
        throw new Error(`no file ${this.uri}`);
      }
      files.delete(this.uri);
      this.uri = join([this.uri.slice(0, this.uri.lastIndexOf('/')), newName]);
      files.set(this.uri, content);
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
      [...files.keys()]
        .filter((uri) => uri.startsWith(this.uri))
        .forEach((uri) => files.delete(uri));
    }
  }

  const api = { File, Directory, Paths: { cache: { uri: 'file:///cache/' } } };
  return { api, files, folders };
}
