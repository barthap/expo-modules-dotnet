using System.Diagnostics.CodeAnalysis;
using Expo.JSI.Interop;

namespace Expo.JSI.Internal;

/// <summary>
/// Tracks temporary native handles created while scoped JavaScript refs are active.
/// </summary>
/// <remarks>
/// <para>
/// A handle scope is entered for each managed runtime access frame, such as
/// <see cref="JavaScriptRuntime.Execute{T}" />, scheduled runtime work, or a host-function
/// callback. Scoped refs use the current scope as their lifetime marker.
/// </para>
/// <para>
/// The active scope is also the managed bridge's reentrancy marker. If code calls back into
/// <see cref="JavaScriptRuntime.Execute{T}" /> while this scope is active for the same runtime, it
/// already has exclusive access to that runtime and must run inline instead of asking the host
/// scheduler to synchronously re-enter JavaScript. React Native's synchronous scheduler path can
/// block waiting for the same runtime/queue that is currently executing the managed callback.
/// </para>
/// <para>
/// The scope does not own the root handle behind an existing owned wrapper or host-function
/// argument. It only tracks temporary handles produced by traversal operations, such as reading an
/// object property or converting a scoped value ref to a scoped object/array ref. Those temporary
/// handles are released when the scope is disposed.
/// </para>
/// <para>
/// A scope is a view of a frame that its thread reuses for each later scope of the same depth, so a
/// scope allocates nothing after the first use of its depth. The version of the frame changes when a
/// scope ends. So a scope, or a ref that keeps one, knows that it ended, also when a later scope uses
/// its frame.
/// </para>
/// </remarks>
// @ref docs/specs/ownership-and-scoped-refs.md "Scoped Refs Are Temporary"
internal readonly unsafe ref struct JavaScriptHandleScope
{
  // A larger list is not kept for the next scope.
  private const int MaxKeptCapacity = 1024;

  [ThreadStatic]
  private static FrameStack? threadFrames;

  private readonly Frame? frame;
  private readonly long version;

  private JavaScriptHandleScope(Frame frame)
  {
    this.frame = frame;
    version = frame.Version;
  }

  /// <summary>
  /// Enters a new handle scope for the supplied runtime context.
  /// </summary>
  /// <remarks>
  /// Scopes are thread-local and must be disposed in strict stack order. The returned scope should
  /// be used with <c>using</c> around the runtime access frame that creates scoped refs.
  /// </remarks>
  public static JavaScriptHandleScope Enter(JsiContext context) =>
      new((threadFrames ??= new FrameStack()).Push(context));

  /// <summary>
  /// Gets the current handle scope for a runtime context.
  /// </summary>
  /// <remarks>
  /// This is used when creating a ref from an owned wrapper or callback argument. It verifies that
  /// managed code is currently inside a runtime access frame for the same native runtime.
  /// </remarks>
  /// <exception cref="InvalidOperationException">
  /// Thrown when there is no active scope for <paramref name="context" />.
  /// </exception>
  public static JavaScriptHandleScope CurrentFor(JsiContext context) =>
      threadFrames?.Top is { } frame && frame.IsFor(context)
          ? new(frame)
          : throw new InvalidOperationException("Scoped JavaScript refs require active runtime access.");

  /// <summary>
  /// Gets whether this managed call stack already has exclusive access to the supplied runtime.
  /// </summary>
  /// <remarks>
  /// The check intentionally does not ask the native host whether synchronous scheduling is
  /// supported. It only answers whether managed code is already inside a valid runtime access frame
  /// for the same ABI table and runtime handle. That distinction matters for React Native hosts:
  /// external sync entry may be supported, but re-entering it from a host-function callback can
  /// deadlock.
  /// </remarks>
  public static bool IsCurrentFor(JsiContext context) =>
      threadFrames?.Top is { } frame && frame.IsFor(context);

  /// <summary>
  /// Registers a temporary value handle to release when the scope exits.
  /// </summary>
  /// <remarks>
  /// Passing a zero handle is allowed and is treated as a no-op. The returned handle is the same
  /// handle that was passed in, so callers can inline tracking at construction sites.
  /// </remarks>
  public ExpoJsiValueHandle TrackValue(ExpoJsiValueHandle handle)
  {
    ThrowIfEnded();
    if (handle != 0)
    {
      (frame!.Values ??= []).Add(handle);
    }
    return handle;
  }

  /// <summary>Throws when this is a default scope or a scope that ended.</summary>
  public void ThrowIfEnded()
  {
    if (frame is null || frame.Version != version)
    {
      ThrowEnded();
    }
  }

  /// <summary>
  /// Leaves the current handle scope and releases all tracked temporary handles.
  /// </summary>
  /// <remarks>
  /// Handles are released in reverse tracking order. Disposing out of stack order, or twice, is an
  /// error because it would make scoped ref lifetimes ambiguous.
  /// </remarks>
  public void Dispose()
  {
    if (frame is null || frame.Version != version || frame.Stack.Top != frame)
    {
      throw new InvalidOperationException("JavaScript handle scopes must be disposed in stack order.");
    }

    // Before the pop, so no other scope can use the frame while its handles are released.
    if (frame.Values is { Count: > 0 } values)
    {
      ReleaseValues(frame, values);
    }
    frame.Version++;
    frame.Stack.Pop();
  }

  private static void ReleaseValues(Frame frame, List<ExpoJsiValueHandle> values)
  {
    for (var index = values.Count - 1; index >= 0; index--)
    {
      frame.Api->ReleaseValueHandle(frame.RuntimeHandle, values[index]);
    }
    values.Clear();
    if (values.Capacity > MaxKeptCapacity)
    {
      frame.Values = null;
    }
  }

  [DoesNotReturn]
  private static void ThrowEnded() => throw new ObjectDisposedException(nameof(JavaScriptHandleScope));

  // The frames of one thread. The frames after the depth are free.
  private sealed class FrameStack
  {
    private Frame[] frames;
    private int depth;

    public FrameStack()
    {
      frames = new Frame[4];
      AddFrames(0);
    }

    public Frame? Top => depth == 0 ? null : frames[depth - 1];

    public Frame Push(JsiContext context)
    {
      if (depth == frames.Length)
      {
        Array.Resize(ref frames, depth * 2);
        AddFrames(depth);
      }
      var frame = frames[depth++];
      frame.Api = context.Api;
      frame.RuntimeHandle = context.RuntimeHandle;
      return frame;
    }

    public void Pop() => depth--;

    private void AddFrames(int start)
    {
      for (var index = start; index < frames.Length; index++)
      {
        frames[index] = new Frame(this);
      }
    }
  }

  private sealed class Frame(FrameStack stack)
  {
    public readonly FrameStack Stack = stack;
    public ExpoJsiApi* Api;
    public ExpoJsiRuntimeHandle RuntimeHandle;
    // Counts the scopes that used this frame and ended.
    public long Version;
    public List<ExpoJsiValueHandle>? Values;

    public bool IsFor(JsiContext context) => Api == context.Api && RuntimeHandle == context.RuntimeHandle;
  }
}
