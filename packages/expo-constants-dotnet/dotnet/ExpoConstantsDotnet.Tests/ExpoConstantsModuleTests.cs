using Expo.ModulesCore;
using Expo.ModulesCore.Generated;
using Expo.ModulesCore.Testing;
using Xunit;

namespace ExpoConstantsDotnet.Tests;

public sealed class ExpoConstantsModuleTests
{
  [Fact]
  public void PlatformSelectionUsesOnlySupportedOperatingSystems()
  {
    Assert.Equal("windows", ExpoConstantsModule.RequireSupportedPlatform(true, false));
    Assert.Equal("macos", ExpoConstantsModule.RequireSupportedPlatform(false, true));
    Assert.Throws<PlatformNotSupportedException>(
        () => ExpoConstantsModule.RequireSupportedPlatform(false, false)
    );
  }

  [Fact]
  public void GeneratedProviderExposesOnlyTypedReadonlyConstants()
  {
    using var host = ExpoModuleTestHost.Create(
        AppDirectories.Unconfigured,
        new HostAppMetadata("1.0", "21"),
        ExpoModulesProvider_ExpoConstantsDotnet.Register
    );

    if (!IsSupportedDesktop())
    {
      foreach (var property in new[]
               {
                 "platform", "executionEnvironment", "sessionId", "nativeAppVersion",
                 "nativeBuildVersion", "expoVersion", "manifest",
               })
      {
        AssertUnsupportedPlatform(host, property);
      }
      return;
    }

    var values = host.Runtime.Execute(_ =>
    {
      using var result = host.Evaluate(
          "(() => { const c = globalThis._expoDotnet.modules.ExponentConstants; " +
          "return [Object.getOwnPropertyNames(c).sort().join(','), c.platform, " +
          "c.executionEnvironment, c.nativeAppVersion, c.nativeBuildVersion, " +
          "String(c.expoVersion), String(c.manifest)].join('|'); })()",
          "expo-constants-values.js"
      );
      return result.AsString();
    });

    var expectedPlatform = OperatingSystem.IsWindows() ? "windows" : "macos";
    Assert.Equal(
        "executionEnvironment,expoVersion,manifest,nativeAppVersion,nativeBuildVersion,platform,sessionId" +
        $"|{expectedPlatform}|bare|1.0|21|null|null",
        values
    );
  }

  [Fact]
  public void ConstantsBecomeDataPropertiesAfterTheFirstRead()
  {
    using var host = ExpoModuleTestHost.Create(
        AppDirectories.Unconfigured,
        new HostAppMetadata("1.0", "21"),
        ExpoModulesProvider_ExpoConstantsDotnet.Register
    );

    SkipOnUnsupportedPlatform();

    var shapes = host.Runtime.Execute(_ =>
    {
      using var result = host.Evaluate(
          "(() => { const c = globalThis._expoDotnet.modules.ExponentConstants; " +
          "const names = ['platform', 'executionEnvironment', 'sessionId', 'nativeAppVersion', " +
          "'nativeBuildVersion', 'expoVersion', 'manifest']; " +
          "const describe = () => names.map(n => { const d = Object.getOwnPropertyDescriptor(c, n); " +
          "return n + ':' + ('value' in d ? 'data' : 'accessor') + ':' + d.enumerable + ':' + " +
          "String(d.writable) + ':' + d.configurable; }).join('|'); " +
          "const before = describe(); { const copy = { ...c }; } const after = describe(); " +
          "return before + '\\n' + after; })()",
          "expo-constants-shapes.js"
      );
      return result.AsString();
    });

    var lines = shapes.Split('\n');
    Assert.Equal(
        "platform:accessor:true:undefined:true|executionEnvironment:accessor:true:undefined:true|" +
        "sessionId:accessor:true:undefined:true|nativeAppVersion:accessor:true:undefined:true|" +
        "nativeBuildVersion:accessor:true:undefined:true|expoVersion:accessor:true:undefined:true|" +
        "manifest:accessor:true:undefined:true",
        lines[0]
    );
    // The upstream substitution spreads the module, which reads every property once. Each constant
    // becomes a non-writable data property, and manifest keeps its accessor and its own cache.
    Assert.Equal(
        "platform:data:true:false:true|executionEnvironment:data:true:false:true|" +
        "sessionId:data:true:false:true|nativeAppVersion:data:true:false:true|" +
        "nativeBuildVersion:data:true:false:true|expoVersion:data:true:false:true|" +
        "manifest:accessor:true:undefined:true",
        lines[1]
    );
  }

