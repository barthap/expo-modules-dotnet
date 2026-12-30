#include "RuntimeState.h"

#include <stdexcept>

#include "RecordSchemas.h"
#include "ValueHandle.h"

namespace expo::dotnet {

namespace {

constinit thread_local ActiveRuntimeFrame *activeFrame = nullptr;

} // namespace

ActiveRuntimeScope::ActiveRuntimeScope(const RuntimeState &state, jsi::Runtime &runtime) noexcept
  : frame_{&state, &runtime, activeFrame}
{
  activeFrame = &frame_;
}

ActiveRuntimeScope::~ActiveRuntimeScope()
{
  activeFrame = frame_.previous;
}

std::shared_ptr<RuntimeState> RuntimeState::create(JsiRuntimeConnector &connector)
{
  // The constructor is private so callers must establish the collection's
  // weak back-reference through this factory.
  auto state = std::shared_ptr<RuntimeState>(new RuntimeState(connector));
  state->longLivedObjects_.setRuntimeState(state);
  return state;
}

RuntimeState::RuntimeState(JsiRuntimeConnector &connector)
  : connector_(&connector),
    connectorValid_(connector.runtimeValidFlag())
{
  if (connectorValid_ == nullptr) {
    throw std::invalid_argument("Runtime connector has no validity flag.");
  }
}

jsi::Runtime *RuntimeState::activeRuntimeOnThisThread() const noexcept
{
  for (auto *frame = activeFrame; frame != nullptr; frame = frame->previous) {
    if (frame->state == this) {
      return frame->runtime;
    }
  }
  return nullptr;
}

bool RuntimeState::permitsAccess() const noexcept
{
  return state_.load(std::memory_order_acquire) == State::Active &&
         connectorValid_->load(std::memory_order_acquire);
}

jsi::Runtime &RuntimeState::runtime()
{
  // The frame proves the thread and that a callback of this runtime runs on it.
  // That callback is the reason that the runtime still exists; the frame does not
  // keep it alive. It also does not prove that the host still permits an access: a
  // teardown can start during the call.
  // The locks below give no more, because they end before the caller uses JSI.
  // @ref docs/specs/runtime-and-abi.md "Runtime Access Inside A Callback Takes No Lock"
  if (auto *runtime = activeRuntimeOnThisThread(); runtime != nullptr && permitsAccess()) {
    return *runtime;
  }
  lockedAccesses_.fetch_add(1, std::memory_order_relaxed);
  std::lock_guard<std::mutex> lock(mutex_);
  if (state_.load(std::memory_order_acquire) != State::Active || connector_ == nullptr ||
      !connector_->isRuntimeValid()) {
    throw std::runtime_error("Runtime connector is invalid.");
  }
  return connector_->runtime();
}

bool RuntimeState::tryAccessInCallback(jsi::Runtime &runtime) noexcept
{
  if (!permitsAccess()) {
    return false;
  }
  drainDeferredReleases(runtime);
  return true;
}

jsi::Runtime *RuntimeState::tryRuntimeInCallback() noexcept
{
  auto *runtime = activeRuntimeOnThisThread();
  return runtime != nullptr && tryAccessInCallback(*runtime) ? runtime : nullptr;
}

// @ref docs/specs/ownership-and-scoped-refs.md "Property Names Belong To Their Runtime"
std::shared_ptr<const RecordNames> RuntimeState::recordNames(jsi::Runtime &runtime,
                                                             uint32_t schemaId)
{
  if (propertyNames_ == nullptr) {
    auto table = std::make_shared<PropertyNameTable>(propertyNameCounters_);
    // The collection is closed when a teardown on another thread was faster.
    if (!longLivedObjects_.tryAdd(table)) {
      return nullptr;
    }
    propertyNames_ = std::move(table);
  }
  return propertyNames_->find(runtime, schemaId);
}

const PropertyNameCounters &RuntimeState::propertyNameCounters() const noexcept
{
  return propertyNameCounters_;
}

std::shared_ptr<JsiRuntimeExecutor> RuntimeState::executor()
{
  std::lock_guard<std::mutex> lock(mutex_);
  if (state_.load(std::memory_order_acquire) != State::Active || connector_ == nullptr ||
      !connector_->isRuntimeValid()) {
    throw std::runtime_error("Runtime connector is invalid.");
  }
  return connector_->runtimeExecutor();
}

void RuntimeState::drainDeferredReleases(jsi::Runtime &runtime) noexcept
{
  if (!longLivedObjects_.hasPendingReleases()) {
    return;
  }
  lockedAccesses_.fetch_add(1, std::memory_order_relaxed);
  longLivedObjects_.drainDeferredReleases(runtime);
}

void RuntimeState::prepareForInvalidation()
{
  State expected = State::Active;
  if (!state_.compare_exchange_strong(expected, State::Closing, std::memory_order_acq_rel)) {
    return;
  }

  JsiRuntimeConnector *connector = nullptr;
  {
    std::lock_guard<std::mutex> lock(mutex_);
    connector = connector_;
  }
  if (connector == nullptr || !connector->isRuntimeValid()) {
    invalidateWithoutRuntime();
    return;
  }

  try {
    connector->runtimeExecutor()->executeSync([this](jsi::Runtime &runtime) {
      longLivedObjects_.sweep(runtime);
      ownedValues_.sweep();
    });
  } catch (...) {
    invalidateWithoutRuntime();
    return;
  }
  invalidateWithoutRuntime();
}

void RuntimeState::invalidateWithoutRuntime() noexcept
{
  // No early return when the state is already invalid. Another thread can have made it invalid, and
  // a call that saw it active can still use the runtime or the connector. These steps take the
  // locks of such calls, so the host can destroy both after the runtime handle is released.
  state_.store(State::Invalid, std::memory_order_release);
  longLivedObjects_.invalidateWithoutRuntime();
  ownedValues_.abandonAll();
  std::lock_guard<std::mutex> lock(mutex_);
  connector_ = nullptr;
}

void RuntimeState::releaseLongLivedObject(uint64_t id) noexcept
{
  bool shouldInvalidateWithoutRuntime = false;
  {
    // Keep the connector borrow protected through executeAsync. A concurrent
    // prepare waits on this mutex before it can sweep, invalidate, and let the
    // host destroy the connector.
    std::lock_guard<std::mutex> lock(mutex_);
    if (state_.load(std::memory_order_acquire) == State::Active) {
      try {
        if (connector_ != nullptr && connector_->isRuntimeValid()) {
          longLivedObjects_.requestRelease(id, *connector_->runtimeExecutor());
          return;
        }
      } catch (...) {
        // Preserve the late-invalidation fallback below.
      }
      shouldInvalidateWithoutRuntime = true;
    }
  }

  if (shouldInvalidateWithoutRuntime && tryInvalidateWithoutRuntime()) {
    return;
  }
  if (isValid()) {
    longLivedObjects_.deferRelease(id);
  } else {
    longLivedObjects_.invalidateWithoutRuntime();
  }
}

bool RuntimeState::tryInvalidateWithoutRuntime() noexcept
{
  State expected = State::Active;
  if (!state_.compare_exchange_strong(expected, State::Invalid, std::memory_order_acq_rel)) {
    return false;
  }
  longLivedObjects_.invalidateWithoutRuntime();
  ownedValues_.abandonAll();
  std::lock_guard<std::mutex> lock(mutex_);
  connector_ = nullptr;
  return true;
}

LongLivedObjectCollection &RuntimeState::longLivedObjects() noexcept
{
  return longLivedObjects_;
}

OwnedValueList &RuntimeState::ownedValues() noexcept
{
  return ownedValues_;
}

// Called with ownedValueLinkMutex() held, so this takes mutex_ second and the
// connector's isRuntimeValid() lock third, in the documented lock order. It only reads: changing
// state here would call abandonAll(), which takes the link mutex again.
//
// The reverse order cannot happen today. releaseLongLivedObject holds mutex_
// through requestRelease, but no LongLivedObject type (PromiseHandles.h,
// WeakObjectHandles.h, ArrayBufferHandles.h) creates or destroys a
// ValueHandle. A change that puts a ValueHandle inside a long-lived entry must
// revisit this.
//
// Closing counts as safe: a host that controls its runtime thread destroys the
// runtime only after preparation returns. The React Native adapters invalidate
// the connector first, so their preparation never reaches Closing with a valid
// connector.
//
// Inside a callback of this state it takes no lock and gives the same answer:
// connector_ is null only after state_ became Invalid.
bool RuntimeState::canReleaseOwnedValue() noexcept
{
  if (activeRuntimeOnThisThread() != nullptr) {
    return state_.load(std::memory_order_acquire) != State::Invalid &&
           connectorValid_->load(std::memory_order_acquire);
  }
  lockedAccesses_.fetch_add(1, std::memory_order_relaxed);
  try {
    std::lock_guard<std::mutex> lock(mutex_);
    return state_.load(std::memory_order_acquire) != State::Invalid && connector_ != nullptr &&
           connector_->isRuntimeValid();
  } catch (...) {
    return false;
  }
}

bool RuntimeState::isActive() const noexcept
{
  return state_.load(std::memory_order_acquire) == State::Active;
}

bool RuntimeState::isValid() const noexcept
{
  return state_.load(std::memory_order_acquire) != State::Invalid;
}

void RuntimeState::noteArrayBufferReleased() noexcept
{
  released_.fetch_add(1, std::memory_order_relaxed);
}

void RuntimeState::noteArrayBufferAbandoned() noexcept
{
  abandoned_.fetch_add(1, std::memory_order_relaxed);
}

uint32_t RuntimeState::arrayBuffersReleased() const noexcept
{
  return released_.load();
}

uint32_t RuntimeState::arrayBuffersAbandoned() const noexcept
{
  return abandoned_.load();
}

void RuntimeState::resetArrayBufferCounters() noexcept
{
  released_.store(0, std::memory_order_relaxed);
  abandoned_.store(0, std::memory_order_relaxed);
}

void RuntimeState::noteWeakObjectReleased() noexcept
{
  weakReleased_.fetch_add(1, std::memory_order_relaxed);
}

void RuntimeState::noteWeakObjectAbandoned() noexcept
{
  weakAbandoned_.fetch_add(1, std::memory_order_relaxed);
}

uint32_t RuntimeState::weakObjectsReleased() const noexcept
{
  return weakReleased_.load(std::memory_order_relaxed);
}

uint32_t RuntimeState::weakObjectsAbandoned() const noexcept
{
  return weakAbandoned_.load(std::memory_order_relaxed);
}

void RuntimeState::resetWeakObjectCounters() noexcept
{
  weakReleased_.store(0, std::memory_order_relaxed);
  weakAbandoned_.store(0, std::memory_order_relaxed);
}

void RuntimeState::notePromiseReleased() noexcept
{
  promiseReleased_.fetch_add(1, std::memory_order_relaxed);
}

void RuntimeState::notePromiseAbandoned() noexcept
{
  promiseAbandoned_.fetch_add(1, std::memory_order_relaxed);
}

uint32_t RuntimeState::promisesReleased() const noexcept
{
  return promiseReleased_.load(std::memory_order_relaxed);
}

uint32_t RuntimeState::promisesAbandoned() const noexcept
{
  return promiseAbandoned_.load(std::memory_order_relaxed);
}

void RuntimeState::resetPromiseCounters() noexcept
{
  promiseReleased_.store(0, std::memory_order_relaxed);
  promiseAbandoned_.store(0, std::memory_order_relaxed);
}

uint32_t RuntimeState::lockedAccesses() const noexcept
{
  return lockedAccesses_.load(std::memory_order_relaxed);
}

void RuntimeState::resetLockedAccesses() noexcept
{
  lockedAccesses_.store(0, std::memory_order_relaxed);
}

uint32_t RuntimeState::longLivedObjectCount() const noexcept
{
  return longLivedObjects_.size();
}

std::mutex &ownedValueLinkMutex() noexcept
{
  // Never destroyed: a managed wrapper may release its handle while static
  // destructors run at process exit.
  static auto *mutex = new std::mutex();
  return *mutex;
}

OwnedValueList::OwnedValueList(RuntimeState &state) noexcept
  : state_(state)
{
}

OwnedValueList::~OwnedValueList()
{
  // A state that reached a runtime handle is never destroyed, and its
  // invalidation already emptied this list. If a state is destroyed for another
  // reason, no value handle may keep a pointer to this list.
  abandonAll();
}

void OwnedValueList::link(ValueHandle &handle)
{
  std::lock_guard<std::mutex> lock(ownedValueLinkMutex());
  if (closed_) {
    throw std::runtime_error("Runtime connector is invalid.");
  }
  handle.list_ = this;
  handle.prev_ = nullptr;
  handle.next_ = head_;
  if (head_ != nullptr) {
    head_->prev_ = &handle;
  }
  head_ = &handle;
  ++tracked_;
}

void OwnedValueList::unlinkLocked(ValueHandle &handle) noexcept
{
  if (handle.prev_ != nullptr) {
    handle.prev_->next_ = handle.next_;
  } else {
    head_ = handle.next_;
  }
  if (handle.next_ != nullptr) {
    handle.next_->prev_ = handle.prev_;
  }
  handle.list_ = nullptr;
  handle.prev_ = nullptr;
  handle.next_ = nullptr;
  --tracked_;
}

void OwnedValueList::unlinkOnDestroy(ValueHandle &handle) noexcept
{
  std::lock_guard<std::mutex> lock(ownedValueLinkMutex());
  auto *list = handle.list_;
  if (list == nullptr) {
    return;
  }
  list->unlinkLocked(handle);
  if (list->state_.canReleaseOwnedValue()) {
    // Destroy under the link mutex, so a release never overlaps a sweep.
    handle.takeOwnedValue().reset();
  } else {
    // JSI is no longer valid, so the value's destructor must never run.
    (void)handle.takeOwnedValue().release();
    ++list->abandoned_;
  }
}

std::unique_ptr<jsi::Value> OwnedValueList::unlinkAndTake(ValueHandle &handle) noexcept
{
  std::lock_guard<std::mutex> lock(ownedValueLinkMutex());
  if (handle.list_ != nullptr) {
    handle.list_->unlinkLocked(handle);
  }
  return handle.takeOwnedValue();
}

void OwnedValueList::sweep() noexcept
{
  std::lock_guard<std::mutex> lock(ownedValueLinkMutex());
  closed_ = true;
  while (head_ != nullptr) {
    auto &handle = *head_;
    // Runs on the runtime thread while JSI is still valid.
    handle.takeOwnedValue().reset();
    unlinkLocked(handle);
    ++swept_;
  }
}

void OwnedValueList::abandonAll() noexcept
{
  std::lock_guard<std::mutex> lock(ownedValueLinkMutex());
  closed_ = true;
  while (head_ != nullptr) {
    auto &handle = *head_;
    // JSI is no longer valid, so the value's destructor must never run.
    (void)handle.takeOwnedValue().release();
    unlinkLocked(handle);
    ++abandoned_;
  }
}

uint32_t OwnedValueList::tracked() const noexcept
{
  std::lock_guard<std::mutex> lock(ownedValueLinkMutex());
  return tracked_;
}

uint32_t OwnedValueList::swept() const noexcept
{
  std::lock_guard<std::mutex> lock(ownedValueLinkMutex());
  return swept_;
}

uint32_t OwnedValueList::abandoned() const noexcept
{
  std::lock_guard<std::mutex> lock(ownedValueLinkMutex());
  return abandoned_;
}

void OwnedValueList::resetCounters() noexcept
{
  std::lock_guard<std::mutex> lock(ownedValueLinkMutex());
  swept_ = 0;
  abandoned_ = 0;
}

std::unique_ptr<ValueHandle> ValueHandle::owned(RuntimeState &state, jsi::Value value)
{
  // A primitive jsi::Value holds no runtime pointer, so its destructor never
  // touches the runtime and it needs no teardown tracking.
  const bool needsLink =
    !(value.isUndefined() || value.isNull() || value.isBool() || value.isNumber());
  auto handle =
    std::unique_ptr<ValueHandle>(new ValueHandle(std::make_unique<jsi::Value>(std::move(value))));
  if (needsLink) {
    state.ownedValues().link(*handle);
    handle->linkedAtCreation_ = true;
  }
  return handle;
}

jsi::Value ValueHandle::take(std::unique_ptr<ValueHandle> handle) noexcept
{
  std::unique_ptr<jsi::Value> value;
  if (handle->linkedAtCreation_) {
    value = OwnedValueList::unlinkAndTake(*handle);
    // The destructor has nothing left to unlink.
    handle->linkedAtCreation_ = false;
  } else {
    value = handle->takeOwnedValue();
  }
  return value == nullptr ? jsi::Value::undefined() : std::move(*value);
}

ValueHandle::~ValueHandle()
{
  if (linkedAtCreation_) {
    OwnedValueList::unlinkOnDestroy(*this);
  } else {
    // No list can empty this handle, so it needs no exchange.
    delete ownedValue_.load(std::memory_order_relaxed);
  }
}

} // namespace expo::dotnet
