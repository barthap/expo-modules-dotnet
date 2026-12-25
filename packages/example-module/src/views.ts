import type { ComponentType, ReactNode, Ref } from 'react';
import type { ViewProps } from 'react-native';

import { requireDotnetNativeView } from 'expo-modules-dotnet';

// Import this file only on Windows. The other platforms have no native views.

export type ExampleCardRef = {
  /** Turns the gradient and resolves to its new angle in degrees. */
  spinAsync(degrees: number): Promise<number>;
};

export type ExampleCardProps = ViewProps & {
  shape?: 'Rounded' | 'Square';
  radius?: number;
  gradient?: { color: string; position: number }[];
  onPropsUpdate?(event: { nativeEvent: { changed: string[]; initial: boolean } }): void;
  children?: ReactNode;
  ref?: Ref<ExampleCardRef>;
};

export type ExampleSliderRef = {
  getValue(): Promise<number>;
  reset(): Promise<void>;
};

export type ExampleSliderProps = ViewProps & {
  header?: string | null;
  value?: number;
  maximum?: number;
  enabled?: boolean;
  onValueChange?(event: { nativeEvent: { payload: number } }): void;
  ref?: Ref<ExampleSliderRef>;
};

/** A gradient card that composition visuals draw. */
export const ExampleCardView: ComponentType<ExampleCardProps> = requireDotnetNativeView(
  'ExampleModule',
  'ExampleCardView'
);

/** A WinUI slider that gives itself its height. */
export const ExampleSliderView: ComponentType<ExampleSliderProps> = requireDotnetNativeView(
  'ExampleModule',
  'ExampleSliderView'
);