  [Fact]
  public void UnavailableVersionsStayNullAndStrictAssignmentFails()
  {
    using var host = ExpoModuleTestHost.Create(
        AppDirectories.Unconfigured,
        HostAppMetadata.Unconfigured,
        ExpoModulesProvider_ExpoConstantsDotnet.Register
    );

    if (!IsSupportedDesktop())
    {
      AssertUnsupportedPlatform(host, "nativeBuildVersion");
      return;
    }

    var result = host.Runtime.Execute(_ =>
    {
      using var value = host.Evaluate(
          "(() => { 'use strict'; const c = globalThis._expoDotnet.modules.ExponentConstants; " +
          "let rejected = false; try { c.nativeBuildVersion = 'bad'; } " +
          "catch (error) { rejected = error instanceof TypeError; } " +
          "return [c.nativeAppVersion === null, c.nativeBuildVersion === null, " +
          "Object.getOwnPropertyDescriptor(c, 'nativeBuildVersion').set === undefined, " +
          "rejected].join(':'); })()",
          "expo-constants-readonly.js"
      );
      return value.AsString();
    });

    Assert.Equal("true:true:true:true", result);
  }

  [Fact]
  public void SessionIdIsStableWithinOneRuntimeAndChangesOnReplacement()
  {
    string firstSession;
    using (var first = ExpoModuleTestHost.Create(
        ExpoModulesProvider_ExpoConstantsDotnet.Register
    ))
    {
      if (!IsSupportedDesktop())
      {
        AssertUnsupportedPlatform(first, "sessionId");
        return;
      }
      firstSession = ReadSession(first);
      Assert.Equal(firstSession, ReadSession(first));
    }

    using var second = ExpoModuleTestHost.Create(
        ExpoModulesProvider_ExpoConstantsDotnet.Register
    );
    var secondSession = ReadSession(second);
    Assert.True(Guid.TryParseExact(firstSession, "D", out _));
    Assert.True(Guid.TryParseExact(secondSession, "D", out _));
    Assert.NotEqual(firstSession, secondSession);
  }

  [Fact]
  public void ManifestReturnsTheAppConfigAndReadsTheFileOnce()
  {
    using var directory = new ResourcesDirectory();
    directory.Write("{\"name\":\"Zażółć 😀\",\"slug\":\"example\"}");
    using var host = CreateHost(directory.Path);
    if (!IsSupportedDesktop())
    {
      AssertUnsupportedPlatform(host, "manifest");
      return;
    }

    var first = ReadManifest(host);
    directory.Delete();
    var second = ReadManifest(host);

    Assert.Equal("{\"name\":\"Zażółć 😀\",\"slug\":\"example\"}", first);
    Assert.Equal(first, second);
  }

  [Fact]
  public void ManifestIsNullWithoutResourcesDirectoryOrFile()
  {
    using var directory = new ResourcesDirectory();
    using var withoutFile = CreateHost(directory.Path);
    using var withMissingDirectory = CreateHost(Path.Combine(directory.Path, "missing"));
    using var withoutDirectory = CreateHost(null);
    SkipOnUnsupportedPlatform();

    Assert.Equal("null", ReadManifest(withoutFile));
    Assert.Equal("null", ReadManifest(withMissingDirectory));
    Assert.Equal("null", ReadManifest(withoutDirectory));
  }

  [Theory]
  [InlineData(new byte[] { 0x7B, 0xFF, 0x7D }, "not valid UTF-8")]
  [InlineData(new byte[] { 0xEF, 0xBB, 0xBF, 0x7B, 0x7D }, "byte-order mark")]
  [InlineData(new byte[] { 0x5B, 0x5D }, "not a JSON object")]
  [InlineData(new byte[] { 0x7B, 0x22 }, "not a JSON object")]
  public void ManifestFailsWithAnErrorNamingTheFile(byte[] content, string reason)
  {
    using var directory = new ResourcesDirectory();
    directory.WriteBytes(content);
    using var host = CreateHost(directory.Path);
    SkipOnUnsupportedPlatform();

    var message = ReadManifestError(host);

    Assert.Contains(directory.FilePath, message);
    Assert.Contains(reason, message);
  }

