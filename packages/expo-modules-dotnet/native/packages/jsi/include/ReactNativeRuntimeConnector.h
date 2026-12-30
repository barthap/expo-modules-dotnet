#pragma once

#include <atomic>
#include <functional>
#include <memory>
#include <mutex>

#include "ExpoJsiBridge.h"
#include "JsiRuntimeConnector.h"

#include <ReactCommon/CallInvoker.h>

namespace expo::dotnet {

class ReactNativeRuntimeConnector;

class ReactNativeRuntimeState final {
public:
  ReactNativeRuntimeState(facebook::jsi::Runtime &runtime,
                          std::shared_ptr<facebook::react::CallInvoker> callInvoker);

  facebook::jsi::Runtime &runtime() const;
  // Null after the invalidation. The caller uses the copy with no lock held,
  // because invokeAsync and invokeSync are host code.
  std::shared_ptr<facebook::react::CallInvoker> callInvoker() const noexcept;
  bool isRuntimeValid() const noexcept;
  std::shared_ptr<const std::atomic<bool>> runtimeValidFlag() const noexcept;
  void invalidate() noexcept;

private:
  // The host invalidates on one thread while task calls read on others.
  mutable std::mutex mutex_;
  // React Native owns the runtime. This raw pointer is only the borrowed JSI
  // boundary value; lifetime is modeled by this holder and explicit
  // invalidation, not by shared ownership of facebook::jsi::Runtime.
  facebook::jsi::Runtime *runtime_;
  std::shared_ptr<facebook::react::CallInvoker> callInvoker_;
  // Written with mutex_ held. It is false exactly when runtime_ is null.
  const std::shared_ptr<std::atomic<bool>> valid_;
};

class ReactNativeRuntimeExecutor final : public JsiRuntimeExecutor {
public:
  explicit ReactNativeRuntimeExecutor(std::shared_ptr<ReactNativeRuntimeState> state);

  void executeAsync(JsiRuntimeTaskPriority priority,
                    std::function<void(facebook::jsi::Runtime &)> work) noexcept override;
  bool canExecuteSync() const noexcept override;
  void executeSync(std::function<void(facebook::jsi::Runtime &)> work) override;
  void invalidate() noexcept;

private:
  std::shared_ptr<ReactNativeRuntimeState> state_;
};

class ReactNativeRuntimeConnector final : public JsiRuntimeConnector {
public:
  ReactNativeRuntimeConnector(facebook::jsi::Runtime &runtime,
                              std::shared_ptr<facebook::react::CallInvoker> callInvoker);
  ~ReactNativeRuntimeConnector() override;

  facebook::jsi::Runtime &runtime() override;
  std::shared_ptr<JsiRuntimeExecutor> runtimeExecutor() override;
  bool isRuntimeValid() const override;
  std::shared_ptr<const std::atomic<bool>> runtimeValidFlag() const override;
  void invalidate() override;

private:
  std::shared_ptr<ReactNativeRuntimeState> state_;
  std::shared_ptr<ReactNativeRuntimeExecutor> runtimeExecutor_;
};

const expo_jsi_api *reactNativeExpoJsiApi() noexcept;
expo_jsi_runtime_handle createReactNativeRuntimeHandle(ReactNativeRuntimeConnector &connector);
// Ends one React Native install record. Null values are allowed, because an install can fail at
// each step.
// @ref docs/specs/runtime-and-abi.md "React Native Adapter Teardown Does Not Enter The Runtime"
void endReactNativeRuntime(std::unique_ptr<ReactNativeRuntimeConnector> connector,
                           expo_jsi_runtime_handle runtimeHandle,
                           void *managedContext,
                           void (*teardownManagedContext)(void *)) noexcept;

} // namespace expo::dotnet
