#include <ReactCommon/BindingsInstallerHolder.h>
#include <android/log.h>
#include <dlfcn.h>
#include <fbjni/fbjni.h>
#include <memory>
#include <mutex>
#include <stdexcept>
#include <string>

#include "ReactNativeRuntimeConnector.h"
#include "expo_dotnet_host.h"

namespace {

constexpr const char *kLogTag = "ExpoModulesDotnet";
constexpr const char *kRebuildHint =
  " Run the expo-modules-dotnet-autolinking link command (or a full app build, which runs it as a "
  "Gradle task) before launching the Android app.";

struct InstalledRuntime {
  std::unique_ptr<expo::dotnet::ReactNativeRuntimeConnector> connector;
  expo_jsi_runtime_handle runtimeHandle = nullptr;
  void *managedRuntimeContext = nullptr;
  expo::modules::dotnet::TeardownRuntimeContextFn teardownRuntimeContext = nullptr;
  bool registered = false;

  InstalledRuntime(std::unique_ptr<expo::dotnet::ReactNativeRuntimeConnector> connector,
                   expo_jsi_runtime_handle runtimeHandle)
    : connector(std::move(connector)),
      runtimeHandle(runtimeHandle)
  {
  }

  // @ref docs/specs/runtime-and-abi.md "React Native Adapter Teardown Does Not Enter The Runtime"
  ~InstalledRuntime()
  {
    expo::dotnet::endReactNativeRuntime(
      std::move(connector), runtimeHandle, managedRuntimeContext, teardownRuntimeContext);
    if (registered) {
      __android_log_print(ANDROID_LOG_INFO, kLogTag, "NativeAOT runtime ended.");
    }
  }
};

void setLastError(std::string &lastError, std::string message)
{
  __android_log_print(ANDROID_LOG_ERROR, kLogTag, "%s", message.c_str());
  lastError = std::move(message);
}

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

std::string dlerrorMessage()
{
  auto *error = dlerror();
  return error == nullptr ? "unknown error" : error;
}

void *resolveDotnetAppSymbol(const char *symbolName, std::string &error)
{
  error.clear();
  // First check already-loaded symbols, then dlopen the app-owned host. Kotlin
  // intentionally avoids loading ExpoDotnetHost so failures stay diagnosable via JS.
  dlerror();
  auto *symbol = dlsym(RTLD_DEFAULT, symbolName);
  if (symbol == nullptr) {
    dlerror();
    auto *library = dlopen("libExpoDotnetHost.so", RTLD_NOW | RTLD_GLOBAL);
    if (library == nullptr) {
      error = "Failed to load libExpoDotnetHost.so: " + dlerrorMessage();
      return nullptr;
    }

    dlerror();
    symbol = dlsym(library, symbolName);
    if (symbol == nullptr) {
      error = "Failed to resolve " + std::string(symbolName) +
              " from libExpoDotnetHost.so: " + dlerrorMessage();
    }
  }
  return symbol;
}

expo::modules::dotnet::CreateRuntimeContextV3Fn resolveCreateRuntimeContextV3(std::string &error)
{
  auto *symbol = resolveDotnetAppSymbol("expo_dotnet_create_runtime_context_result_v3", error);
  return reinterpret_cast<expo::modules::dotnet::CreateRuntimeContextV3Fn>(symbol);
}

expo::modules::dotnet::TeardownRuntimeContextFn resolveTeardownRuntimeContext(std::string &error)
{
  auto *symbol = resolveDotnetAppSymbol("expo_dotnet_teardown_runtime_context", error);
  return reinterpret_cast<expo::modules::dotnet::TeardownRuntimeContextFn>(symbol);
}

// The .NET cryptography library calls Java classes. NativeAOT links it without its JNI_OnLoad, so
// this adapter gives it the VM. Call it only from a native method of a class of the app: FindClass
// then uses the class loader of the app. Throws when the host or the app lacks a part.
// @ref docs/specs/runtime-and-abi.md "Android Adapter Initializes .NET Cryptography"
void initializeAndroidCrypto()
{
  // Once per process. An exception leaves it open for the next call.
  static const bool initialized = [] {
    std::string error;
    auto *initialize = resolveDotnetAppSymbol("expo_dotnet_initialize_android_crypto", error);
    auto *verifyRemoteCertificate =
      initialize == nullptr
        ? nullptr
        : resolveDotnetAppSymbol(
            "Java_net_dot_android_crypto_DotnetProxyTrustManager_verifyRemoteCertificate", error);
    if (verifyRemoteCertificate == nullptr) {
      throw std::runtime_error(error + "." + kRebuildHint);
    }

    // The .NET function aborts the process when a class is missing, so look them up first.
    auto trustManager =
      facebook::jni::findClassLocal("net/dot/android/crypto/DotnetProxyTrustManager");
    facebook::jni::findClassLocal("net/dot/android/crypto/DotnetX509KeyManager");
    facebook::jni::findClassLocal("net/dot/android/crypto/PalPbkdf2");

    JavaVM *vm = nullptr;
    facebook::jni::Environment::current()->GetJavaVM(&vm);
    reinterpret_cast<jint (*)(JavaVM *, void *)>(initialize)(vm, nullptr);
    // ART finds native methods by name only in libraries that Java loaded.
    trustManager->registerNatives({{"verifyRemoteCertificate", "(J)Z", verifyRemoteCertificate}});
    return true;
  }();
  (void)initialized;
}

bool registerDotnetModules(InstalledRuntime &installedRuntime, std::string &lastError)
{
  if (installedRuntime.registered) {
    return true;
  }

  std::string createError;
  auto createRuntimeContextV3 = resolveCreateRuntimeContextV3(createError);
  std::string teardownError;
  auto teardownRuntimeContext = resolveTeardownRuntimeContext(teardownError);
  if (createRuntimeContextV3 == nullptr || teardownRuntimeContext == nullptr) {
    auto detail = createRuntimeContextV3 == nullptr ? createError : teardownError;
    setLastError(lastError,
                 "Failed to resolve structured expo_dotnet_create/teardown_runtime_context. " +
                   detail + kRebuildHint);
    return false;
  }

  constexpr const char *kCryptoError = "Failed to initialize .NET cryptography. ";
  try {
    initializeAndroidCrypto();
  } catch (const facebook::jni::JniException &exception) {
    // what() has the whole Java stack.
    setLastError(lastError, kCryptoError + exception.getThrowable()->toString());
    return false;
  } catch (const std::exception &exception) {
    setLastError(lastError, kCryptoError + std::string(exception.what()));
    return false;
  }

  expo::modules::dotnet::RuntimeContextResult result;
  // A null host-context pointer means all host inputs are unconfigured.
  createRuntimeContextV3(
    expo::dotnet::reactNativeExpoJsiApi(), installedRuntime.runtimeHandle, nullptr, &result);
  installedRuntime.teardownRuntimeContext = teardownRuntimeContext;
  if (result.ok == 0 || result.runtimeContext == nullptr) {
    auto managedError = takeRuntimeContextError(result.error);
    setLastError(lastError,
                 managedError.empty() ? "NativeAOT runtime context registration failed."
                                      : std::move(managedError));
    return false;
  }

  installedRuntime.managedRuntimeContext = result.runtimeContext;
  installedRuntime.registered = true;
  lastError.clear();
  __android_log_print(
    ANDROID_LOG_INFO, kLogTag, "NativeAOT ExpoDotnetHost managed modules registered.");
  return true;
}

// The install record of one Kotlin module instance, which belongs to one React Native instance.
class RuntimeInstaller final {
public:
  // React Native skips the remaining modules when one invalidate() throws, so end() may not have
  // run.
  ~RuntimeInstaller()
  {
    end();
  }

