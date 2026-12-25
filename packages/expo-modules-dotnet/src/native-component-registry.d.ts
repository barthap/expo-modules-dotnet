declare module 'react-native/Libraries/NativeComponent/NativeComponentRegistry' {
  import type { ComponentType } from 'react';

  export function get<Props>(
    name: string,
    viewConfigProvider: () => {
      uiViewClassName: string;
      validAttributes?: Record<string, unknown>;
      directEventTypes?: Record<string, { registrationName: string }>;
    }
  ): ComponentType<Props>;
}
