import type { Check, Section } from '../checks/gallery';

// One implementation of an API. The checks and the interactive screen use the same one.
// Each platform has its own file with a list of these.
// @ref docs/specs/demo-app.md "Demo Sections Name Their Source"
export type ApiSource<A> = {
  id: 'upstream' | 'dotnet';
  title: string;
  source: Section['source'];
  api: A;
  checks: Check[];
};

export type AssetApi = {
  /** Resolves to the local file URI. */
  download(uri: string, type: string): Promise<string>;
};

export type ConstantsApi = {
  /** The app config is parsed, under `expoConfig` or `manifest`. */
  read(): Record<string, unknown>;
};

export function sectionsOf(screenId: string, sources: ApiSource<unknown>[]): Section[] {
  return sources.map(({ id, title, source, checks }) => ({
    id: `${screenId}-${id}`,
    title,
    source,
    checks,
  }));
}