  void prepare(facebook::jsi::Runtime &runtime,
               const std::shared_ptr<facebook::react::CallInvoker> &callInvoker)
  {
    // Declared before the lock, so a replaced record ends after the unlock.
    std::unique_ptr<InstalledRuntime> installedRuntime;
    std::lock_guard<std::mutex> lock(mutex_);
    if (ended_) {
      return;
    }
    auto connector =
      std::make_unique<expo::dotnet::ReactNativeRuntimeConnector>(runtime, callInvoker);
    auto runtimeHandle = expo::dotnet::createReactNativeRuntimeHandle(*connector);
    installedRuntime = std::make_unique<InstalledRuntime>(std::move(connector), runtimeHandle);
    installedRuntime_.swap(installedRuntime);
    __android_log_print(ANDROID_LOG_INFO, kLogTag, "NativeAOT module runtime captured.");
  }

  bool installModules()
  {
    std::lock_guard<std::mutex> lock(mutex_);
    if (installedRuntime_ == nullptr) {
      setLastError(lastError_, "NativeAOT module runtime is not ready.");
      return false;
    }
    return registerDotnetModules(*installedRuntime_, lastError_);
  }

  std::string lastError()
  {
    std::lock_guard<std::mutex> lock(mutex_);
    return lastError_;
  }

