#pragma once

#include <atomic>
#include <cstdint>
#include <memory>
#include <mutex>

#include "JsiRuntimeConnector.h"
#include "LongLivedObjectCollection.h"
#include "OwnedValueList.h"

namespace expo::dotnet {

// RuntimeHandle owns this shared state. The host owns the connector; this
// state only borrows it while Active or Closing, then clears the borrow during
// invalidation before the host may destroy the connector.
class RuntimeState final : public std::enable_shared_from_this<RuntimeState> {
public:
  static std::shared_ptr<RuntimeState> create(JsiRuntimeConnector &connector);

  jsi::Runtime &runtime();
  // Copies the connector's executor reference under mutex_. The caller uses the
  // copy after the unlock, so the host may destroy the connector meanwhile.
  std::shared_ptr<JsiRuntimeExecutor> executor();
  void drainDeferredReleases(jsi::Runtime &runtime) noexcept;
  void prepareForInvalidation();
  bool tryInvalidateWithoutRuntime() noexcept;
  void invalidateWithoutRuntime() noexcept;
  void releaseLongLivedObject(uint64_t id) noexcept;
  LongLivedObjectCollection &longLivedObjects() noexcept;
  OwnedValueList &ownedValues() noexcept;
  bool canReleaseOwnedValue() noexcept;
  bool isActive() const noexcept;
  bool isValid() const noexcept;
  void noteArrayBufferReleased() noexcept;
  void noteArrayBufferAbandoned() noexcept;
  uint32_t arrayBuffersReleased() const noexcept;
  uint32_t arrayBuffersAbandoned() const noexcept;
  void resetArrayBufferCounters() noexcept;
  void noteWeakObjectReleased() noexcept;
  void noteWeakObjectAbandoned() noexcept;
  uint32_t weakObjectsReleased() const noexcept;
  uint32_t weakObjectsAbandoned() const noexcept;
  void resetWeakObjectCounters() noexcept;
  void notePromiseReleased() noexcept;
  void notePromiseAbandoned() noexcept;
  uint32_t promisesReleased() const noexcept;
  uint32_t promisesAbandoned() const noexcept;
  void resetPromiseCounters() noexcept;
  uint32_t longLivedObjectCount() const noexcept;

private:
  enum class State { Active, Closing, Invalid };

  explicit RuntimeState(JsiRuntimeConnector &connector);

  mutable std::mutex mutex_;
  JsiRuntimeConnector *connector_;
  std::atomic<State> state_{State::Active};
  LongLivedObjectCollection longLivedObjects_;
  OwnedValueList ownedValues_{*this};
  std::atomic<uint32_t> released_{0};
  std::atomic<uint32_t> abandoned_{0};
  std::atomic<uint32_t> weakReleased_{0};
  std::atomic<uint32_t> weakAbandoned_{0};
  std::atomic<uint32_t> promiseReleased_{0};
  std::atomic<uint32_t> promiseAbandoned_{0};
};

} // namespace expo::dotnet
