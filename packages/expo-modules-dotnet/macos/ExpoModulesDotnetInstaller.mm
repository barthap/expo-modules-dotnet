#import <Foundation/Foundation.h>
#import <React/RCTBridgeModule.h>
#import <ReactCommon/RCTTurboModule.h>

#include <memory>
#include <mutex>
#include <optional>
#include <string>

#include "ManagedLoader.h"
#include "ReactNativeRuntimeConnector.h"

namespace {

std::string takeRuntimeContextError(expo::modules::dotnet::RuntimeContextError &error)
{
  std::string message;
  if (error.message != nullptr && error.messageLength > 0) {
    message.assign(error.message, static_cast<size_t>(error.messageLength));
  }
  if (error.release != nullptr) {
    error.release(error.releaseContext);
  }
  return message;
}

// App-scoped directories this host resolved, as UTF-8. An empty string means the
// host could not resolve that directory, and the managed side is told nothing
// rather than being handed a user-wide root.
struct ResolvedAppDirectories {
  std::string cacheDirectory;
  std::string persistentFilesDirectory;

  bool isConfigured() const
  {
    return !cacheDirectory.empty() && !persistentFilesDirectory.empty();
  }
};

// Rejects anything that is not a fully qualified path ending in the host's app
// identity. A bare user-wide root is shared by every app on the machine, which
// is the collision this bridge exists to avoid.
bool isAppScopedPath(const std::string &path, const std::string &appIdentity)
{
  if (path.empty() || path.front() != '/' || path.find('\0') != std::string::npos) {
    return false;
  }
  const std::string suffix = "/" + appIdentity;
  return path.size() > suffix.size() &&
    path.compare(path.size() - suffix.size(), suffix.size(), suffix) == 0;
}

std::string resolveAppScopedDirectory(NSSearchPathDirectory searchPath, NSString *appIdentity)
{
  NSArray<NSURL *> *roots = [[NSFileManager defaultManager] URLsForDirectory:searchPath
                                                                  inDomains:NSUserDomainMask];
  NSURL *root = roots.firstObject;
  if (root == nil) {
    return "";
  }
  NSString *path = [root URLByAppendingPathComponent:appIdentity isDirectory:YES].path;
  const char *utf8 = path.UTF8String;
  if (utf8 == nullptr) {
    return "";
  }
  return std::string(utf8);
}

// Only the host knows the app identity, so only the host can name a directory
// that belongs to this app alone. Caches and Application Support are the macOS
// analogues of upstream's cache and persistent-files directories; the visible
// ~/Documents is not app-private storage on macOS, so it is not used here.
ResolvedAppDirectories resolveAppDirectories()
{
  NSString *appIdentity = [[NSBundle mainBundle] bundleIdentifier];
  if (appIdentity.length == 0) {
    NSLog(@"[ExpoModulesDotnet] Host supplied no app identity, so app directories stay "
          @"unconfigured.");
    return {};
  }

  ResolvedAppDirectories directories{
    resolveAppScopedDirectory(NSCachesDirectory, appIdentity),
    resolveAppScopedDirectory(NSApplicationSupportDirectory, appIdentity),
  };
  if (!directories.isConfigured()) {
    NSLog(@"[ExpoModulesDotnet] Host did not resolve both app directories, so they stay "
          @"unconfigured.");
    return {};
  }

  const std::string identity(appIdentity.UTF8String == nullptr ? "" : appIdentity.UTF8String);
  if (identity.empty() || !isAppScopedPath(directories.cacheDirectory, identity) ||
      !isAppScopedPath(directories.persistentFilesDirectory, identity) ||
      directories.cacheDirectory == directories.persistentFilesDirectory) {
    NSLog(@"[ExpoModulesDotnet] Resolved app directories are not distinct app-scoped paths, so "
          @"they stay unconfigured.");
    return {};
  }

  return directories;
}

// The read-only directory of the managed host artifact this adapter loaded:
// the bundle's Managed resources folder, or the resources root when the bundle
// has no Managed folder. Resource files such as app.config are staged next to
// the artifact. An empty string means "not configured": the managed side then
// sees null, never a guessed path.
// @ref docs/specs/runtime-and-abi.md "Platform Adapters Follow A Defined App-Directory Policy"
std::string resolveResourcesDirectory(const expo::modules::dotnet::ManagedModuleConfig &config)
{
  const std::string &artifact =
    config.loaderKind == expo::modules::dotnet::ManagedLoaderKind::NativeAot
      ? config.nativeLibraryPath
      : config.assemblyPath;
  NSString *directory =
    artifact.empty()
      ? nil
      : [@(artifact.c_str()) stringByDeletingLastPathComponent];
  BOOL isDirectory = NO;
  const char *utf8 = directory.UTF8String;
  if (directory.length == 0 || !directory.isAbsolutePath || utf8 == nullptr ||
      ![[NSFileManager defaultManager] fileExistsAtPath:directory isDirectory:&isDirectory] ||
      !isDirectory) {
    NSLog(@"[ExpoModulesDotnet] Managed resources directory is not an existing absolute "
          @"directory, so it stays unconfigured.");
    return "";
  }
  return std::string(utf8);
}

bool readBundleVersion(
  NSDictionary *info,
  NSString *key,
  std::optional<std::string> &output,
  std::string &error)
{
  id value = info[key];
  if (value == nil) {
    return true;
  }
  if (![value isKindOfClass:NSString.class]) {
    error = "Main bundle " + std::string(key.UTF8String) + " must be a string.";
    return false;
  }
  NSData *bytes = [(NSString *)value dataUsingEncoding:NSUTF8StringEncoding
                                   allowLossyConversion:NO];
  if (bytes == nil) {
    error = "Main bundle " + std::string(key.UTF8String) + " is not valid UTF-8.";
    return false;
  }
  output = bytes.length == 0
    ? std::string()
    : std::string(static_cast<const char *>(bytes.bytes), bytes.length);
  return true;
}

class InstalledRuntime final {
public:
  InstalledRuntime(std::unique_ptr<expo::dotnet::ReactNativeRuntimeConnector> connector,
                   expo_jsi_runtime_handle runtimeHandle,
                   expo::modules::dotnet::ManagedModuleConfig moduleConfig)
    : connector_(std::move(connector)),
      runtimeHandle_(runtimeHandle),
      moduleConfig_(std::move(moduleConfig))
  {
  }

