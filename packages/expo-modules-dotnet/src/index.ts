import type { ComponentType } from 'react';

import ExpoModulesDotnetInstaller from './NativeExpoModulesDotnetInstaller';
import { createNativeViewComponent, type DotnetViewDescription } from './nativeView';

declare global {
  // eslint-disable-next-line no-var
  var _expoDotnet:
    | {
        modules?: Record<string, unknown>;
      }
    | undefined;
}

function ensureInstalled(): void {
  if (globalThis._expoDotnet?.modules != null) {
    return;
  }

  if (ExpoModulesDotnetInstaller == null) {
    throw new Error('expo-modules-dotnet native installer is not available.');
  }

  const installed = ExpoModulesDotnetInstaller.installModules();
  if (!installed || globalThis._expoDotnet?.modules == null) {
    const nativeError = ExpoModulesDotnetInstaller.getLastError();
    throw new Error(
      nativeError.length > 0
        ? `expo-modules-dotnet native installer failed: ${nativeError}`
        : 'expo-modules-dotnet native installer did not install _expoDotnet.'
    );
  }
}

export function requireDotnetModule<T>(name: string): T {
  ensureInstalled();

  const module = globalThis._expoDotnet?.modules?.[name];
  if (module == null) {
    throw new Error(`Module '${name}' is not registered. Check that it is autolinked correctly.`);
  }

  return module as T;
}

/**
 * Returns the React component of a native view that a .NET module owns.
 *
 * @param moduleName The name of the module that lists the view in `[ExpoViews]`.
 * @param viewName The view name. Without it, the function returns the first view of the module.
 */
export function requireDotnetNativeView<Props>(
  moduleName: string,
  viewName?: string
): ComponentType<Props> {
  const { __expoDotnetViews: views = [] } = requireDotnetModule<{
    __expoDotnetViews?: DotnetViewDescription[];
  }>(moduleName);
  const view =
    viewName === undefined ? views[0] : views.find((candidate) => candidate.viewName === viewName);
  if (view === undefined) {
    throw new Error(
      `Module '${moduleName}' has no native view${viewName === undefined ? '' : ` '${viewName}'`} ` +
        'on this platform.'
    );
  }
  return createNativeViewComponent<Props>(view);
}

export { DotnetEventEmitter, DotnetModule } from './ts-declarations/DotnetEventEmitter';
export type { EventSubscription, EventsMap } from './ts-declarations/DotnetEventEmitter';
export { DotnetSharedObject } from './ts-declarations/DotnetSharedObject';
