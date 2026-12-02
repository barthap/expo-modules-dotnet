namespace Expo.JSI;

/// <summary>
/// A JavaScript exception that reached managed code: JavaScript code threw during a managed call
/// into the runtime, or a promise that managed code awaited rejected.
/// </summary>
/// <remarks>
/// <see cref="Exception.Message"/> is the message of a thrown object, or the string form of a thrown
/// primitive, without a native prefix and without the stack. For a synchronous throw, <see cref="Code"/> and
/// <see cref="JavaScriptStack"/> are <see langword="null"/>: the native bridge carries only the
/// message. For a rejection that <see cref="JavaScriptRuntime.AwaitAsync{T}"/> reads, they are the
/// string <c>code</c> and <c>stack</c> properties of the reason, when it has them.
/// </remarks>
public sealed class JavaScriptException : Exception
{
  public JavaScriptException(string message, string? code = null, string? javaScriptStack = null)
      : base(message)
  {
    Code = code;
    JavaScriptStack = javaScriptStack;
  }

  /// <summary>The string <c>code</c> property of the rejection reason, or <see langword="null"/>.</summary>
  public string? Code { get; }

  /// <summary>The string <c>stack</c> property of the rejection reason, or <see langword="null"/>.</summary>
  public string? JavaScriptStack { get; }
}
