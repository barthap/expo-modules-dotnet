import {
  DotnetModule,
  DotnetSharedObject,
  requireDotnetModule,
  type EventSubscription,
} from 'expo-modules-dotnet';

export type { EventSubscription } from 'expo-modules-dotnet';

const nativeModule = requireDotnetModule<ExampleModule>('ExampleModule');

export type ExampleUser = {
  age: number;
  name: string;
};

export type ExampleUserSummary = ExampleUser & {
  summary: string;
};

type ExampleModuleEvents = {
  status(payload: string): void;
};

type ExampleCounterEvents = {
  change(value: number): void;
};

/**
 * Shared counter handle: the same instance is visible to C# and JavaScript. Call `release()`
 * when done; using a released counter throws a catchable error.
 */
export declare class ExampleCounter extends DotnetSharedObject<ExampleCounterEvents> {
  constructor(start: number);
  readonly count: number;
  increment(by: number): number;
  incrementAndEmitAsync(by: number): Promise<number>;
}

declare class ExampleModuleType extends DotnetModule<ExampleModuleEvents> {
  ExampleCounter: typeof ExampleCounter;
  add(a: number, b: number): number;
  echoCounter(counter: ExampleCounter): ExampleCounter;
  makeCounter(start: number): ExampleCounter;
  describeUser(user: ExampleUser): ExampleUserSummary;
  divide(dividend: number, divisor: number): number;
  divideAsync(dividend: number, divisor: number): Promise<number>;
  emitStatusAsync(label: string): Promise<void>;
  getMessageAsync(): Promise<string>;
  invertBytes(target: Uint8Array): void;
  joinBytes(first: Uint8Array, second: Uint8Array): ArrayBuffer;
  readonly ready: boolean;
  transformWithCallback(value: string, callback: (value: string) => string): string;
}

export type ExampleModule = ExampleModuleType;

export function add(a: number, b: number): number {
  return nativeModule.add(a, b);
}

export function addStatusListener(listener: (payload: string) => void): EventSubscription {
  return nativeModule.addListener('status', listener);
}

export function describeUser(user: ExampleUser): ExampleUserSummary {
  return nativeModule.describeUser(user);
}

export function emitStatusAsync(label: string): Promise<void> {
  return nativeModule.emitStatusAsync(label);
}

export function getMessageAsync(): Promise<string> {
  return nativeModule.getMessageAsync();
}

export function transformWithCallback(
  value: string,
  callback: (value: string) => string
): string {
  return nativeModule.transformWithCallback(value, callback);
}

export function createCounter(start: number): ExampleCounter {
  return new nativeModule.ExampleCounter(start);
}

export function addCounterChangeListener(
  counter: ExampleCounter,
  listener: (value: number) => void
): EventSubscription {
  return counter.addListener('change', listener);
}

export function makeCounter(start: number): ExampleCounter {
  return nativeModule.makeCounter(start);
}

export function echoCounter(counter: ExampleCounter): ExampleCounter {
  return nativeModule.echoCounter(counter);
}

/** Inverts every byte of `target` in place. */
export function invertBytes(target: Uint8Array): void {
  nativeModule.invertBytes(target);
}

/** Returns a new buffer with the bytes of `first`, then the bytes of `second`. */
export function joinBytes(first: Uint8Array, second: Uint8Array): ArrayBuffer {
  return nativeModule.joinBytes(first, second);
}

/** Throws an error with code `ERR_DIVISION_BY_ZERO` when `divisor` is zero. */
export function divide(dividend: number, divisor: number): number {
  return nativeModule.divide(dividend, divisor);
}

/** Rejects with an error with code `ERR_DIVISION_BY_ZERO` when `divisor` is zero. */
export function divideAsync(dividend: number, divisor: number): Promise<number> {
  return nativeModule.divideAsync(dividend, divisor);
}

/** Reads the `ready` constant. */
export function isReady(): boolean {
  return nativeModule.ready;
}