  void end()
  {
    // Declared before the lock, so the managed teardown runs after the unlock.
    std::unique_ptr<InstalledRuntime> installedRuntime;
    std::lock_guard<std::mutex> lock(mutex_);
    ended_ = true;
    installedRuntime = std::move(installedRuntime_);
  }

private:
  std::mutex mutex_;
  std::unique_ptr<InstalledRuntime> installedRuntime_;
  std::string lastError_;
  bool ended_ = false;
};

} // namespace

namespace expo::modules::dotnet {

class ExpoModulesDotnetBindingsInstaller
  : public facebook::jni::HybridClass<ExpoModulesDotnetBindingsInstaller> {
public:
  static constexpr auto kJavaDescriptor = "Lexpo/modules/dotnet/ExpoModulesDotnetTurboModule;";

  static void registerNatives()
  {
    registerHybrid({
      makeNativeMethod("initHybrid", ExpoModulesDotnetBindingsInstaller::initHybrid),
      makeNativeMethod("getBindingsInstaller",
                       ExpoModulesDotnetBindingsInstaller::getBindingsInstaller),
      makeNativeMethod("installModules", ExpoModulesDotnetBindingsInstaller::installModules),
      makeNativeMethod("getLastError", ExpoModulesDotnetBindingsInstaller::getLastError),
      makeNativeMethod("invalidateRuntime", ExpoModulesDotnetBindingsInstaller::invalidateRuntime),
    });
  }

private:
  friend HybridBase;

  static facebook::jni::local_ref<jhybriddata> initHybrid(facebook::jni::alias_ref<jhybridobject>)
  {
    return makeCxxInstance();
  }

  facebook::jni::local_ref<facebook::react::BindingsInstallerHolder::javaobject>
  getBindingsInstaller()
  {
    std::weak_ptr<RuntimeInstaller> weakInstaller = installer_;
    return facebook::react::BindingsInstallerHolder::newObjectCxxArgs(
      [weakInstaller](facebook::jsi::Runtime &runtime,
                      const std::shared_ptr<facebook::react::CallInvoker> &callInvoker) {
        if (auto installer = weakInstaller.lock()) {
          installer->prepare(runtime, callInvoker);
        }
      });
  }

  bool installModules()
  {
    return installer_->installModules();
  }

  facebook::jni::local_ref<facebook::jni::JString> getLastError()
  {
    return facebook::jni::make_jstring(installer_->lastError());
  }

  void invalidateRuntime()
  {
    installer_->end();
  }

  std::shared_ptr<RuntimeInstaller> installer_ = std::make_shared<RuntimeInstaller>();
};

} // namespace expo::modules::dotnet

JNIEXPORT jint JNICALL JNI_OnLoad(JavaVM *vm, void *)
{
  return facebook::jni::initialize(
    vm, [] { expo::modules::dotnet::ExpoModulesDotnetBindingsInstaller::registerNatives(); });
}
