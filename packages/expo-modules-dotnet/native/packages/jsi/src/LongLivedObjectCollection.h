#pragma once

#include <atomic>
#include <cstdint>
#include <memory>
#include <mutex>
#include <optional>
#include <unordered_map>
#include <vector>

#include "JsiRuntimeConnector.h"

namespace expo::dotnet {

namespace jsi = facebook::jsi;

class RuntimeState;

class LongLivedObject {
public:
  virtual ~LongLivedObject() = default;
  virtual void release(jsi::Runtime &runtime) noexcept = 0;
  virtual void abandon() noexcept = 0;
};

enum class LongLivedEntryState {
  Active,
  ReleaseQueued,
  ReleaseDeferred,
  Released,
  Invalidated,
};

// RuntimeState owns this collection. It owns each entry until release or
// abandonment, then erases the entry to break any entry-to-RuntimeState cycle.
class LongLivedObjectCollection final {
public:
  LongLivedObjectCollection() = default;

  void setRuntimeState(std::weak_ptr<RuntimeState> state) noexcept;
  // Returns no id when the collection is closed. This is the only way to add
  // an entry, so no entry can enter after a sweep or an invalidation.
  std::optional<uint64_t> tryAdd(std::shared_ptr<LongLivedObject> object);

  void requestRelease(uint64_t id, JsiRuntimeExecutor &executor) noexcept;
  void completeRelease(uint64_t id, jsi::Runtime &runtime) noexcept;
  void deferRelease(uint64_t id) noexcept;
  // Reads no lock, so an access can skip the drain when nothing waits for it.
  bool hasPendingReleases() const noexcept;
  void drainDeferredReleases(jsi::Runtime &runtime) noexcept;
  void sweep(jsi::Runtime &runtime) noexcept;
  void invalidateWithoutRuntime() noexcept;
  bool empty() const noexcept;
  uint32_t size() const noexcept;
  uint32_t drainVisits() const noexcept;
  void resetDrainVisits() noexcept;

private:
  struct Entry {
    std::shared_ptr<LongLivedObject> object;
    LongLivedEntryState state;
  };

  std::shared_ptr<RuntimeState> runtimeState() const noexcept;
  void clearPendingReleasesLocked() noexcept;

  mutable std::mutex mutex_;
  std::weak_ptr<RuntimeState> state_;
  std::unordered_map<uint64_t, Entry> entries_;
  // The ids that requestRelease() put into the state ReleaseQueued since the last
  // drain. Every entry in the state ReleaseQueued or ReleaseDeferred is here, so a
  // drain does not search all entries. An entry that its task released in the
  // meantime leaves its id behind. Ids are never reused, so such an id finds
  // nothing. tryAdd() reserves the room for the id of every entry.
  std::vector<uint64_t> pendingIds_;
  // Whether pendingIds_ is not empty. Written with mutex_ held.
  std::atomic<bool> hasPendingReleases_{false};
  uint32_t drainVisits_ = 0;
  uint64_t nextId_ = 1;
  bool terminal_ = false;
};

class ScheduledReleaseToken final {
public:
  ScheduledReleaseToken(std::shared_ptr<RuntimeState> state, uint64_t id)
    : state_(std::move(state)),
      id_(id)
  {
  }

  ~ScheduledReleaseToken();

  void run(jsi::Runtime &runtime) noexcept;

private:
  std::shared_ptr<RuntimeState> state_;
  uint64_t id_;
  std::atomic<bool> completed_{false};
};

} // namespace expo::dotnet
