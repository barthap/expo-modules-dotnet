namespace Expo.JSI.Internal;

// @ref docs/specs/managed-jsi-wrappers.md "Low-Level ArrayBuffer Wrappers"
// While a byte callback of a JavaScript-backed ArrayBuffer runs, JavaScript on the same runtime could
// detach or resize the buffer, and the span would point at freed memory: the native detach and
// length check runs only when the bytes are fetched, and an engine can report the detach check as
// unsupported. So every Expo.JSI operation that can run JavaScript checks this guard first. The
// borrows are a thread-static stack matched by API table and runtime handle, as JavaScriptHandleScope
// matches them: a JsiContext is copied into every wrapper and FromNative makes a new one, and
// JavaScript runs only on the thread that holds runtime access.
internal static class JavaScriptBorrowGuard
{
  internal const string Message = "JavaScript cannot run while ArrayBuffer bytes are borrowed.";

  [ThreadStatic]
  private static JsiContext[]? borrowed;

  [ThreadStatic]
  private static int depth;

  public static void Enter(JsiContext context)
  {
    var stack = borrowed ??= new JsiContext[4];
    if (depth == stack.Length)
    {
      Array.Resize(ref stack, depth * 2);
      borrowed = stack;
    }
    stack[depth++] = context;
  }

  public static void Exit()
  {
    depth--;
    borrowed![depth] = default;
  }

  public static void ThrowIfBorrowed(JsiContext context)
  {
    if (depth == 0)
    {
      return;
    }
    var stack = borrowed!;
    for (var index = 0; index < depth; index++)
    {
      if (stack[index].IsSameRuntime(context))
      {
        throw new InvalidOperationException(Message);
      }
    }
  }
}
