# Native Views

## Purpose

A .NET module can own native views. An author writes the view as a C# class, and
JavaScript uses it as a React component. Windows is the only platform with a
view host. The host uses React Native Windows Fabric.

This capability is a proof of concept. The section "Known Limits" lists what a
released version must still decide or add.

## Package Boundary

- `Expo.ModulesCore.Views` is portable. It has the view base class, the props
  difference, the component registry, and the view ABI.
- `Expo.ModulesCore.Windows` has the Windows base classes. It uses the WinUI and
  composition projections.
- `packages/expo-modules-dotnet/windows` registers the components with Fabric.
- `Expo.JSI` and `Expo.ModulesCore` have no dependency on these packages.

## Authoring

```cs
public sealed record CardProps
{
  public double Radius { get; init; } = 16;
}

[ExpoView]
public sealed partial class CardView : ExpoCompositionView<CardProps>
{
  [Event] public partial Func<double, Task> OnSelect { get; }
  [JS] public Task<double> SpinAsync(double degrees) { ... }
  protected override ContainerVisual CreateVisual(Compositor compositor) { ... }
  protected override void DidUpdateProps(ViewPropsDiff<CardProps> diff) { ... }
}

[ExpoViews(typeof(CardView))]
public sealed partial class ExampleModule;
```

```ts
const CardView = requireDotnetNativeView<CardProps>('ExampleModule', 'CardView');
```

## Requirements

### Requirement: Views Are Generated From Typed Declarations

The generator SHALL create the component definition of each `[ExpoView]` class at
build time. A view SHALL be a top-level, sealed, partial, non-generic class that
derives from `ExpoView<TProps>`, and one module SHALL list it in `[ExpoViews]`.
The generator SHALL report `EXPOJSI042` for a declaration that breaks a rule of
this spec. An assembly without views SHALL NOT use `Expo.ModulesCore.Views`.

#### Scenario: A view that no module lists

- **WHEN** an `[ExpoView]` class is not in an `[ExpoViews]` list
- **THEN** the build reports `EXPOJSI042`

### Requirement: View Props Are An Immutable Record

The props type SHALL be a sealed record class. Each public property with a public
`init` or `set` accessor is a prop. Its JavaScript name is the lower camel case
name, or the name in `[JS]`. Its initializer is the default value. The existing
codecs SHALL decode the value.

- A prop that React removes, or sets to `null` or `undefined`, SHALL return to its
  default value.
- A value that does not decode SHALL be reported to the JavaScript console and
  SHALL keep the previous value.
- `DidUpdateProps` SHALL run on the UI thread after the props changed. The first
  difference SHALL report every prop as changed.

A prop SHALL NOT be a delegate, a shared object, or a value with JavaScript or
buffer handles, because Fabric gives a custom component only JSON-like values.

#### Scenario: A removed prop

- **WHEN** React renders the view without a prop that it had before
- **THEN** `DidUpdateProps` gets the default value of that prop

### Requirement: View Events Are Direct Events

An `[Event]` property on a view SHALL be a function prop with the name `on` and
the event name. The payload SHALL be `nativeEvent`. A payload that is not an object
SHALL be in the `payload` field of `nativeEvent`. An event without a payload SHALL
give an empty object. An event that the view emits during its first props update
SHALL reach JavaScript.

### Requirement: View Methods Run On The UI Thread

A `[JS]` method of a view SHALL be a method of the React ref. It SHALL return a
promise and SHALL run on the UI thread. The promise SHALL reject when the view is
not mounted. The standard methods of the ref SHALL stay available.

### Requirement: A Content Island View Can Size Itself

A view with `ISelfSizingView` SHALL send the size of its content to the layout
engine. That size SHALL apply where the style does not set one. Such a view SHALL
NOT have React children.

### Requirement: A View Failure Stays In The View

An exception from authored view code SHALL be reported to the JavaScript console.
It SHALL NOT stop the app, and other views SHALL continue to work.

### Requirement: The View ABI Carries Host-Owned State

`native/include/expo_dotnet_views.h` is the view ABI. Each operation is a
host-owned handle, or an operation that only the host can do with one: the
immutable props that Fabric copies, the view that Fabric mounts, the compositor of
its surface, the content that it shows, and the event emitter. .NET cannot get them
in another way, because React Native Windows gives them only to a registered
component.

The managed host SHALL export the view table as `expo_dotnet_get_view_api_v1` only
when a linked module has views. A host without the export SHALL work without
views. The two sides SHALL compare the size and the version of the table.

Fabric registers components before a runtime starts, so the table SHALL NOT need a
runtime.

### Requirement: Linking Views Is Opt-In

A project in `expo-module.config.json` declares its views with
`"views": ["windows"]`. When a linked project does, the generated Windows host
SHALL target `net10.0-windows10.0.19041.0` and SHALL reference the two view
packages. Otherwise the generated host SHALL NOT change. A platform without a view
host SHALL be rejected.

## Known Limits

- Only Windows has a view host.
- A prop cannot hold a shared object, and a prop value that does not come from the
  JavaScript thread is ignored. An example is a native animation of a custom prop.
- `requireDotnetNativeView` uses its own description of a view. Upstream Expo
  Modules use `expo.__createNativeViewComponent`.
- A view has no `[JS]` properties.
- A method call from the first effect rejects, because the UI thread mounts the view
  later.
- An import of `expo-modules-dotnet` logs the React Native warning about deep imports
  in development, also in an app without views.