  // An app.config that exists but cannot be read is an error, not an absent config. A directory with
  // that name cannot be read as a file on any platform.
  [Fact]
  public void ManifestFailsWhenTheFileCannotBeRead()
  {
    using var directory = new ResourcesDirectory();
    Directory.CreateDirectory(directory.FilePath);
    using var host = CreateHost(directory.Path);
    SkipOnUnsupportedPlatform();

    var message = ReadManifestError(host);

    Assert.Contains($"The app config file '{directory.FilePath}' cannot be read", message);
  }

  [Fact]
  public void ManifestRetriesAfterAFailedRead()
  {
    using var directory = new ResourcesDirectory();
    directory.Write("[]");
    using var host = CreateHost(directory.Path);
    SkipOnUnsupportedPlatform();

    Assert.Contains("not a JSON object", ReadManifestError(host));
    directory.Write("{\"name\":\"Fixed\"}");

    Assert.Equal("{\"name\":\"Fixed\"}", ReadManifest(host));
  }

  private static ExpoModuleTestHost CreateHost(string? resourcesDirectory) => ExpoModuleTestHost.Create(
      AppDirectories.Unconfigured,
      new HostAppMetadata(null, null, resourcesDirectory),
      ExpoModulesProvider_ExpoConstantsDotnet.Register
  );

  private static string ReadManifest(ExpoModuleTestHost host) => host.Runtime.Execute(_ =>
  {
    using var value = host.Evaluate(
        "String(globalThis._expoDotnet.modules.ExponentConstants.manifest)",
        "expo-constants-manifest.js"
    );
    return value.AsString();
  });

  private static string ReadManifestError(ExpoModuleTestHost host) => host.Runtime.Execute(_ =>
  {
    using var value = host.Evaluate(
        "(() => { try { void globalThis._expoDotnet.modules.ExponentConstants.manifest; " +
        "return 'no error'; } catch (error) { return String(error.message); } })()",
        "expo-constants-manifest-error.js"
    );
    return value.AsString();
  });

  private sealed class ResourcesDirectory : IDisposable
  {
    public ResourcesDirectory()
    {
      Path = Directory.CreateTempSubdirectory("expo-constants-resources-").FullName;
    }

    public string Path { get; }

    public string FilePath => System.IO.Path.Combine(Path, "app.config");

    public void Write(string content) => File.WriteAllText(FilePath, content);

    public void WriteBytes(byte[] content) => File.WriteAllBytes(FilePath, content);

    public void Delete() => File.Delete(FilePath);

    public void Dispose() => Directory.Delete(Path, recursive: true);
  }

  private static string ReadSession(ExpoModuleTestHost host) => host.Runtime.Execute(_ =>
  {
    using var value = host.Evaluate(
        "globalThis._expoDotnet.modules.ExponentConstants.sessionId",
        "expo-constants-session.js"
    );
    return value.AsString();
  });

  private static bool IsSupportedDesktop() => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

  // GeneratedProviderExposesOnlyTypedReadonlyConstants checks every property on such a platform.
  private static void SkipOnUnsupportedPlatform() =>
      Assert.SkipUnless(IsSupportedDesktop(), "ExpoConstantsDotnet supports only Windows and macOS.");

  // The failure must be catchable, must repeat on the second read (a failed constant caches
  // nothing), and must leave the property an accessor.
  private static void AssertUnsupportedPlatform(ExpoModuleTestHost host, string property)
  {
    var result = host.Runtime.Execute(_ =>
    {
      using var value = host.Evaluate(
          "(() => { const c = globalThis._expoDotnet.modules.ExponentConstants; const outcomes = []; " +
          "for (let i = 0; i < 2; i++) { " +
          $"try {{ void c.{property}; outcomes.push(false); }} " +
          "catch (error) { outcomes.push(error instanceof Error && " +
          "error.message.includes('supports only Windows and macOS')); } } " +
          $"return outcomes.every(Boolean) && typeof Object.getOwnPropertyDescriptor(c, '{property}').get === 'function'; }})()",
          "expo-constants-unsupported.js"
      );
      return value.AsBool();
    });

    Assert.True(result, $"Expected {property} to fail twice with a catchable unsupported-platform error and stay an accessor.");
  }
}
