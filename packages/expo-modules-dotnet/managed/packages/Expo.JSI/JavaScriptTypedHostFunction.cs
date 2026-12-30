namespace Expo.JSI;

/// <summary>
/// Callback of a host function that can take plain arguments and return a plain result.
/// </summary>
/// <param name="runtime">Runtime that owns the callback invocation.</param>
/// <param name="thisValue">
/// Scoped reference to the JavaScript <c>this</c> value. It is valid only during the callback.
/// </param>
/// <param name="arguments">
/// Call-scoped argument list. It holds at most the arguments that the signature declares, but
/// <see cref="JavaScriptArguments.Count" /> is the number that JavaScript passed.
/// </param>
/// <param name="context">Managed callback state supplied when the host function was created.</param>
public delegate JavaScriptResult JavaScriptTypedHostFunction(
    JavaScriptRuntime runtime,
    JavaScriptValueRef thisValue,
    JavaScriptArguments arguments,
    object context);