  // Can run while Hermes destroys its objects, so nothing here may call JSI.
  // @ref docs/specs/runtime-and-abi.md "React Native Adapter Teardown Does Not Enter The Runtime"
  ~InstalledRuntime()
  {
    expo::dotnet::endReactNativeRuntime(
      std::move(connector_), runtimeHandle_, managedRuntimeContext_, teardownRuntimeContext_);
    if (registered_) {
      NSLog(@"[ExpoModulesDotnet] %s runtime ended.",
            expo::modules::dotnet::managedLoaderKindName(moduleConfig_.loaderKind));
    }
  }

  bool registerModules()
  {
    expo_jsi_runtime_handle runtimeHandle = nullptr;
    {
      std::lock_guard<std::mutex> lock(mutex_);
      if (registered_) {
        return true;
      }
      if (registrationInProgress_) {
        lastError_ = "Module registration is already in progress.";
        return false;
      }
      registrationInProgress_ = true;
      runtimeHandle = runtimeHandle_;
    }

    try {
      auto entryPoints = expo::modules::dotnet::resolveRuntimeContextEntryPoints(moduleConfig_);
      if (entryPoints.createRuntimeContextV3 == nullptr ||
          entryPoints.teardownRuntimeContext == nullptr) {
        auto lastError = expo::modules::dotnet::managedLoaderLastError();
        if (lastError.empty()) {
          lastError =
            "Failed to resolve structured create/teardown runtime context entry points. Rebuild "
            "the managed ExpoDotnetHost artifacts with expo-modules-dotnet-autolinking.";
        }
        {
          std::lock_guard<std::mutex> lock(mutex_);
          registrationInProgress_ = false;
          lastError_ = lastError;
        }
        NSLog(@"[ExpoModulesDotnet] %s", lastError.c_str());
        return false;
      }

      // The struct borrows these strings for the duration of the create call, so
      // both must live in this frame until the call returns. A null pointer means
      // all host-context fields are unconfigured.
      const auto appDirectories = resolveAppDirectories();
      std::optional<std::string> appVersion;
      std::optional<std::string> buildVersion;
      std::string metadataError;
      NSDictionary *bundleInfo = [[NSBundle mainBundle] infoDictionary];
      if (!readBundleVersion(bundleInfo, @"CFBundleShortVersionString", appVersion, metadataError) ||
          !readBundleVersion(bundleInfo, @"CFBundleVersion", buildVersion, metadataError)) {
        std::lock_guard<std::mutex> lock(mutex_);
        registrationInProgress_ = false;
        lastError_ = metadataError;
        return false;
      }

      const auto resourcesDirectory = resolveResourcesDirectory(moduleConfig_);

      expo::modules::dotnet::expo_dotnet_host_context hostContext{};
      hostContext.size = sizeof(hostContext);
      hostContext.version = EXPO_DOTNET_HOST_ABI_VERSION;
      if (appDirectories.isConfigured()) {
        hostContext.cache_directory =
          reinterpret_cast<const uint8_t *>(appDirectories.cacheDirectory.data());
        hostContext.cache_directory_length =
          static_cast<int32_t>(appDirectories.cacheDirectory.size());
        hostContext.persistent_files_directory =
          reinterpret_cast<const uint8_t *>(appDirectories.persistentFilesDirectory.data());
        hostContext.persistent_files_directory_length =
          static_cast<int32_t>(appDirectories.persistentFilesDirectory.size());
        NSLog(@"[ExpoModulesDotnet] App directories configured: cache=app-scoped, "
              @"persistent=app-scoped.");
      }
      if (appVersion.has_value()) {
        hostContext.native_app_version =
          reinterpret_cast<const uint8_t *>(appVersion->data());
        hostContext.native_app_version_length = static_cast<int32_t>(appVersion->size());
      }
      if (buildVersion.has_value()) {
        hostContext.native_build_version =
          reinterpret_cast<const uint8_t *>(buildVersion->data());
        hostContext.native_build_version_length = static_cast<int32_t>(buildVersion->size());
      }
      if (!resourcesDirectory.empty()) {
        hostContext.resources_directory =
          reinterpret_cast<const uint8_t *>(resourcesDirectory.data());
        hostContext.resources_directory_length =
          static_cast<int32_t>(resourcesDirectory.size());
      }

      expo::modules::dotnet::RuntimeContextResult result;
      entryPoints.createRuntimeContextV3(
        expo::dotnet::reactNativeExpoJsiApi(), runtimeHandle, &hostContext, &result);
      if (result.ok == 0 || result.runtimeContext == nullptr) {
        auto lastError = takeRuntimeContextError(result.error);
        if (lastError.empty()) {
          lastError =
            std::string(expo::modules::dotnet::managedLoaderKindName(moduleConfig_.loaderKind)) +
            " runtime context registration failed.";
        }
        {
          std::lock_guard<std::mutex> lock(mutex_);
          registrationInProgress_ = false;
          teardownRuntimeContext_ = entryPoints.teardownRuntimeContext;
          lastError_ = lastError;
        }
        NSLog(@"[ExpoModulesDotnet] %s", lastError.c_str());
        return false;
      }

      {
        std::lock_guard<std::mutex> lock(mutex_);
        registrationInProgress_ = false;
        managedRuntimeContext_ = result.runtimeContext;
        teardownRuntimeContext_ = entryPoints.teardownRuntimeContext;
        registered_ = true;
        lastError_.clear();
      }
      NSLog(@"[ExpoModulesDotnet] %s managed modules registered.",
            expo::modules::dotnet::managedLoaderKindName(moduleConfig_.loaderKind));
      return true;
    } catch (...) {
      {
        std::lock_guard<std::mutex> lock(mutex_);
        registrationInProgress_ = false;
      }
      throw;
    }
  }

