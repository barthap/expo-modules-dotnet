namespace Expo.ModulesCore.Generator;

// One native view. Shape holds the members that views share with shared objects: [JS] methods,
// events, and the collected codecs. Every method in Shape is asynchronous, because the method runs
// on the UI thread.
internal sealed record ExpoViewModel(
    ExpoSharedObjectModel Shape,
    string PropsTypeName,
    bool TakesRuntimeContext,
    EquatableArray<ExpoPropertyModel> Props);
