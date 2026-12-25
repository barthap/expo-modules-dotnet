#pragma once

#include <NativeModules.h>

#include <functional>
#include <memory>

#include <jsi/jsi.h>

#include "expo_jsi.h"

namespace expo::modules::dotnet {

// The parts of one installed runtime that native views use. The installer implements it.
struct ManagedViewRuntime {
  virtual ~ManagedViewRuntime() = default;

  // Runs the body with the managed runtime context while teardown waits. Returns false and does not
  // run the body after teardown.
  virtual bool withManagedContext(const std::function<void(void *)> &body) = 0;
  virtual expo_jsi_runtime_handle jsiRuntimeHandle() const noexcept = 0;
};

// Makes a runtime available to the views of its React instance. Call it on the JavaScript thread.
void publishViewRuntime(const winrt::Microsoft::ReactNative::ReactContext &reactContext,
                        const std::shared_ptr<ManagedViewRuntime> &runtime,
                        facebook::jsi::Runtime &jsiRuntime);

// Registers every native view of the managed host with one React instance. A host without views, or
// one that does not load, registers nothing.
void registerManagedViews(
  const winrt::Microsoft::ReactNative::IReactPackageBuilder &packageBuilder) noexcept;

} // namespace expo::modules::dotnet