  std::string lastError() const
  {
    std::lock_guard<std::mutex> lock(mutex_);
    return lastError_;
  }

private:
  mutable std::mutex mutex_;
  std::unique_ptr<expo::dotnet::ReactNativeRuntimeConnector> connector_;
  expo_jsi_runtime_handle runtimeHandle_ = nullptr;
  expo::modules::dotnet::ManagedModuleConfig moduleConfig_;
  void *managedRuntimeContext_ = nullptr;
  expo::modules::dotnet::TeardownRuntimeContextFn teardownRuntimeContext_ = nullptr;
  std::string lastError_;
  bool registered_ = false;
  bool registrationInProgress_ = false;
};

std::unique_ptr<InstalledRuntime> createInstalledRuntime(
  facebook::jsi::Runtime &runtime,
  const std::shared_ptr<facebook::react::CallInvoker> &callInvoker)
{
  // First, because it can throw, and only the install record releases the runtime handle.
  auto moduleConfig = expo::modules::dotnet::loadManagedHostConfig();
  auto connector =
    std::make_unique<expo::dotnet::ReactNativeRuntimeConnector>(runtime, callInvoker);
  auto runtimeHandle = expo::dotnet::createReactNativeRuntimeHandle(*connector);
  return std::make_unique<InstalledRuntime>(
    std::move(connector), runtimeHandle, std::move(moduleConfig));
}

// React Native creates this object for each runtime and destroys it with that runtime, so it owns the
// install record. The Objective-C module object can live for the whole process.
class ExpoModulesDotnetInstallerTurboModule final : public facebook::react::TurboModule {
public:
  explicit ExpoModulesDotnetInstallerTurboModule(
    const facebook::react::ObjCTurboModule::InitParams &params)
    : facebook::react::TurboModule(params.moduleName, params.jsInvoker)
  {
    methodMap_["installModules"] = MethodMetadata{
      .argCount = 0,
      .invoker = ExpoModulesDotnetInstallerTurboModule::installModules,
    };
    methodMap_["getLastError"] = MethodMetadata{
      .argCount = 0,
      .invoker = ExpoModulesDotnetInstallerTurboModule::getLastError,
    };
  }

private:
  static facebook::jsi::Value installModules(facebook::jsi::Runtime &runtime,
                                             facebook::react::TurboModule &turboModule,
                                             const facebook::jsi::Value *,
                                             size_t)
  {
    auto &installerTurboModule =
      static_cast<ExpoModulesDotnetInstallerTurboModule &>(turboModule);
    return facebook::jsi::Value(installerTurboModule.install(runtime));
  }

