#import <Foundation/Foundation.h>
#import <React/RCTBridgeModule.h>
#import <ReactCommon/RCTTurboModule.h>

#include <dlfcn.h>
#include <memory>
#include <mutex>
#include <string>

#include "ReactNativeRuntimeConnector.h"
#include "expo_dotnet_host.h"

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

void *loadAggregatorLibrary()
{
  NSString *frameworksPath = [[NSBundle mainBundle] privateFrameworksPath];
  NSString *libraryPath = [frameworksPath stringByAppendingPathComponent:@"libExpoDotnetHost.dylib"];
  void *handle = dlopen(libraryPath.fileSystemRepresentation, RTLD_NOW | RTLD_GLOBAL);
  if (handle == nullptr) {
    NSLog(@"[ExpoModulesDotnet] dlopen(%@) failed: %s. Run the expo-modules-dotnet-autolinking link step (the pod install script phase stages the library).",
          libraryPath,
          dlerror());
  }
  return handle;
}

void *resolveAggregatorSymbol(const char *symbolName)
{
  static void *aggregatorHandle = loadAggregatorLibrary();
  void *symbol = nullptr;
  if (aggregatorHandle != nullptr) {
    symbol = dlsym(aggregatorHandle, symbolName);
  }
  if (symbol == nullptr) {
    symbol = dlsym(RTLD_DEFAULT, symbolName);
  }
  return symbol;
}

expo::modules::dotnet::CreateRuntimeContextV3Fn resolveCreateRuntimeContextV3()
{
  auto *symbol = resolveAggregatorSymbol("expo_dotnet_create_runtime_context_result_v3");
  return reinterpret_cast<expo::modules::dotnet::CreateRuntimeContextV3Fn>(symbol);
}

expo::modules::dotnet::TeardownRuntimeContextFn resolveTeardownRuntimeContext()
{
  auto *symbol = resolveAggregatorSymbol("expo_dotnet_teardown_runtime_context");
  return reinterpret_cast<expo::modules::dotnet::TeardownRuntimeContextFn>(symbol);
}

class InstalledRuntime final {
public:
  InstalledRuntime(std::unique_ptr<expo::dotnet::ReactNativeRuntimeConnector> connector,
                   expo_jsi_runtime_handle runtimeHandle)
    : connector_(std::move(connector)),
      runtimeHandle_(runtimeHandle)
  {
  }

  // Can run while Hermes destroys its objects, so nothing here may call JSI.
  // @ref docs/specs/runtime-and-abi.md "React Native Adapter Teardown Does Not Enter The Runtime"
  ~InstalledRuntime()
  {
    expo::dotnet::endReactNativeRuntime(
      std::move(connector_), runtimeHandle_, managedRuntimeContext_, teardownRuntimeContext_);
    if (registered_) {
      NSLog(@"[ExpoModulesDotnet] NativeAOT runtime ended.");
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
      auto createRuntimeContextV3 = resolveCreateRuntimeContextV3();
      auto teardownRuntimeContext = resolveTeardownRuntimeContext();
      if (createRuntimeContextV3 == nullptr || teardownRuntimeContext == nullptr) {
        const std::string lastError =
          "Failed to resolve structured create/teardown runtime context entry points. "
          "Run the expo-modules-dotnet-autolinking link command (or a full app build, "
          "which runs it as a script phase) before launching the iOS app.";
        {
          std::lock_guard<std::mutex> lock(mutex_);
          registrationInProgress_ = false;
          lastError_ = lastError;
        }
        NSLog(@"[ExpoModulesDotnet] %s", lastError.c_str());
        return false;
      }

      expo::modules::dotnet::RuntimeContextResult result;
      // A null host-context pointer means all host inputs are unconfigured.
      createRuntimeContextV3(
        expo::dotnet::reactNativeExpoJsiApi(), runtimeHandle, nullptr, &result);
      if (result.ok == 0 || result.runtimeContext == nullptr) {
        auto lastError = takeRuntimeContextError(result.error);
        if (lastError.empty()) {
          lastError = "NativeAOT runtime context registration failed.";
        }
        {
          std::lock_guard<std::mutex> lock(mutex_);
          registrationInProgress_ = false;
          teardownRuntimeContext_ = teardownRuntimeContext;
          lastError_ = lastError;
        }
        NSLog(@"[ExpoModulesDotnet] %s", lastError.c_str());
        return false;
      }

      {
        std::lock_guard<std::mutex> lock(mutex_);
        registrationInProgress_ = false;
        managedRuntimeContext_ = result.runtimeContext;
        teardownRuntimeContext_ = teardownRuntimeContext;
        registered_ = true;
        lastError_.clear();
      }
      NSLog(@"[ExpoModulesDotnet] NativeAOT managed modules registered.");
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
  auto connector =
    std::make_unique<expo::dotnet::ReactNativeRuntimeConnector>(runtime, callInvoker);
  auto runtimeHandle = expo::dotnet::createReactNativeRuntimeHandle(*connector);
  return std::make_unique<InstalledRuntime>(std::move(connector), runtimeHandle);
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
      return "NativeAOT module runtime is not ready.";
    }
    return installedRuntime_->lastError();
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
