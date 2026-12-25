using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace Expo.ModulesCore.Windows;

// A React Native Windows app has no XAML application object. The first XAML view starts XAML on the
// UI thread, and the manager keeps it alive for the thread.
internal static class XamlRuntime
{
  [ThreadStatic]
  private static WindowsXamlManager? manager;

  public static void EnsureInitialized()
  {
    manager ??= WindowsXamlManager.InitializeForCurrentThread();
  }
}
