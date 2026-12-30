#include "ReactNativeRuntimeConnector.h"

#include <exception>
#include <stdexcept>
#include <utility>

namespace expo::dotnet {

ReactNativeRuntimeState::ReactNativeRuntimeState(
  facebook::jsi::Runtime &runtime, std::shared_ptr<facebook::react::CallInvoker> callInvoker)
  : runtime_(&runtime),
    callInvoker_(std::move(callInvoker)),
    valid_(std::make_shared<std::atomic<bool>>(true))
{
}

facebook::jsi::Runtime &ReactNativeRuntimeState::runtime() const
{
  std::lock_guard<std::mutex> lock(mutex_);
  if (runtime_ == nullptr) {
    throw std::runtime_error("React Native runtime is invalid.");
  }
  return *runtime_;
}

std::shared_ptr<facebook::react::CallInvoker> ReactNativeRuntimeState::callInvoker() const noexcept
{
  std::lock_guard<std::mutex> lock(mutex_);
  return callInvoker_;
}

bool ReactNativeRuntimeState::isRuntimeValid() const noexcept
{
  std::lock_guard<std::mutex> lock(mutex_);
  return runtime_ != nullptr;
}

std::shared_ptr<const std::atomic<bool>> ReactNativeRuntimeState::runtimeValidFlag() const noexcept
{
  return valid_;
}

void ReactNativeRuntimeState::invalidate() noexcept
{
  // Declared before the lock, so it is destroyed after the unlock: its destructor is host code.
  std::shared_ptr<facebook::react::CallInvoker> callInvoker;
  std::lock_guard<std::mutex> lock(mutex_);
  runtime_ = nullptr;
  valid_->store(false, std::memory_order_release);
  callInvoker = std::move(callInvoker_);
}

namespace {

// Shared with the callable that the host runs, so the caller can throw after
// invokeSync returns.
struct SyncWorkResult {
  bool ran = false;
  std::exception_ptr exception;
};

} // namespace

ReactNativeRuntimeExecutor::ReactNativeRuntimeExecutor(
  std::shared_ptr<ReactNativeRuntimeState> state)
  : state_(std::move(state))
{
}

void ReactNativeRuntimeExecutor::executeAsync(
  JsiRuntimeTaskPriority, std::function<void(facebook::jsi::Runtime &)> work) noexcept
{
  try {
    if (state_ == nullptr || !state_->isRuntimeValid()) {
      return;
    }

    auto callInvoker = state_->callInvoker();
    if (callInvoker == nullptr) {
      return;
    }

    std::weak_ptr<ReactNativeRuntimeState> weakState = state_;
    callInvoker->invokeAsync(
      [weakState, work = std::move(work)](facebook::jsi::Runtime &runtime) mutable {
        auto state = weakState.lock();
        if (state == nullptr || !state->isRuntimeValid()) {
          return;
        }
        work(runtime);
      });
  } catch (...) {
    // JsiRuntimeExecutor::executeAsync is noexcept. Dropping the work releases
    // any captured managed task context through the existing ABI wrapper.
  }
}

bool ReactNativeRuntimeExecutor::canExecuteSync() const noexcept
{
  // This is an external-entry capability: native/managed code that is not already running inside a
  // JS callback may ask React Native to synchronously execute work on the JS runtime. It must stay
  // separate from managed reentrancy checks. The managed layer tracks active runtime access frames
  // and should run inline when it already owns the runtime.
  return state_ != nullptr && state_->isRuntimeValid() && state_->callInvoker() != nullptr;
}

void ReactNativeRuntimeExecutor::executeSync(std::function<void(facebook::jsi::Runtime &)> work)
{
  if (state_ == nullptr || !state_->isRuntimeValid()) {
    throw std::runtime_error("React Native runtime is invalid.");
  }

  auto callInvoker = state_->callInvoker();
  if (callInvoker == nullptr) {
    throw std::runtime_error("React Native runtime does not support synchronous dispatch.");
  }

  // On modern React Native, this commonly reaches RuntimeSchedulerCallInvoker::invokeSync(), which
  // routes through RuntimeScheduler::executeNowOnTheSameThread(). That path is valid for external
  // synchronous entry, but dangerous for JS->managed->JS reentrancy: the scheduler may block while
  // waiting for the same JS runtime/queue that is currently executing the managed callback. Managed
  // code must check its active access scope before it reaches this method.
  //
  // No exception may leave the callable. The scheduler reports it as a fatal JavaScript error and
  // returns normally, so the caller would see success.
  // @ref docs/specs/runtime-scheduling.md "React Native Runtime Scheduling Adapter"
  auto result = std::make_shared<SyncWorkResult>();
  std::weak_ptr<ReactNativeRuntimeState> weakState = state_;
  callInvoker->invokeSync(
    [weakState, result, work = std::move(work)](facebook::jsi::Runtime &runtime) mutable {
      try {
        auto state = weakState.lock();
        if (state == nullptr || !state->isRuntimeValid()) {
          throw std::runtime_error("React Native runtime is invalid.");
        }
        try {
          work(runtime);
        } catch (const facebook::jsi::JSError &error) {
          // It holds a JavaScript value, and the caller has no runtime access to release it.
          throw std::runtime_error(error.what());
        }
        result->ran = true;
      } catch (...) {
        result->exception = std::current_exception();
      }
    });

  if (result->exception != nullptr) {
    std::rethrow_exception(result->exception);
  }
  if (!result->ran) {
    throw std::runtime_error("React Native did not run the synchronous work.");
  }
}

void ReactNativeRuntimeExecutor::invalidate() noexcept
{
  if (state_ != nullptr) {
    state_->invalidate();
  }
}

ReactNativeRuntimeConnector::ReactNativeRuntimeConnector(
  facebook::jsi::Runtime &runtime, std::shared_ptr<facebook::react::CallInvoker> callInvoker)
  : state_(std::make_shared<ReactNativeRuntimeState>(runtime, std::move(callInvoker))),
    runtimeExecutor_(std::make_shared<ReactNativeRuntimeExecutor>(state_))
{
}

ReactNativeRuntimeConnector::~ReactNativeRuntimeConnector()
{
  // A task call can keep the executor longer than the connector lives.
  invalidate();
}

facebook::jsi::Runtime &ReactNativeRuntimeConnector::runtime()
{
  if (state_ == nullptr) {
    throw std::runtime_error("React Native runtime is invalid.");
  }
  return state_->runtime();
}

std::shared_ptr<JsiRuntimeExecutor> ReactNativeRuntimeConnector::runtimeExecutor()
{
  return runtimeExecutor_;
}

bool ReactNativeRuntimeConnector::isRuntimeValid() const
{
  return state_ != nullptr && state_->isRuntimeValid();
}

std::shared_ptr<const std::atomic<bool>> ReactNativeRuntimeConnector::runtimeValidFlag() const
{
  return state_->runtimeValidFlag();
}

void ReactNativeRuntimeConnector::invalidate()
{
  if (state_ != nullptr) {
    state_->invalidate();
  }
}

const expo_jsi_api *reactNativeExpoJsiApi() noexcept
{
  return api();
}

expo_jsi_runtime_handle createReactNativeRuntimeHandle(ReactNativeRuntimeConnector &connector)
{
  return createRuntimeHandle(connector);
}

void endReactNativeRuntime(std::unique_ptr<ReactNativeRuntimeConnector> connector,
                           expo_jsi_runtime_handle runtimeHandle,
                           void *managedContext,
                           void (*teardownManagedContext)(void *)) noexcept
{
  // First, because the preparation enters a runtime that is still valid through the CallInvoker,
  // and React Native may never answer. After it, the preparation abandons the retained JSI values.
  if (connector != nullptr) {
    connector->invalidate();
  }
  prepareRuntimeHandleForInvalidation(runtimeHandle);
  if (managedContext != nullptr && teardownManagedContext != nullptr) {
    teardownManagedContext(managedContext);
  }
  releaseRuntimeHandle(runtimeHandle);
  // The handle borrows the connector until its release.
  connector.reset();
}

} // namespace expo::dotnet
