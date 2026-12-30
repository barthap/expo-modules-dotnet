#pragma once

#include <atomic>
#include <cstdint>
#include <memory>
#include <mutex>

#include "JsiRuntimeConnector.h"
#include "LongLivedObjectCollection.h"
#include "OwnedValueList.h"

namespace expo::dotnet {

class RuntimeState;
class PropertyNameTable;
struct RecordNames;

struct PropertyNameCounters {
  std::atomic<uint32_t> created{0};
  std::atomic<uint32_t> destroyed{0};
  std::atomic<uint32_t> tablesReleased{0};
  std::atomic<uint32_t> tablesAbandoned{0};
};

// One access that JSI gave to a C++ callback: the runtime reference of that
// callback, on the thread that runs it. The frames of a thread form a chain,
// because callbacks nest, also across runtimes.
struct ActiveRuntimeFrame {
  const RuntimeState *state;
  jsi::Runtime *runtime;
  ActiveRuntimeFrame *previous;
};

// Opened as the first statement of each C++ callback that JSI enters with a
// runtime and that calls managed code. While it is open, RuntimeState::runtime()
// needs no lock on this thread.
class ActiveRuntimeScope final {
public:
  ActiveRuntimeScope(const RuntimeState &state, jsi::Runtime &runtime) noexcept;
  ~ActiveRuntimeScope();
  ActiveRuntimeScope(const ActiveRuntimeScope &) = delete;
  ActiveRuntimeScope &operator=(const ActiveRuntimeScope &) = delete;

private:
  ActiveRuntimeFrame frame_;
};

// RuntimeHandle owns this shared state. The host owns the connector; this
// state only borrows it while Active or Closing, then clears the borrow during
// invalidation before the host may destroy the connector.
class RuntimeState final : public std::enable_shared_from_this<RuntimeState> {
public:
  static std::shared_ptr<RuntimeState> create(JsiRuntimeConnector &connector);

  // Throws when the state is not active, the connector is invalid, or the
  // connector rejects this thread.
  jsi::Runtime &runtime();
  // Copies the connector's executor reference under mutex_. The caller uses the
  // copy after the unlock, so the host may destroy the connector meanwhile.
  std::shared_ptr<JsiRuntimeExecutor> executor();
  // For a callback that JSI runs with `runtime`, when it does work that is not an
  // ABI entry. Gives false when an entry would fail because the runtime ended. As
  // an entry, it first drains the pending releases. It takes no lock when nothing
  // is pending.
  bool tryAccessInCallback(jsi::Runtime &runtime) noexcept;
  // The runtime of the callback of this state that runs on this thread, when
  // tryAccessInCallback() permits an access. Null otherwise.
  jsi::Runtime *tryRuntimeInCallback() noexcept;
  // The property names of a schema in this runtime, made at the first use. `runtime`
  // comes from tryRuntimeInCallback(). Null when the runtime ends meanwhile. Throws
  // for an unknown schema.
  std::shared_ptr<const RecordNames> recordNames(jsi::Runtime &runtime, uint32_t schemaId);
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
  const PropertyNameCounters &propertyNameCounters() const noexcept;
  uint32_t longLivedObjectCount() const noexcept;
  uint32_t lockedAccesses() const noexcept;
  void resetLockedAccesses() noexcept;

private:
  enum class State { Active, Closing, Invalid };

  explicit RuntimeState(JsiRuntimeConnector &connector);

  jsi::Runtime *activeRuntimeOnThisThread() const noexcept;
  bool permitsAccess() const noexcept;

  mutable std::mutex mutex_;
  JsiRuntimeConnector *connector_;
  const std::shared_ptr<const std::atomic<bool>> connectorValid_;
  std::atomic<State> state_{State::Active};
  LongLivedObjectCollection longLivedObjects_;
  OwnedValueList ownedValues_{*this};
  std::atomic<uint32_t> released_{0};
  std::atomic<uint32_t> abandoned_{0};
  std::atomic<uint32_t> weakReleased_{0};
  std::atomic<uint32_t> weakAbandoned_{0};
  std::atomic<uint32_t> promiseReleased_{0};
  std::atomic<uint32_t> promiseAbandoned_{0};
  std::atomic<uint32_t> lockedAccesses_{0};
  PropertyNameCounters propertyNameCounters_;
  // Null until the first use. Only a callback of the runtime uses it. longLivedObjects_
  // owns the same table and ends it.
  std::shared_ptr<PropertyNameTable> propertyNames_;
};

} // namespace expo::dotnet
