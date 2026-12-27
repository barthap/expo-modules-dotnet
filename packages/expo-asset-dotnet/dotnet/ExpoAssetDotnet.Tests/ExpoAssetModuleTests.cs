using Expo.ModulesCore;
using Expo.ModulesCore.Generated;
using Expo.ModulesCore.Testing;
using Xunit;

namespace ExpoAssetDotnet.Tests;

public sealed class ExpoAssetModuleTests
{
  [Fact]
  public void GeneratedProviderRegistersOnlyDownloadAsync()
  {
    using var host = ExpoModuleTestHost.Create(
        ExpoModulesProvider_ExpoAssetDotnet.Register
    );

    var names = host.Runtime.Execute(_ =>
    {
      using var value = host.Evaluate(
          "Object.getOwnPropertyNames(globalThis._expoDotnet.modules.ExpoAsset).sort().join(',')",
          "expo-asset-members.js"
      );
      return value.AsString();
    });

    Assert.Equal("downloadAsync", names);
  }

  [Fact]
  public async Task DownloadAsync_FileUrlRoundTripsBeforeCacheAccess()
  {
    using var host = ExpoModuleTestHost.Create(
        ExpoModulesProvider_ExpoAssetDotnet.Register
    );
    const string url = "FILE:///tmp/My%20Asset.png";

    var value = await host.EvaluatePromiseAsync(
        $"globalThis._expoDotnet.modules.ExpoAsset.downloadAsync('{url}', null, 'png')",
        TestContext.Current.CancellationToken
    );
    var result = host.Runtime.Execute(_ =>
    {
      using (value)
      {
        return value.AsString();
      }
    });

    Assert.Equal(url, result);
  }

  [Theory]
  [InlineData(
      "globalThis._expoDotnet.modules.ExpoAsset.downloadAsync('https://example.com/a', null, 'p.g')",
      "Asset type must match ^[A-Za-z0-9]{1,16}$."
  )]
  [InlineData(
      "globalThis._expoDotnet.modules.ExpoAsset.downloadAsync('https://example.com/a', 'bad', 'png')",
      "Asset md5Hash must be null or 32 hexadecimal characters."
  )]
  public async Task DownloadAsync_InvalidRequestRejectsPromise(
      string expression,
      string expectedMessage)
  {
    using var host = ExpoModuleTestHost.Create(
        ExpoModulesProvider_ExpoAssetDotnet.Register
    );

    var exception = await Assert.ThrowsAsync<JavaScriptPromiseRejectedException>(
        () => host.EvaluatePromiseAsync(
            expression,
            TestContext.Current.CancellationToken
        )
    );

    Assert.Equal("Error", exception.JavaScriptName);
    Assert.Equal(expectedMessage, exception.Message);
    Assert.False(string.IsNullOrWhiteSpace(exception.JavaScriptStack));
  }

  [Fact]
  public async Task DownloadAsync_HttpUrlSavesTheBodyInTheHostCacheDirectory()
  {
    using var cache = new TemporaryDirectory();
    using var persistentFiles = new TemporaryDirectory();
    using var server = new LoopbackHttpServer("fresh");
    using var host = ExpoModuleTestHost.Create(
        new AppDirectories(cache.Path, persistentFiles.Path),
        ExpoModulesProvider_ExpoAssetDotnet.Register
    );

    var value = await host.EvaluatePromiseAsync(
        $"globalThis._expoDotnet.modules.ExpoAsset.downloadAsync('{server.Url}', null, 'png')",
        TestContext.Current.CancellationToken
    );
    var result = host.Runtime.Execute(_ =>
    {
      using (value)
      {
        return value.AsString();
      }
    });

    var file = Assert.Single(Directory.GetFiles(Path.Combine(cache.Path, "ExponentAsset")));
    Assert.Equal(new Uri(file).AbsoluteUri, result);
    Assert.Equal("fresh", File.ReadAllText(file));
  }

  [Fact]
  public async Task ContextTeardownCancelsADownloadInProgress()
  {
    using var cache = new TemporaryDirectory();
    using var server = new LoopbackHttpServer(body: null);
    DotnetRuntimeContext? context = null;
    using var host = ExpoModuleTestHost.Create(
        new AppDirectories(cache.Path),
        (created, modules) =>
        {
          context = created;
          ExpoModulesProvider_ExpoAssetDotnet.Register(created, modules);
        }
    );

    var download = host.EvaluatePromiseAsync(
        $"globalThis._expoDotnet.modules.ExpoAsset.downloadAsync('{server.Url}', null, 'png')",
        TestContext.Current.CancellationToken
    );
    await Task.WhenAny(server.RequestReceived, download);
    Assert.False(download.IsCompleted);
    host.Runtime.Execute(_ =>
    {
      context!.Dispose();
      return true;
    });

    // The server never answers, so only the teardown can end the download. A download error would
    // mean that the HTTP client stopped the request and the module token did not.
    var exception = await Assert.ThrowsAsync<JavaScriptPromiseRejectedException>(() => download);
    Assert.DoesNotContain("Unable to download asset", exception.Message, StringComparison.Ordinal);
    Assert.Empty(Directory.GetFiles(Path.Combine(cache.Path, "ExponentAsset")));
  }
}
