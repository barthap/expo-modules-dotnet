#pragma once

#include <atomic>
#include <functional>
#include <memory>

#include <jsi/jsi.h>

namespace expo::dotnet {

#ifndef EXPO_DOTNET_JSI_NAMESPACE_ALIAS
#define EXPO_DOTNET_JSI_NAMESPACE_ALIAS
namespace jsi = facebook::jsi;
#endif

enum class JsiRuntimeTaskPriority : int {
  Immediate = 1,
  UserBlocking = 2,
  Normal = 3,
  Low = 4,
  Idle = 5,
};

class JsiRuntimeExecutor {
public:
  virtual ~JsiRuntimeExecutor() = default;

  virtual void executeAsync(JsiRuntimeTaskPriority priority,
                            std::function<void(jsi::Runtime &)> work) noexcept = 0;

  virtual bool canExecuteSync() const noexcept = 0;

  virtual void executeSync(std::function<void(jsi::Runtime &)> work) = 0;
};

// Host-owned adapter for the JSI runtime and its executor. Bridge runtime state
// borrows a connector only until invalidation clears that borrow; the host must
// invalidate it before destruction so later runtime/executor access fails
// without dereferencing a destroyed host runtime.
class JsiRuntimeConnector {
public:
  virtual ~JsiRuntimeConnector() = default;

  virtual jsi::Runtime &runtime() = 0;
  // A shared reference, because a task call on another thread can still use the
  // executor when the host destroys the connector. An executor that outlives its
  // connector must drop async work and throw for sync work.
  // @ref docs/specs/runtime-and-abi.md "Native runtime lifetime ownership"
  virtual std::shared_ptr<JsiRuntimeExecutor> runtimeExecutor() = 0;
  virtual bool isRuntimeValid() const = 0;
  // The answer of isRuntimeValid(), readable with no lock. The connector writes it
  // in the critical section that changes that answer, so an access that starts
  // after invalidate() returned sees false. Shared, because the reader can live
  // longer than the connector.
  // @ref docs/specs/runtime-and-abi.md "Runtime Access Inside A Callback Takes No Lock"
  virtual std::shared_ptr<const std::atomic<bool>> runtimeValidFlag() const = 0;
  virtual void invalidate() = 0;
};

} // namespace expo::dotnet
