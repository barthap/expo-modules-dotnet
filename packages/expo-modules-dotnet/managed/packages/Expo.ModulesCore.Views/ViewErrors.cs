using Expo.JSI;

namespace Expo.ModulesCore.Views;

// Reports a failure in view code that has no caller to throw to. It goes to console.error, so the
// developer sees it in the terminal and in LogBox.
internal static class ViewErrors
{
  public static void Report(DotnetRuntimeContext? context, string message, Exception exception)
  {
    var text = $"[expo-modules-dotnet] {message}: {exception}";
    try
    {
      Console.Error.WriteLine(text);
      if (context is not null)
      {
        _ = context.Runtime.ScheduleAsync(runtime => LogToConsole(runtime, text));
      }
    }
    catch
    {
      // Reporting must not replace the original failure, and the runtime can end at any time.
    }
  }

  private static void LogToConsole(JavaScriptRuntime runtime, string text)
  {
    using var global = runtime.Global();
    using var consoleValue = global.GetProperty("console");
    using var console = consoleValue.AsObject();
    using var errorValue = console.GetProperty("error");
    using var error = errorValue.AsFunction();
    using var message = runtime.CreateString(text);
    using var ignored = error.CallWithThis(console, message);
  }
}
