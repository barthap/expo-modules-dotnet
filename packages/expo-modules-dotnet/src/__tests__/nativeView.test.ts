import type { ReactElement, Ref } from 'react';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import type { DotnetViewDescription } from '../nativeView';

const registry = vi.hoisted(() => ({ get: vi.fn((name: string, _config: () => unknown) => name) }));

vi.mock('react-native/Libraries/NativeComponent/NativeComponentRegistry', () => registry);
vi.mock('react-native', () => ({
  TurboModuleRegistry: { get: () => ({ installModules: () => true }) },
}));

function view(viewName: string): DotnetViewDescription {
  return {
    componentName: `ExpoDotnet_Test_${viewName}`,
    viewName,
    validAttributes: { title: true },
    directEventTypes: { topTap: { registrationName: 'onTap' } },
    members: {
      async read(this: { __nativeTag: number }) {
        return this.__nativeTag;
      },
    },
  };
}

// Renders the forwardRef component by hand and returns the ref that the host element gets.
function hostRef(component: unknown, ref: Ref<object>): (instance: object | null) => void {
  const { render } = component as {
    render(props: object, ref: Ref<object>): ReactElement<{ ref: (instance: object | null) => void }>;
  };
  return render({}, ref).props.ref;
}

describe('requireDotnetNativeView', () => {
  beforeEach(() => {
    vi.resetModules();
    registry.get.mockClear();
    globalThis._expoDotnet = {
      modules: { Test: { __expoDotnetViews: [view('First'), view('Second')] }, Plain: {} },
    };
  });

  it('returns the named view, or the first one, and registers each view once', async () => {
    const { requireDotnetNativeView } = await import('../index');

    const first = requireDotnetNativeView('Test');
    expect(requireDotnetNativeView('Test', 'First')).toBe(first);
    expect(requireDotnetNativeView('Test', 'Second')).not.toBe(first);
    expect(registry.get).toHaveBeenCalledTimes(2);
    expect(registry.get.mock.calls[0]?.[1]()).toEqual({
      uiViewClassName: 'ExpoDotnet_Test_First',
      validAttributes: { title: true },
      directEventTypes: { topTap: { registrationName: 'onTap' } },
    });
  });

  it('names the module and the view when there is none', async () => {
    const { requireDotnetNativeView } = await import('../index');

    expect(() => requireDotnetNativeView('Test', 'Third')).toThrow(/'Test'.*'Third'/);
    expect(() => requireDotnetNativeView('Plain')).toThrow(/'Plain' has no native view/);
  });

  it('adds the methods to the ref instance and keeps its own methods', async () => {
    const { requireDotnetNativeView } = await import('../index');
    class HostInstance {
      __nativeTag = 7;
      measure() {
        return 'measured';
      }
    }
    type Instance = HostInstance & { read(): Promise<number> };
    const ref: { current: object | null } = { current: null };
    const component = requireDotnetNativeView('Test');
    const attach = hostRef(component, ref);

    attach(new HostInstance());
    const instance = ref.current as Instance;
    await expect(instance.read()).resolves.toBe(7);
    expect(instance.measure()).toBe('measured');
    expect(instance).toBeInstanceOf(HostInstance);
    expect('read' in HostInstance.prototype).toBe(false);

    expect(hostRef(component, ref)).toBe(attach);
    attach(null);
    expect(ref.current).toBeNull();
  });
});