  static facebook::jsi::Value getLastError(facebook::jsi::Runtime &runtime,
                                           facebook::react::TurboModule &turboModule,
                                           const facebook::jsi::Value *,
                                           size_t)
  {
    auto &installerTurboModule =
      static_cast<ExpoModulesDotnetInstallerTurboModule &>(turboModule);
    return facebook::jsi::String::createFromUtf8(runtime, installerTurboModule.lastError());
  }

  bool install(facebook::jsi::Runtime &runtime)
  {
    installError_.clear();
    try {
      if (installedRuntime_ == nullptr) {
        installedRuntime_ = createInstalledRuntime(runtime, jsInvoker_);
      }
      return installedRuntime_->registerModules();
    } catch (const std::exception &error) {
      installError_ = error.what();
    } catch (...) {
      installError_ = "Module registration failed with an unknown exception.";
    }
    NSLog(@"[ExpoModulesDotnet] %s", installError_.c_str());
    return false;
  }

  std::string lastError() const
  {
    if (!installError_.empty()) {
      return installError_;
    }
    if (installedRuntime_ == nullptr) {
      return "macOS module runtime is not ready.";
    }

    auto lastError = installedRuntime_->lastError();
    return lastError.empty() ? expo::modules::dotnet::managedLoaderLastError() : lastError;
  }

  std::unique_ptr<InstalledRuntime> installedRuntime_;
  std::string installError_;
};

} // namespace

@interface ExpoModulesDotnetInstaller : NSObject <RCTBridgeModule>
@end

@implementation ExpoModulesDotnetInstaller

RCT_EXPORT_MODULE()

- (std::shared_ptr<facebook::react::TurboModule>)getTurboModule:
  (const facebook::react::ObjCTurboModule::InitParams &)params
{
  return std::make_shared<ExpoModulesDotnetInstallerTurboModule>(params);
}

@end
