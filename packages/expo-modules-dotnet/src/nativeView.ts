import { createElement, forwardRef, type ComponentType, type Ref } from 'react';
import * as NativeComponentRegistry from 'react-native/Libraries/NativeComponent/NativeComponentRegistry';

/** The description of one native view that the managed host puts on its module object. */
export type DotnetViewDescription = {
  /** The name that the native renderer registered the component under. */
  componentName: string;
  viewName: string;
  validAttributes: Record<string, true>;
  directEventTypes: Record<string, { registrationName: string }>;
  /** The [JS] methods. Each one finds its view through `this.__nativeTag`. */
  members: Record<string, (...args: unknown[]) => Promise<unknown>>;
};

// React Native allows one registration for each component name, and Fast Refresh can run a module
// again.
const components = new Map<string, ComponentType<never>>();

/** Creates the React component of a native view, or returns the one that already exists. */
export function createNativeViewComponent<Props>(view: DotnetViewDescription): ComponentType<Props> {
  const existing = components.get(view.componentName);
  if (existing !== undefined) {
    return existing as unknown as ComponentType<Props>;
  }

  const HostComponent = NativeComponentRegistry.get<Record<string, unknown>>(
    view.componentName,
    () => ({
      uiViewClassName: view.componentName,
      validAttributes: view.validAttributes,
      directEventTypes: view.directEventTypes,
    })
  );

  const component = forwardRef<object, Record<string, unknown>>((props, ref) =>
    createElement(HostComponent, { ...props, ref: attachMembers(ref, view.members) })
  );
  component.displayName = view.viewName;
  components.set(view.componentName, component as unknown as ComponentType<never>);
  return component as unknown as ComponentType<Props>;
}

const instancesWithMembers = new WeakSet<object>();
const attachedRefs = new WeakMap<object, Ref<object>>();

// React detaches and attaches a ref whose identity changes, so one ref gives one wrapper.
function attachMembers(
  ref: Ref<object>,
  members: DotnetViewDescription['members']
): Ref<object> | undefined {
  if (ref === null || ref === undefined || Object.keys(members).length === 0) {
    return ref ?? undefined;
  }
  const attached = attachedRefs.get(ref);
  if (attached !== undefined) {
    return attached;
  }

  const wrapper = (instance: object | null) => {
    if (instance !== null && !instancesWithMembers.has(instance)) {
      instancesWithMembers.add(instance);
      // The members go between the instance and its prototype, so measure and focus still work.
      const prototype: object = Object.create(Object.getPrototypeOf(instance));
      Object.defineProperties(prototype, Object.getOwnPropertyDescriptors(members));
      Object.setPrototypeOf(instance, prototype);
    }
    if (typeof ref === 'function') {
      return ref(instance);
    }
    ref.current = instance;
  };
  attachedRefs.set(ref, wrapper);
  return wrapper;
}
