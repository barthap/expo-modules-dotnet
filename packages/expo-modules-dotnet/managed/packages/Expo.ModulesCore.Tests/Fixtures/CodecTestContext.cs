using Expo.JSI;

namespace Expo.ModulesCore.Tests.Fixtures;

/// <summary>
/// A codec that does not use the runtime context ignores it and does not null-check it, so its
/// tests pass <see cref="Unused"/>. The typed array and DataView codecs read the prototype cache of
/// the context when they decode, so their decode tests pass a context from <see cref="Create"/>. A
/// test that checks which context a codec receives also creates a real
/// <see cref="DotnetRuntimeContext"/>.
/// </summary>
internal static class CodecTestContext
{
  public static DotnetRuntimeContext Unused => null!;

  /// <summary>
  /// Creates a real context on <paramref name="runtime"/>. Create it and dispose it with runtime
  /// access, before the fixture is disposed.
  /// </summary>
  public static DotnetRuntimeContext Create(JavaScriptRuntime runtime) => new(runtime);
}
