#include <expo_jsi_testhost.h>
#include <jsi/instrumentation.h>
#include <jsi/jsilib.h>

#include <atomic>
#include <condition_variable>
#include <cstdlib>
#include <cstring>
#include <exception>
#include <memory>
#include <mutex>
#include <optional>
#include <string>
#include <unordered_map>

#include "AbiCallCounting.h"
#include "BenchmarkControls.h"
#include "ExpoJsiBridge.h"
#include "ExpoJsiBridgeTestHooks.h"
#include "FakeCallInvoker.h"
#include "HermesConsoleRuntimeConnector.h"
#include "HermesConsoleRuntimeTestControl.h"
#include "ReactNativeRuntimeConnector.h"
#include "RecordSchemas.h"
#include "ValueHandle.h"

// Test-only deterministic gate for blocking a single promise or task call
// mid-flight so managed tests can race Dispose or a teardown against it without
// timing sleeps. Guards `countedPromiseAsValue`/`countedPromiseSettle`, the
// deferred-release special case in `countedReleasePromise`, each task call
// between the point where it takes the executor and the point where it uses it,
// and the start of an asynchronous call of the fake React Native host.
struct BridgeCallGate {
  std::mutex mutex;
  std::condition_variable condition;
  int32_t configuredOperation = 0;
  bool armed = false;
  bool blocked = false;
  bool resumed = false;
  expo_jsi_promise_handle blockedHandle = nullptr;
  bool hasDeferredRelease = false;
  expo_jsi_runtime_handle deferredReleaseRuntime = nullptr;
  expo_jsi_promise_handle deferredReleasePromise = nullptr;
};

struct expo_jsi_testhost_runtime_t {
  // Null after the test destroyed only the connector. A separate allocation, so
  // AddressSanitizer reports a use after that point.
  std::unique_ptr<expo::dotnet::HermesConsoleRuntimeConnector> connector =
    std::make_unique<expo::dotnet::HermesConsoleRuntimeConnector>();
  // Set only when the bridge handle uses the React Native connector. The Hermes
  // connector then has the part of React Native: it owns the runtime and the
  // queue. The fake host stays set after a test destroyed the connector.
  std::shared_ptr<FakeReactNativeHost> reactNativeHost;
  std::unique_ptr<expo::dotnet::ReactNativeRuntimeConnector> reactNativeConnector;
  // Held while the React Native record ends. An end that blocks in the fake host
  // continues only when the testhost is released, and the release must wait for it.
  std::mutex reactNativeEndMutex;
  expo_jsi_runtime_handle runtime = nullptr;
  // Never freed, as the table of the bridge: a worker thread can call an entry after the test
  // released the runtime.
  expo_jsi_api &countedApi = *new expo_jsi_api{};
  const expo_jsi_api *innerApi = nullptr;
  expo_jsi_testhost_counters counters{};
  // Task calls update these from the calling thread, the runtime thread, and the
  // thread that tears the runtime down.
  std::atomic<uint32_t> releasedTaskContexts{0};
  std::atomic<uint32_t> syncExecuteCalls{0};
  bool syncExecutionSupported = true;
  BridgeCallGate bridgeCallGate;
};

namespace {

namespace jsi = facebook::jsi;

struct ErrorResultBuffer {
  explicit ErrorResultBuffer(std::string value)
    : value(std::move(value))
  {
  }

  std::string value;
};

std::optional<expo::dotnet::JsiRuntimeTaskPriority> testPriority(int32_t priority)
{
  switch (priority) {
  case 1:
    return expo::dotnet::JsiRuntimeTaskPriority::Immediate;
  case 2:
    return expo::dotnet::JsiRuntimeTaskPriority::UserBlocking;
  case 3:
    return expo::dotnet::JsiRuntimeTaskPriority::Normal;
  case 4:
    return expo::dotnet::JsiRuntimeTaskPriority::Low;
  case 5:
    return expo::dotnet::JsiRuntimeTaskPriority::Idle;
  default:
    return std::nullopt;
  }
}

expo_jsi_error makeError(int32_t code, const char *message)
{
  auto *buffer =
    new ErrorResultBuffer(message == nullptr ? "Unknown native testhost error." : message);
  return expo_jsi_error{
    code,
    buffer->value.c_str(),
    static_cast<int32_t>(buffer->value.size()),
    buffer,
    [](void *release_context) { delete static_cast<ErrorResultBuffer *>(release_context); },
  };
}

expo_jsi_error makeOk()
{
  return expo_jsi_error{0, nullptr, 0, nullptr, nullptr};
}

expo_jsi_value_result makeErrorResult(int32_t code, const char *message)
{
  return expo_jsi_value_result{0, nullptr, makeError(code, message)};
}

expo_jsi_mutable_buffer_result poisonedMutableBufferResult()
{
  return expo_jsi_mutable_buffer_result{
    0, 0, nullptr, 0, makeError(20, "MutableBuffer dispatch was poisoned.")};
}

expo_jsi_byte_span_result poisonedMutableBufferBytes(expo_jsi_mutable_buffer_handle)
{
  return expo_jsi_byte_span_result{
    0, nullptr, 0, makeError(20, "MutableBuffer dispatch was poisoned.")};
}

expo_jsi_value_result poisonedMutableBufferAsValue(expo_jsi_runtime_handle,
                                                   expo_jsi_mutable_buffer_handle)
{
  return makeErrorResult(20, "MutableBuffer dispatch was poisoned.");
}

expo_jsi_mutable_buffer_result poisonedMutableBufferAllocate(int32_t)
{
  return poisonedMutableBufferResult();
}

expo_jsi_mutable_buffer_result poisonedMutableBufferCopy(const uint8_t *, int32_t)
{
  return poisonedMutableBufferResult();
}

expo_jsi_mutable_buffer_result poisonedMutableBufferClone(expo_jsi_mutable_buffer_handle)
{
  return poisonedMutableBufferResult();
}

void poisonedMutableBufferRelease(expo_jsi_mutable_buffer_handle) {}

struct CountedErrorReleaseContext {
  expo_jsi_testhost_runtime_t *testhost;
  expo_jsi_release_error_fn release;
  void *releaseContext;
};

void countedReleaseError(void *releaseContext)
{
  auto *context = static_cast<CountedErrorReleaseContext *>(releaseContext);
  if (context->testhost != nullptr) {
    context->testhost->counters.released_errors++;
  }
  if (context->release != nullptr) {
    context->release(context->releaseContext);
  }
  delete context;
}

expo_jsi_error countErrorRelease(expo_jsi_testhost_runtime_t *testhost, expo_jsi_error error)
{
  if (error.code == 0 || error.release == nullptr) {
    return error;
  }

  auto *context = new CountedErrorReleaseContext{testhost, error.release, error.release_context};
  error.release_context = context;
  error.release = countedReleaseError;
  return error;
}

// Never destroyed: a worker thread can call a counted entry while static destructors run at process
// exit. A lock of a destroyed mutex throws, and .NET aborts when the exception reaches it.
auto &counterRuntimesMutex = *new std::mutex();
auto &counterRuntimes =
  *new std::unordered_map<expo_jsi_runtime_handle, expo_jsi_testhost_runtime_t *>();

void registerRuntimeForCounters(expo_jsi_testhost_runtime_t &runtime)
{
  std::lock_guard<std::mutex> lock(counterRuntimesMutex);
  counterRuntimes[runtime.runtime] = &runtime;
}

void unregisterRuntimeForCounters(expo_jsi_runtime_handle runtime)
{
  std::lock_guard<std::mutex> lock(counterRuntimesMutex);
  counterRuntimes.erase(runtime);
}

expo_jsi_testhost_runtime_t *runtimeFor(expo_jsi_runtime_handle runtime)
{
  std::lock_guard<std::mutex> lock(counterRuntimesMutex);
  auto iterator = counterRuntimes.find(runtime);
  if (iterator != counterRuntimes.end()) {
    return iterator->second;
  }
  return nullptr;
}

// Counts a value handle that a table entry or the testhost hands back. Mirrors
// ValueHandle::owned: an owned handle that holds undefined, null, a boolean, or
// a number is not linked into the runtime's owned-value list. The borrowed handles that the bridge
// makes inside its own trampolines never reach this table, so they are not counted: the `this`
// handle and the argument handles of a host-function call, and the value handle that the
// host-object property setter passes to managed code.
// @ref docs/specs/hermes-testhost.md "Value Handle Creation Counters"
void countCreatedValue(expo_jsi_testhost_runtime_t *testhost, const expo_jsi_value_result &result)
{
  if (testhost == nullptr || result.ok == 0 || result.value == nullptr) {
    return;
  }
  if (!result.value->isOwned()) {
    testhost->counters.borrowed_values_created++;
    return;
  }
  const auto *source = result.value->tryValue();
  if (source == nullptr) {
    // A teardown on another thread took a linked value.
    testhost->counters.owned_values_created_linked++;
    return;
  }
  const auto &value = *source;
  if (value.isUndefined() || value.isNull() || value.isBool() || value.isNumber()) {
    testhost->counters.owned_values_created_unlinked++;
  } else {
    testhost->counters.owned_values_created_linked++;
  }
}

expo_jsi_value_result countedCreateNumber(expo_jsi_runtime_handle runtime, double value)
{
  auto *testhost = runtimeFor(runtime);
  if (testhost != nullptr) {
    testhost->counters.deprecated_number_creates++;
  }
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  auto result = api->create_number(runtime, value);
  countCreatedValue(testhost, result);
  return result;
}

expo_jsi_value_result countedCreateBool(expo_jsi_runtime_handle runtime, uint8_t value)
{
  auto *testhost = runtimeFor(runtime);
  if (testhost != nullptr) {
    testhost->counters.deprecated_bool_creates++;
  }
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  auto result = api->create_bool(runtime, value);
  countCreatedValue(testhost, result);
  return result;
}

expo_jsi_value_result countedCreatePrimitiveValue(expo_jsi_runtime_handle runtime,
                                                  expo_jsi_value_kind kind,
                                                  uint64_t value)
{
  auto *testhost = runtimeFor(runtime);
  if (testhost != nullptr) {
    testhost->counters.primitive_value_creates++;
  }
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  auto result = api->create_primitive_value(runtime, kind, value);
  countCreatedValue(testhost, result);
  return result;
}

uint8_t countedGetBool(expo_jsi_runtime_handle runtime,
                       expo_jsi_value_handle value,
                       expo_jsi_error *error)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  expo_jsi_error innerError{};
  auto result = api->get_bool(runtime, value, &innerError);
  if (error != nullptr) {
    *error = countErrorRelease(testhost, innerError);
  } else if (innerError.release != nullptr) {
    innerError.release(innerError.release_context);
  }
  return result;
}

void countedReleaseValue(expo_jsi_runtime_handle runtime, expo_jsi_value_handle value)
{
  auto *testhost = runtimeFor(runtime);
  if (testhost != nullptr && value != nullptr) {
    testhost->counters.released_values++;
  }
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  api->release_value(runtime, value);
}

// Test-only selector for which call `pause_next_bridge_call` should block.
// Values are private to the testhost, distinct from
// expo_jsi_promise_settlement in expo_jsi.h.
enum class BridgeCallOperation : int32_t {
  AsValue = 1,
  Resolve = 2,
  Reject = 3,
  ScheduleTask = 4,
  CanExecuteSync = 5,
  ExecuteSync = 6,
  HostInvokeAsync = 7,
};

// The task call that runs on this thread. The bridge has one hook for all task
// calls, and the counted table entry that forwards to the bridge knows which
// call it is.
thread_local BridgeCallOperation currentTaskCall = BridgeCallOperation::ScheduleTask;

// RAII guard entered immediately before forwarding to the inner promise API, or
// from the task-call hook of the bridge or the fake React Native host, which have
// no promise handle.
// It blocks exactly one matching call until resumed, then always clears the
// gate's blocked/armed state and forwards any release the gate deferred for
// the same handle, on every exit path (success, inner-API error, or C++
// exception).
class BridgeCallGateGuard final {
public:
  BridgeCallGateGuard(expo_jsi_testhost_runtime_t &testhost,
                      BridgeCallOperation operation,
                      expo_jsi_promise_handle handle)
    : testhost_(testhost)
  {
    auto &gate = testhost_.bridgeCallGate;
    std::unique_lock<std::mutex> lock(gate.mutex);
    if (!gate.armed || gate.configuredOperation != static_cast<int32_t>(operation)) {
      return;
    }
    gate.armed = false;
    gate.blocked = true;
    gate.blockedHandle = handle;
    entered_ = true;
    gate.condition.notify_all();
    gate.condition.wait(lock, [&gate] { return gate.resumed; });
    gate.resumed = false;
  }

  ~BridgeCallGateGuard()
  {
    if (!entered_) {
      return;
    }
    auto &gate = testhost_.bridgeCallGate;
    expo_jsi_runtime_handle deferredRuntime = nullptr;
    expo_jsi_promise_handle deferredPromise = nullptr;
    {
      std::lock_guard<std::mutex> lock(gate.mutex);
      gate.blocked = false;
      gate.blockedHandle = nullptr;
      if (gate.hasDeferredRelease) {
        gate.hasDeferredRelease = false;
        deferredRuntime = gate.deferredReleaseRuntime;
        deferredPromise = gate.deferredReleasePromise;
        gate.deferredReleaseRuntime = nullptr;
        gate.deferredReleasePromise = nullptr;
      }
    }
    if (deferredPromise != nullptr) {
      const auto *api = testhost_.innerApi != nullptr ? testhost_.innerApi : expo::dotnet::api();
      api->release_promise(deferredRuntime, deferredPromise);
    }
  }

private:
  expo_jsi_testhost_runtime_t &testhost_;
  bool entered_ = false;
};

void countedReleasePromise(expo_jsi_runtime_handle runtime, expo_jsi_promise_handle promise)
{
  auto *testhost = runtimeFor(runtime);
  if (testhost != nullptr && promise != nullptr) {
    testhost->counters.released_promises++;
    try {
      if (testhost->connector == nullptr) {
        throw std::runtime_error("Runtime connector is destroyed.");
      }
      (void)testhost->connector->runtime();
    } catch (...) {
      testhost->counters.released_promises_off_runtime_thread++;
    }

    auto &gate = testhost->bridgeCallGate;
    std::lock_guard<std::mutex> lock(gate.mutex);
    if (gate.blocked && gate.blockedHandle == promise) {
      gate.hasDeferredRelease = true;
      gate.deferredReleaseRuntime = runtime;
      gate.deferredReleasePromise = promise;
      return;
    }
  }
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  api->release_promise(runtime, promise);
}

expo_jsi_value_result countedPromiseAsValue(expo_jsi_runtime_handle runtime,
                                            expo_jsi_promise_handle promise)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  if (testhost != nullptr) {
    BridgeCallGateGuard guard(*testhost, BridgeCallOperation::AsValue, promise);
    auto result = api->promise_as_value(runtime, promise);
    countCreatedValue(testhost, result);
    return result;
  }
  return api->promise_as_value(runtime, promise);
}

expo_jsi_error countedPromiseSettle(expo_jsi_runtime_handle runtime,
                                    expo_jsi_promise_handle promise,
                                    expo_jsi_promise_settlement settlement,
                                    expo_jsi_value_handle value)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  if (testhost != nullptr) {
    auto operation = settlement == EXPO_JSI_PROMISE_REJECT ? BridgeCallOperation::Reject
                                                           : BridgeCallOperation::Resolve;
    BridgeCallGateGuard guard(*testhost, operation, promise);
    return api->promise_settle(runtime, promise, settlement, value);
  }
  return api->promise_settle(runtime, promise, settlement, value);
}

struct CountedStringReleaseContext {
  expo_jsi_testhost_runtime_t *testhost;
  expo_jsi_release_string_fn release;
  void *releaseContext;
};

void countedReleaseString(void *releaseContext)
{
  auto *context = static_cast<CountedStringReleaseContext *>(releaseContext);
  if (context->testhost != nullptr) {
    context->testhost->counters.released_strings++;
  }
  if (context->release != nullptr) {
    context->release(context->releaseContext);
  }
  delete context;
}

expo_jsi_string_result countedGetString(expo_jsi_runtime_handle runtime,
                                        expo_jsi_value_handle value)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  auto result = api->get_string(runtime, value);
  if (result.ok == 0 || result.release == nullptr) {
    return result;
  }

  auto *context = new CountedStringReleaseContext{testhost, result.release, result.release_context};
  result.release_context = context;
  result.release = countedReleaseString;
  return result;
}

struct CountedTaskContext {
  expo_jsi_testhost_runtime_t *testhost;
  expo_jsi_task_callback_fn callback;
  void *taskContext;
  expo_jsi_release_task_context_fn release;
};

void countedTaskCallback(void *taskContext)
{
  auto *context = static_cast<CountedTaskContext *>(taskContext);
  if (context->callback != nullptr) {
    context->callback(context->taskContext);
  }
}

void countedReleaseTaskContext(void *taskContext)
{
  auto *context = static_cast<CountedTaskContext *>(taskContext);
  if (context->testhost != nullptr) {
    context->testhost->releasedTaskContexts++;
  }
  if (context->release != nullptr) {
    context->release(context->taskContext);
  }
  delete context;
}

expo_jsi_error countedScheduleTask(expo_jsi_runtime_handle runtime,
                                   expo_jsi_task_priority priority,
                                   expo_jsi_task_callback_fn callback,
                                   void *taskContext,
                                   expo_jsi_release_task_context_fn releaseTaskContext)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  auto *countedContext =
    new CountedTaskContext{testhost, callback, taskContext, releaseTaskContext};
  currentTaskCall = BridgeCallOperation::ScheduleTask;
  // runtime_schedule_task owns countedContext after this call, including error
  // paths where the inner ABI validates the runtime before queueing work.
  auto error = api->runtime_schedule_task(
    runtime, priority, countedTaskCallback, countedContext, countedReleaseTaskContext);
  return error;
}

void taskCallHook(expo_jsi_runtime_handle runtime)
{
  auto *testhost = runtimeFor(runtime);
  if (testhost != nullptr) {
    BridgeCallGateGuard guard(*testhost, currentTaskCall, nullptr);
  }
}

uint8_t countedCanExecuteSync(expo_jsi_runtime_handle runtime)
{
  auto *testhost = runtimeFor(runtime);
  if (testhost != nullptr && !testhost->syncExecutionSupported) {
    return 0;
  }
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  currentTaskCall = BridgeCallOperation::CanExecuteSync;
  return api->runtime_can_execute_sync(runtime);
}

expo_jsi_error countedExecuteSync(expo_jsi_runtime_handle runtime,
                                  expo_jsi_task_callback_fn callback,
                                  void *taskContext,
                                  expo_jsi_release_task_context_fn releaseTaskContext)
{
  auto *testhost = runtimeFor(runtime);
  if (testhost != nullptr) {
    testhost->syncExecuteCalls++;
  }
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  auto *countedContext =
    new CountedTaskContext{testhost, callback, taskContext, releaseTaskContext};
  currentTaskCall = BridgeCallOperation::ExecuteSync;
  // runtime_execute_sync owns countedContext after this call. In particular,
  // shutdown may release queued sync work before returning an error here.
  auto error = api->runtime_execute_sync(
    runtime, countedTaskCallback, countedContext, countedReleaseTaskContext);
  return error;
}

struct CountedNativeStateReleaseContext {
  expo_jsi_testhost_runtime_t *testhost;
  void *innerContext;
  expo_jsi_release_native_state_fn innerRelease;
};

void countedReleaseNativeState(void *releaseContext,
                               uint64_t typeId,
                               uint64_t registryId,
                               uint32_t generation)
{
  auto *context = static_cast<CountedNativeStateReleaseContext *>(releaseContext);
  if (context->testhost != nullptr) {
    context->testhost->counters.released_native_states++;
  }
  if (context->innerRelease != nullptr) {
    context->innerRelease(context->innerContext, typeId, registryId, generation);
  }
  delete context;
}

expo_jsi_error countedSetNativeState(expo_jsi_runtime_handle runtime,
                                     expo_jsi_value_handle object,
                                     expo_jsi_native_state_token token,
                                     void *releaseContext,
                                     expo_jsi_release_native_state_fn release)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  auto *countedContext = new CountedNativeStateReleaseContext{testhost, releaseContext, release};
  auto error =
    api->object_set_native_state(runtime, object, token, countedContext, countedReleaseNativeState);
  if (error.code != 0) {
    delete countedContext;
  }
  return error;
}

// Wrappers for the table entries that return a value handle, so tests can count
// the handles a call path creates. Each forwards unchanged and counts the result.
expo_jsi_value_result countedCreateString(expo_jsi_runtime_handle runtime,
                                          const uint8_t *data,
                                          int32_t length)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  auto result = api->create_string(runtime, data, length);
  countCreatedValue(testhost, result);
  return result;
}

expo_jsi_value_result countedCloneValue(expo_jsi_runtime_handle runtime,
                                        expo_jsi_value_handle value)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  auto result = api->clone_value(runtime, value);
  countCreatedValue(testhost, result);
  return result;
}

expo_jsi_value_result countedCreateError(expo_jsi_runtime_handle runtime,
                                         const uint8_t *message,
                                         int32_t messageLength)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  auto result = api->create_error(runtime, message, messageLength);
  countCreatedValue(testhost, result);
  return result;
}

expo_jsi_value_result countedGetGlobalObject(expo_jsi_runtime_handle runtime)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  auto result = api->get_global_object(runtime);
  countCreatedValue(testhost, result);
  return result;
}

expo_jsi_value_result countedCreateObject(expo_jsi_runtime_handle runtime)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  auto result = api->create_object(runtime);
  countCreatedValue(testhost, result);
  return result;
}

expo_jsi_value_result countedValueRetainAs(expo_jsi_runtime_handle runtime,
                                           expo_jsi_value_handle value,
                                           expo_jsi_value_expectation expectation)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  auto result = api->value_retain_as(runtime, value, expectation);
  countCreatedValue(testhost, result);
  return result;
}

expo_jsi_value_result countedCreateArray(expo_jsi_runtime_handle runtime, uint32_t length)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  auto result = api->create_array(runtime, length);
  countCreatedValue(testhost, result);
  return result;
}

expo_jsi_value_result countedArrayGetValueAtIndex(expo_jsi_runtime_handle runtime,
                                                  expo_jsi_value_handle array,
                                                  uint32_t index)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  auto result = api->array_get_value_at_index(runtime, array, index);
  countCreatedValue(testhost, result);
  return result;
}

expo_jsi_value_result countedObjectGetProperty(expo_jsi_runtime_handle runtime,
                                               expo_jsi_value_handle object,
                                               const char *name,
                                               int32_t nameLength)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  auto result = api->object_get_property(runtime, object, name, nameLength);
  countCreatedValue(testhost, result);
  return result;
}

expo_jsi_value_result countedFunctionCall(expo_jsi_runtime_handle runtime,
                                          expo_jsi_value_handle function,
                                          const expo_jsi_value_handle *arguments,
                                          uint32_t argumentCount)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  auto result = api->function_call(runtime, function, arguments, argumentCount);
  countCreatedValue(testhost, result);
  return result;
}

expo_jsi_value_result countedFunctionCallWithThis(expo_jsi_runtime_handle runtime,
                                                  expo_jsi_value_handle function,
                                                  expo_jsi_value_handle thisObject,
                                                  const expo_jsi_value_handle *arguments,
                                                  uint32_t argumentCount)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  auto result =
    api->function_call_with_this(runtime, function, thisObject, arguments, argumentCount);
  countCreatedValue(testhost, result);
  return result;
}

expo_jsi_value_result countedFunctionCallAsConstructor(expo_jsi_runtime_handle runtime,
                                                       expo_jsi_value_handle function,
                                                       const expo_jsi_value_handle *arguments,
                                                       uint32_t argumentCount)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  auto result = api->function_call_as_constructor(runtime, function, arguments, argumentCount);
  countCreatedValue(testhost, result);
  return result;
}

expo_jsi_value_result countedCreateHostFunction(
  expo_jsi_runtime_handle runtime,
  const char *name,
  int32_t nameLength,
  uint32_t length,
  const expo_jsi_signature *signature,
  expo_jsi_host_function_callback_fn callback,
  void *callbackContext,
  expo_jsi_release_callback_context_fn releaseCallbackContext)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  auto result = api->create_host_function(runtime,
                                          name,
                                          nameLength,
                                          length,
                                          signature,
                                          callback,
                                          callbackContext,
                                          releaseCallbackContext);
  countCreatedValue(testhost, result);
  return result;
}

expo_jsi_value_result countedCreateHostObject(
  expo_jsi_runtime_handle runtime,
  expo_jsi_host_object_get_fn get,
  expo_jsi_host_object_set_fn set,
  expo_jsi_host_object_get_property_names_fn getPropertyNames,
  void *callbackContext,
  expo_jsi_release_callback_context_fn releaseCallbackContext)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  auto result = api->create_host_object(
    runtime, get, set, getPropertyNames, callbackContext, releaseCallbackContext);
  countCreatedValue(testhost, result);
  return result;
}

expo_jsi_value_result countedCreateObjectWithPrototype(expo_jsi_runtime_handle runtime,
                                                       expo_jsi_value_handle prototype)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  auto result = api->create_object_with_prototype(runtime, prototype);
  countCreatedValue(testhost, result);
  return result;
}

expo_jsi_value_result countedCreateClass(expo_jsi_runtime_handle runtime,
                                         const char *name,
                                         int32_t nameLength)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  auto result = api->create_class(runtime, name, nameLength);
  countCreatedValue(testhost, result);
  return result;
}

expo_jsi_value_result countedCreateClassWithSuperclass(expo_jsi_runtime_handle runtime,
                                                       const char *name,
                                                       int32_t nameLength,
                                                       expo_jsi_value_handle superclass)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  auto result = api->create_class_with_superclass(runtime, name, nameLength, superclass);
  countCreatedValue(testhost, result);
  return result;
}

expo_jsi_value_result countedArrayBufferAsValue(expo_jsi_runtime_handle runtime,
                                                expo_jsi_array_buffer_handle arrayBuffer)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  auto result = api->array_buffer_as_value(runtime, arrayBuffer);
  countCreatedValue(testhost, result);
  return result;
}

expo_jsi_value_result countedMutableBufferAsValue(expo_jsi_runtime_handle runtime,
                                                  expo_jsi_mutable_buffer_handle mutableBuffer)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  auto result = api->mutable_buffer_as_value(runtime, mutableBuffer);
  countCreatedValue(testhost, result);
  return result;
}

expo_jsi_value_result countedCopiedMutableBufferAsValue(
  expo_jsi_runtime_handle runtime, expo_jsi_mutable_buffer_handle mutableBuffer)
{
  auto result = expo::dotnet::copyMutableBufferAsValueForTesting(runtime, mutableBuffer);
  countCreatedValue(runtimeFor(runtime), result);
  return result;
}

expo_jsi_weak_object_lock_result countedWeakObjectLock(expo_jsi_runtime_handle runtime,
                                                       expo_jsi_weak_object_handle weakObject)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  auto result = api->weak_object_lock(runtime, weakObject);
  // The lock result carries its value handle next to a found flag instead of in a value result.
  if (result.found != 0) {
    countCreatedValue(testhost, expo_jsi_value_result{result.ok, result.value, result.error});
  }
  return result;
}

// @ref docs/specs/hermes-testhost.md "External Memory Pressure Observation"
expo_jsi_error countedSetExternalMemoryPressure(expo_jsi_runtime_handle runtime,
                                                expo_jsi_value_handle object,
                                                uint64_t amount)
{
  auto *testhost = runtimeFor(runtime);
  if (testhost != nullptr) {
    testhost->counters.external_memory_pressure_calls++;
    testhost->counters.external_memory_pressure_last_amount = amount;
  }
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  return api->object_set_external_memory_pressure(runtime, object, amount);
}

void countFieldsError(expo_jsi_testhost_runtime_t *testhost, expo_jsi_error *error)
{
  if (error != nullptr) {
    *error = countErrorRelease(testhost, *error);
  }
}

// Counts the handle that the read put in its last slot.
uint32_t countedReadFields(expo_jsi_runtime_handle runtime,
                           expo_jsi_value_handle object,
                           uint32_t schemaId,
                           uint32_t firstField,
                           expo_jsi_slot *slots,
                           uint32_t slotCount,
                           uint8_t *text,
                           uint32_t textCapacity,
                           uint32_t *nextField,
                           expo_jsi_error *error)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  const auto status = api->object_read_fields(
    runtime, object, schemaId, firstField, slots, slotCount, text, textCapacity, nextField, error);
  countFieldsError(testhost, error);
  if (status == EXPO_JSI_FIELDS_OK) {
    const auto &last = slots[*nextField - firstField - 1];
    if (last.tag == EXPO_JSI_SLOT_VALUE) {
      countCreatedValue(testhost, expo_jsi_value_result{1, last.as.value, makeOk()});
    }
  }
  return status;
}

uint32_t countedWriteFields(expo_jsi_runtime_handle runtime,
                            expo_jsi_value_handle *object,
                            uint32_t schemaId,
                            uint32_t firstField,
                            const expo_jsi_slot *slots,
                            uint32_t slotCount,
                            uint32_t *nextField,
                            expo_jsi_error *error)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  const auto creates = object != nullptr && *object == nullptr;
  const auto status = api->object_write_fields(
    runtime, object, schemaId, firstField, slots, slotCount, nextField, error);
  countFieldsError(testhost, error);
  if (creates && status == EXPO_JSI_FIELDS_OK) {
    countCreatedValue(testhost, expo_jsi_value_result{1, *object, makeOk()});
  }
  return status;
}

uint32_t countedReadNumbers(expo_jsi_runtime_handle runtime,
                            expo_jsi_value_handle array,
                            uint32_t firstIndex,
                            const expo_jsi_number_range *range,
                            double *values,
                            uint32_t count,
                            uint32_t *outCount,
                            expo_jsi_value_handle *outValue,
                            expo_jsi_error *error)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  const auto status = api->array_read_numbers(
    runtime, array, firstIndex, range, values, count, outCount, outValue, error);
  countFieldsError(testhost, error);
  if (status == EXPO_JSI_FIELDS_OK) {
    countCreatedValue(testhost, expo_jsi_value_result{1, *outValue, makeOk()});
  }
  return status;
}

uint32_t countedCreateArrayFromNumbers(expo_jsi_runtime_handle runtime,
                                       const double *values,
                                       uint32_t count,
                                       expo_jsi_value_handle *outArray,
                                       expo_jsi_error *error)
{
  auto *testhost = runtimeFor(runtime);
  const auto *api = testhost != nullptr ? testhost->innerApi : expo::dotnet::api();
  const auto status = api->array_create_from_numbers(runtime, values, count, outArray, error);
  countFieldsError(testhost, error);
  if (status == EXPO_JSI_FIELDS_OK) {
    countCreatedValue(testhost, expo_jsi_value_result{1, *outArray, makeOk()});
  }
  return status;
}

// @ref docs/specs/hermes-testhost.md "No-Batch Entries Test Switch"
uint32_t unavailableReadFields(expo_jsi_runtime_handle,
                               expo_jsi_value_handle,
                               uint32_t,
                               uint32_t,
                               expo_jsi_slot *,
                               uint32_t,
                               uint8_t *,
                               uint32_t,
                               uint32_t *,
                               expo_jsi_error *)
{
  return EXPO_JSI_FIELDS_UNAVAILABLE;
}

uint32_t unavailableWriteFields(expo_jsi_runtime_handle,
                                expo_jsi_value_handle *,
                                uint32_t,
                                uint32_t,
                                const expo_jsi_slot *,
                                uint32_t,
                                uint32_t *,
                                expo_jsi_error *)
{
  return EXPO_JSI_FIELDS_UNAVAILABLE;
}

uint32_t unavailableReadNumbers(expo_jsi_runtime_handle,
                                expo_jsi_value_handle,
                                uint32_t,
                                const expo_jsi_number_range *,
                                double *,
                                uint32_t,
                                uint32_t *,
                                expo_jsi_value_handle *,
                                expo_jsi_error *)
{
  return EXPO_JSI_FIELDS_UNAVAILABLE;
}

uint32_t unavailableCreateArrayFromNumbers(
  expo_jsi_runtime_handle, const double *, uint32_t, expo_jsi_value_handle *, expo_jsi_error *)
{
  return EXPO_JSI_FIELDS_UNAVAILABLE;
}

bool batchEntriesAreOff()
{
  const auto *value = std::getenv("EXPO_JSI_TESTHOST_NO_BATCH_ENTRIES");
  return value != nullptr && std::strcmp(value, "1") == 0;
}

void setBatchEntries(expo_jsi_testhost_runtime_t &runtime, bool available)
{
  runtime.countedApi.object_read_fields = available ? countedReadFields : unavailableReadFields;
  runtime.countedApi.object_write_fields = available ? countedWriteFields : unavailableWriteFields;
  runtime.countedApi.array_read_numbers = available ? countedReadNumbers : unavailableReadNumbers;
  runtime.countedApi.array_create_from_numbers =
    available ? countedCreateArrayFromNumbers : unavailableCreateArrayFromNumbers;
}

const expo_jsi_api *makeCountedApi(expo_jsi_testhost_runtime_t &runtime)
{
  runtime.innerApi = expo::dotnet::api();
  runtime.countedApi = *runtime.innerApi;
  runtime.countedApi.create_number = countedCreateNumber;
  runtime.countedApi.create_bool = countedCreateBool;
  runtime.countedApi.create_primitive_value = countedCreatePrimitiveValue;
  runtime.countedApi.get_bool = countedGetBool;
  runtime.countedApi.release_value = countedReleaseValue;
  runtime.countedApi.release_promise = countedReleasePromise;
  runtime.countedApi.promise_as_value = countedPromiseAsValue;
  runtime.countedApi.promise_settle = countedPromiseSettle;
  runtime.countedApi.get_string = countedGetString;
  runtime.countedApi.runtime_schedule_task = countedScheduleTask;
  runtime.countedApi.runtime_can_execute_sync = countedCanExecuteSync;
  runtime.countedApi.runtime_execute_sync = countedExecuteSync;
  runtime.countedApi.object_set_native_state = countedSetNativeState;
  runtime.countedApi.create_string = countedCreateString;
  runtime.countedApi.clone_value = countedCloneValue;
  runtime.countedApi.create_error = countedCreateError;
  runtime.countedApi.get_global_object = countedGetGlobalObject;
  runtime.countedApi.create_object = countedCreateObject;
  runtime.countedApi.value_retain_as = countedValueRetainAs;
  runtime.countedApi.create_array = countedCreateArray;
  runtime.countedApi.array_get_value_at_index = countedArrayGetValueAtIndex;
  runtime.countedApi.object_get_property = countedObjectGetProperty;
  runtime.countedApi.function_call = countedFunctionCall;
  runtime.countedApi.function_call_with_this = countedFunctionCallWithThis;
  runtime.countedApi.function_call_as_constructor = countedFunctionCallAsConstructor;
  runtime.countedApi.create_host_function = countedCreateHostFunction;
  runtime.countedApi.create_host_object = countedCreateHostObject;
  runtime.countedApi.create_object_with_prototype = countedCreateObjectWithPrototype;
  runtime.countedApi.create_class = countedCreateClass;
  runtime.countedApi.create_class_with_superclass = countedCreateClassWithSuperclass;
  runtime.countedApi.array_buffer_as_value = countedArrayBufferAsValue;
  runtime.countedApi.mutable_buffer_as_value = countedMutableBufferAsValue;
  runtime.countedApi.weak_object_lock = countedWeakObjectLock;
  runtime.countedApi.object_set_external_memory_pressure = countedSetExternalMemoryPressure;
  setBatchEntries(runtime, !batchEntriesAreOff());
  expo::dotnet::testhost::wrapCopiedAbiEntries(runtime.countedApi);
  return &runtime.countedApi;
}

// For every control that uses the connector. A test can destroy only the
// connector and keep the testhost.
expo_jsi_testhost_runtime_t *testhostWithConnector(expo_jsi_testhost_runtime_handle testhost)
{
  return testhost != nullptr && testhost->connector != nullptr ? testhost : nullptr;
}

// After the bridge handle is released. Keeps its final counters for the test.
void forgetBridgeRuntimeHandle(expo_jsi_testhost_runtime_t &testhost,
                               const expo::dotnet::RuntimeLongLivedCounters &longLived)
{
  unregisterRuntimeForCounters(testhost.runtime);
  testhost.counters.long_lived_array_buffers_released = longLived.arrayBuffersReleased;
  testhost.counters.long_lived_array_buffers_abandoned = longLived.arrayBuffersAbandoned;
  testhost.counters.long_lived_weak_objects_released = longLived.weakObjectsReleased;
  testhost.counters.long_lived_weak_objects_abandoned = longLived.weakObjectsAbandoned;
  testhost.counters.long_lived_promises_released = longLived.promisesReleased;
  testhost.counters.long_lived_promises_abandoned = longLived.promisesAbandoned;
  testhost.counters.long_lived_objects_remaining = longLived.remaining;
  testhost.counters.owned_values_swept = longLived.ownedValuesSwept;
  testhost.counters.owned_values_abandoned = longLived.ownedValuesAbandoned;
  testhost.counters.owned_values_tracked = longLived.ownedValuesTracked;
  testhost.counters.locked_runtime_accesses = longLived.lockedAccesses;
  testhost.counters.release_drain_visits = longLived.drainVisits;
  testhost.counters.property_names_created = longLived.propertyNamesCreated;
  testhost.counters.property_names_destroyed = longLived.propertyNamesDestroyed;
  testhost.counters.property_name_tables_released = longLived.propertyNameTablesReleased;
  testhost.counters.property_name_tables_abandoned = longLived.propertyNameTablesAbandoned;
  testhost.runtime = nullptr;
}

void createReactNativeConnector(expo_jsi_testhost_runtime_t &testhost)
{
  jsi::Runtime *runtime = nullptr;
  auto scheduler = testhost.connector->runtimeExecutor();
  scheduler->executeSync([&runtime](jsi::Runtime &borrowed) { runtime = &borrowed; });

  auto host = std::make_shared<FakeReactNativeHost>();
  host->asyncCallHook = [&testhost] {
    BridgeCallGateGuard guard(testhost, BridgeCallOperation::HostInvokeAsync, nullptr);
  };
  testhost.reactNativeConnector = std::make_unique<expo::dotnet::ReactNativeRuntimeConnector>(
    *runtime, std::make_shared<FakeCallInvoker>(scheduler, host));
  host->connectorExecutor = testhost.reactNativeConnector->runtimeExecutor();
  testhost.reactNativeHost = std::move(host);
}

void installQueueMicrotask(expo_jsi_testhost_runtime_t &testhost)
{
  testhost.connector->runtimeExecutor()->executeSync([](jsi::Runtime &runtime) {
    auto queueMicrotask = jsi::Function::createFromHostFunction(
      runtime,
      jsi::PropNameID::forAscii(runtime, "queueMicrotask"),
      1,
      [](jsi::Runtime &runtime, const jsi::Value &, const jsi::Value *arguments, size_t count)
        -> jsi::Value {
        if (count < 1 || !arguments[0].isObject()) {
          throw jsi::JSError(runtime, "queueMicrotask expects a function.");
        }

        auto callbackObject = arguments[0].asObject(runtime);
        if (!callbackObject.isFunction(runtime)) {
          throw jsi::JSError(runtime, "queueMicrotask expects a function.");
        }

        runtime.queueMicrotask(callbackObject.asFunction(runtime));
        return jsi::Value::undefined();
      });

    runtime.global().setProperty(runtime, "queueMicrotask", queueMicrotask);
  });
}

expo_jsi_testhost_create_result createTesthostRuntime(bool reactNative)
{
  try {
    auto *testhost = new expo_jsi_testhost_runtime_t();
    expo::dotnet::setTaskCallHookForTesting(taskCallHook);
    if (reactNative) {
      createReactNativeConnector(*testhost);
      testhost->runtime =
        expo::dotnet::createReactNativeRuntimeHandle(*testhost->reactNativeConnector);
    } else {
      testhost->runtime = expo::dotnet::createRuntimeHandle(*testhost->connector);
    }
    if (testhost->runtime == nullptr) {
      delete testhost;
      return expo_jsi_testhost_create_result{
        0,
        nullptr,
        nullptr,
        nullptr,
        makeError(1, "Failed to create runtime handle."),
      };
    }

    registerRuntimeForCounters(*testhost);
    installQueueMicrotask(*testhost);
    return expo_jsi_testhost_create_result{
      1,
      makeCountedApi(*testhost),
      testhost->runtime,
      testhost,
      makeOk(),
    };
  } catch (const std::exception &error) {
    return expo_jsi_testhost_create_result{
      0,
      nullptr,
      nullptr,
      nullptr,
      makeError(2, error.what()),
    };
  } catch (...) {
    return expo_jsi_testhost_create_result{
      0,
      nullptr,
      nullptr,
      nullptr,
      makeError(3, "Unknown native exception while creating testhost runtime."),
    };
  }
}

} // namespace

extern "C" expo_jsi_testhost_create_result expo_jsi_testhost_create_runtime(void)
{
  return createTesthostRuntime(false);
}

extern "C" expo_jsi_testhost_create_result expo_jsi_testhost_create_react_native_runtime(void)
{
  return createTesthostRuntime(true);
}

extern "C" expo_jsi_testhost_react_native_report expo_jsi_testhost_get_react_native_report(
  expo_jsi_testhost_runtime_handle testhostRuntime)
{
  auto *testhost = static_cast<expo_jsi_testhost_runtime_t *>(testhostRuntime);
  if (testhost == nullptr || testhost->reactNativeHost == nullptr) {
    return {};
  }
  return expo_jsi_testhost_react_native_report{
    testhost->reactNativeHost->fatalErrors,
    testhost->reactNativeHost->callInvokersDestroyedUnderLock,
    testhost->reactNativeHost->syncCalls,
  };
}

extern "C" void expo_jsi_testhost_stop_react_native_queue(
  expo_jsi_testhost_runtime_handle testhostRuntime)
{
  auto *testhost = static_cast<expo_jsi_testhost_runtime_t *>(testhostRuntime);
  if (testhost != nullptr && testhost->reactNativeHost != nullptr) {
    testhost->reactNativeHost->stopQueue();
  }
}

extern "C" void expo_jsi_testhost_end_react_native_runtime(
  expo_jsi_testhost_runtime_handle testhostRuntime,
  void *managedContext,
  void (*teardownManagedContext)(void *))
{
  auto *testhost = static_cast<expo_jsi_testhost_runtime_t *>(testhostRuntime);
  if (testhost == nullptr) {
    return;
  }
  std::lock_guard<std::mutex> lock(testhost->reactNativeEndMutex);
  if (testhost->reactNativeConnector == nullptr) {
    return;
  }
  expo::dotnet::endReactNativeRuntime(std::move(testhost->reactNativeConnector),
                                      testhost->runtime,
                                      managedContext,
                                      teardownManagedContext);
  // A released handle stays readable, so its final counters are still there.
  forgetBridgeRuntimeHandle(*testhost,
                            expo::dotnet::getRuntimeLongLivedCounters(testhost->runtime));
}

extern "C" expo_jsi_error expo_jsi_testhost_execute_throwing_work(
  expo_jsi_testhost_runtime_handle testhostRuntime, uint8_t javascriptError)
{
  auto *testhost = static_cast<expo_jsi_testhost_runtime_t *>(testhostRuntime);
  if (testhost == nullptr || testhost->reactNativeConnector == nullptr) {
    return makeError(31, "Testhost runtime has no React Native connector.");
  }

  try {
    testhost->reactNativeConnector->runtimeExecutor()->executeSync(
      [javascriptError](jsi::Runtime &runtime) {
        if (javascriptError != 0) {
          throw jsi::JSError(runtime, "The work failed.");
        }
        throw std::runtime_error("The work failed.");
      });
    return makeOk();
  } catch (const jsi::JSError &) {
    return makeError(32, "A jsi::JSError left the access to the runtime.");
  } catch (const std::exception &error) {
    return makeError(33, error.what());
  } catch (...) {
    return makeError(34, "Unknown native exception while executing throwing work.");
  }
}

extern "C" expo_jsi_value_result expo_jsi_testhost_evaluate_script(
  expo_jsi_testhost_runtime_handle testhostRuntime,
  const uint8_t *source,
  int32_t sourceLength,
  const uint8_t *sourceUrl,
  int32_t sourceUrlLength)
{
  auto *testhost = testhostWithConnector(testhostRuntime);
  if (testhost == nullptr || source == nullptr || sourceLength < 0) {
    return makeErrorResult(4, "Invalid evaluate_script arguments.");
  }
  if (sourceUrlLength < 0 || (sourceUrl == nullptr && sourceUrlLength > 0)) {
    return makeErrorResult(5, "Invalid evaluate_script source URL.");
  }
  // createOwnedValueHandle dereferences the bridge runtime handle, which
  // release_bridge_runtime_handle clears.
  if (testhost->runtime == nullptr) {
    return makeErrorResult(9, "Runtime handle is released.");
  }

  try {
    auto script =
      std::string(reinterpret_cast<const char *>(source), static_cast<size_t>(sourceLength));
    auto url = sourceUrl == nullptr || sourceUrlLength == 0
                 ? std::string("expo-jsi-test.js")
                 : std::string(reinterpret_cast<const char *>(sourceUrl),
                               static_cast<size_t>(sourceUrlLength));

    expo_jsi_value_result result{};
    testhost->connector->runtimeExecutor()->executeSync([&](jsi::Runtime &runtime) {
      auto value = runtime.evaluateJavaScript(std::make_unique<jsi::StringBuffer>(script), url);
      result = expo_jsi_value_result{
        1,
        expo::dotnet::createOwnedValueHandle(testhost->runtime, std::move(value)),
        makeOk(),
      };
      countCreatedValue(testhost, result);
    });
    return result;
  } catch (const jsi::JSError &error) {
    return makeErrorResult(6, error.what());
  } catch (const std::exception &error) {
    return makeErrorResult(7, error.what());
  } catch (...) {
    return makeErrorResult(8, "Unknown native exception while evaluating script.");
  }
}

extern "C" expo_jsi_testhost_counters expo_jsi_testhost_get_counters(
  expo_jsi_testhost_runtime_handle testhostRuntime)
{
  auto *testhost = static_cast<expo_jsi_testhost_runtime_t *>(testhostRuntime);
  if (testhost == nullptr) {
    return {};
  }
  auto counters = testhost->counters;
  counters.released_task_contexts = testhost->releasedTaskContexts;
  counters.sync_execute_calls = testhost->syncExecuteCalls;
  counters.abi_calls = expo::dotnet::testhost::abiCallCount();
  if (testhost->runtime != nullptr) {
    auto longLived = expo::dotnet::getRuntimeLongLivedCounters(testhost->runtime);
    counters.long_lived_array_buffers_released = longLived.arrayBuffersReleased;
    counters.long_lived_array_buffers_abandoned = longLived.arrayBuffersAbandoned;
    counters.long_lived_weak_objects_released = longLived.weakObjectsReleased;
    counters.long_lived_weak_objects_abandoned = longLived.weakObjectsAbandoned;
    counters.long_lived_promises_released = longLived.promisesReleased;
    counters.long_lived_promises_abandoned = longLived.promisesAbandoned;
    counters.long_lived_objects_remaining = longLived.remaining;
    counters.owned_values_swept = longLived.ownedValuesSwept;
    counters.owned_values_abandoned = longLived.ownedValuesAbandoned;
    counters.owned_values_tracked = longLived.ownedValuesTracked;
    counters.locked_runtime_accesses = longLived.lockedAccesses;
    counters.release_drain_visits = longLived.drainVisits;
    counters.property_names_created = longLived.propertyNamesCreated;
    counters.property_names_destroyed = longLived.propertyNamesDestroyed;
    counters.property_name_tables_released = longLived.propertyNameTablesReleased;
    counters.property_name_tables_abandoned = longLived.propertyNameTablesAbandoned;
  }
  return counters;
}

extern "C" void expo_jsi_testhost_reset_counters(expo_jsi_testhost_runtime_handle testhostRuntime)
{
  auto *testhost = static_cast<expo_jsi_testhost_runtime_t *>(testhostRuntime);
  if (testhost != nullptr) {
    testhost->counters = expo_jsi_testhost_counters{};
    testhost->releasedTaskContexts = 0;
    testhost->syncExecuteCalls = 0;
    expo::dotnet::testhost::resetAbiCallCount();
    expo::dotnet::resetRuntimeLongLivedCounters(testhost->runtime);
  }
}

extern "C" void expo_jsi_testhost_set_abi_call_counting(
  expo_jsi_testhost_runtime_handle testhostRuntime, uint8_t enabled)
{
  auto *testhost = static_cast<expo_jsi_testhost_runtime_t *>(testhostRuntime);
  if (testhost == nullptr) {
    return;
  }
  if (enabled != 0) {
    expo::dotnet::testhost::startAbiCallCounting(testhost->countedApi);
  } else {
    expo::dotnet::testhost::stopAbiCallCounting(testhost->countedApi);
  }
}

extern "C" void expo_jsi_testhost_drain_tasks(expo_jsi_testhost_runtime_handle testhostRuntime)
{
  auto error = expo_jsi_testhost_wait_until_idle(testhostRuntime);
  if (error.release != nullptr) {
    error.release(error.release_context);
  }
}

extern "C" expo_jsi_error expo_jsi_testhost_wait_until_idle(
  expo_jsi_testhost_runtime_handle testhostRuntime)
{
  auto *testhost = testhostWithConnector(testhostRuntime);
  if (testhost == nullptr) {
    return makeError(9, "Testhost runtime or its connector is null.");
  }
  try {
    testhost->connector->waitUntilIdle();
    return makeOk();
  } catch (const std::exception &ex) {
    return makeError(10, ex.what());
  } catch (...) {
    return makeError(11, "Unknown native exception while waiting for Hermes runtime idle.");
  }
}

extern "C" expo_jsi_error expo_jsi_testhost_collect_garbage(
  expo_jsi_testhost_runtime_handle testhostRuntime)
{
  auto *testhost = testhostWithConnector(testhostRuntime);
  if (testhost == nullptr) {
    return makeError(20, "Testhost runtime or its connector is null.");
  }

  try {
    testhost->connector->runtimeExecutor()->executeSync(
      [](jsi::Runtime &runtime) { runtime.instrumentation().collectGarbage("expo-jsi-testhost"); });
    return makeOk();
  } catch (const jsi::JSError &error) {
    return makeError(21, error.what());
  } catch (const std::exception &error) {
    return makeError(22, error.what());
  } catch (...) {
    return makeError(23, "Unknown native exception while collecting Hermes garbage.");
  }
}

extern "C" expo_jsi_error expo_jsi_testhost_get_external_memory_bytes(
  expo_jsi_testhost_runtime_handle testhostRuntime, uint64_t *bytes)
{
  auto *testhost = testhostWithConnector(testhostRuntime);
  if (testhost == nullptr || bytes == nullptr) {
    return makeError(26, "Testhost runtime or output is null.");
  }

  try {
    std::optional<int64_t> externalBytes;
    testhost->connector->runtimeExecutor()->executeSync([&externalBytes](jsi::Runtime &runtime) {
      auto info = runtime.instrumentation().getHeapInfo(false);
      auto entry = info.find("hermes_externalBytes");
      if (entry != info.end()) {
        externalBytes = entry->second;
      }
    });
    if (!externalBytes.has_value() || *externalBytes < 0) {
      return makeError(27, "Hermes heap information has no external byte count.");
    }
    *bytes = static_cast<uint64_t>(*externalBytes);
    return makeOk();
  } catch (const jsi::JSError &error) {
    return makeError(28, error.what());
  } catch (const std::exception &error) {
    return makeError(29, error.what());
  } catch (...) {
    return makeError(30, "Unknown native exception while reading Hermes heap information.");
  }
}

extern "C" uint8_t expo_jsi_testhost_is_optimized_build(void)
{
#ifdef NDEBUG
  return 1;
#else
  return 0;
#endif
}

extern "C" expo_jsi_error expo_jsi_testhost_install_benchmark_controls(
  expo_jsi_testhost_runtime_handle testhostRuntime)
{
  auto *testhost = testhostWithConnector(testhostRuntime);
  if (testhost == nullptr) {
    return makeError(20, "Testhost runtime or its connector is null.");
  }

  try {
    testhost->connector->runtimeExecutor()->executeSync(
      [](jsi::Runtime &runtime) { installBenchmarkControls(runtime); });
    return makeOk();
  } catch (const jsi::JSError &error) {
    return makeError(21, error.what());
  } catch (const std::exception &error) {
    return makeError(22, error.what());
  } catch (...) {
    return makeError(23, "Unknown native exception while installing benchmark controls.");
  }
}

extern "C" void expo_jsi_testhost_pause_runtime_executor(
  expo_jsi_testhost_runtime_handle testhostRuntime)
{
  auto *testhost = testhostWithConnector(testhostRuntime);
  if (testhost != nullptr) {
    expo::dotnet::HermesConsoleRuntimeTestControl::pause(*testhost->connector);
  }
}

extern "C" void expo_jsi_testhost_resume_runtime_executor(
  expo_jsi_testhost_runtime_handle testhostRuntime)
{
  auto *testhost = testhostWithConnector(testhostRuntime);
  if (testhost != nullptr) {
    expo::dotnet::HermesConsoleRuntimeTestControl::resume(*testhost->connector);
  }
}

extern "C" void expo_jsi_testhost_drop_next_runtime_task(
  expo_jsi_testhost_runtime_handle testhostRuntime, int32_t priority)
{
  auto *testhost = testhostWithConnector(testhostRuntime);
  auto taskPriority = testPriority(priority);
  if (testhost != nullptr && taskPriority.has_value()) {
    expo::dotnet::HermesConsoleRuntimeTestControl::dropNextTask(*testhost->connector,
                                                                *taskPriority);
  }
}

extern "C" expo_jsi_error expo_jsi_testhost_wait_until_runtime_task_queued(
  expo_jsi_testhost_runtime_handle testhostRuntime, int32_t priority)
{
  auto *testhost = testhostWithConnector(testhostRuntime);
  auto taskPriority = testPriority(priority);
  if (testhost == nullptr || !taskPriority.has_value()) {
    return makeError(12, "Invalid runtime task priority or testhost runtime.");
  }
  if (!expo::dotnet::HermesConsoleRuntimeTestControl::waitUntilTaskQueued(*testhost->connector,
                                                                          *taskPriority)) {
    return makeError(13, "No runtime task was queued before the time limit or the executor stop.");
  }
  return makeOk();
}

extern "C" expo_jsi_error expo_jsi_testhost_wait_until_runtime_tasks_queued(
  expo_jsi_testhost_runtime_handle testhostRuntime, int32_t priority, int32_t count)
{
  auto *testhost = testhostWithConnector(testhostRuntime);
  auto taskPriority = testPriority(priority);
  if (testhost == nullptr || !taskPriority.has_value() || count < 0) {
    return makeError(18, "Invalid runtime task count, priority, or testhost runtime.");
  }
  if (!expo::dotnet::HermesConsoleRuntimeTestControl::waitUntilTaskCount(
        *testhost->connector, *taskPriority, static_cast<size_t>(count))) {
    return makeError(
      19, "Too few runtime tasks were queued before the time limit or the executor stop.");
  }
  return makeOk();
}

extern "C" expo_jsi_error expo_jsi_testhost_drop_queued_runtime_task(
  expo_jsi_testhost_runtime_handle testhostRuntime, int32_t priority)
{
  auto *testhost = testhostWithConnector(testhostRuntime);
  auto taskPriority = testPriority(priority);
  if (testhost == nullptr || !taskPriority.has_value()) {
    return makeError(14, "Invalid runtime task priority or testhost runtime.");
  }
  if (!expo::dotnet::HermesConsoleRuntimeTestControl::dropQueuedTask(*testhost->connector,
                                                                     *taskPriority)) {
    return makeError(15, "No queued runtime task matched the requested priority.");
  }
  return makeOk();
}

extern "C" void expo_jsi_testhost_set_sync_execution_supported(
  expo_jsi_testhost_runtime_handle testhostRuntime, uint8_t supported)
{
  auto *testhost = static_cast<expo_jsi_testhost_runtime_t *>(testhostRuntime);
  if (testhost != nullptr) {
    testhost->syncExecutionSupported = supported != 0;
  }
}

extern "C" void expo_jsi_testhost_invalidate_runtime(
  expo_jsi_testhost_runtime_handle testhostRuntime)
{
  auto *testhost = testhostWithConnector(testhostRuntime);
  if (testhost == nullptr) {
    return;
  }
  if (testhost->reactNativeHost == nullptr) {
    testhost->connector->invalidate();
  } else if (testhost->reactNativeConnector != nullptr) {
    testhost->reactNativeConnector->invalidate();
  } else {
    testhost->connector->invalidate();
  }
}

extern "C" void expo_jsi_testhost_destroy_connector(
  expo_jsi_testhost_runtime_handle testhostRuntime)
{
  auto *testhost = static_cast<expo_jsi_testhost_runtime_t *>(testhostRuntime);
  if (testhost == nullptr) {
    return;
  }
  if (testhost->reactNativeHost == nullptr) {
    testhost->connector.reset();
  } else {
    testhost->reactNativeConnector.reset();
  }
}

extern "C" void expo_jsi_testhost_set_value_read_hook(void (*hook)(void))
{
  expo::dotnet::valueReadHookForTesting.store(hook, std::memory_order_release);
}

extern "C" void expo_jsi_testhost_set_batch_entries(
  expo_jsi_testhost_runtime_handle testhostRuntime, uint8_t available)
{
  auto *testhost = static_cast<expo_jsi_testhost_runtime_t *>(testhostRuntime);
  if (testhost != nullptr) {
    setBatchEntries(*testhost, available != 0);
  }
}

extern "C" uint8_t expo_jsi_testhost_property_names_outlive_state(uint8_t reactNative)
{
  const auto schema = expo::dotnet::RecordSchemaRegistry::shared().add(
    {{"x", EXPO_JSI_SLOT_NUMBER, false, false, std::nullopt}});
  expo_jsi_testhost_runtime_t testhost;
  if (reactNative != 0) {
    createReactNativeConnector(testhost);
  }
  auto state = reactNative != 0 ? expo::dotnet::RuntimeState::create(*testhost.reactNativeConnector)
                                : expo::dotnet::RuntimeState::create(*testhost.connector);
  std::weak_ptr<const expo::dotnet::RecordNames> names;
  testhost.connector->runtimeExecutor()->executeSync(
    [&](jsi::Runtime &runtime) { names = state->recordNames(runtime, schema); });

  // The order of endReactNativeRuntime(). The Hermes connector is still valid in the preparation.
  if (reactNative != 0) {
    testhost.reactNativeConnector->invalidate();
  }
  state->prepareForInvalidation();
  testhost.reactNativeConnector.reset();
  testhost.connector->invalidate();
  testhost.connector.reset();
  state.reset();
  return names.expired() ? 0 : 1;
}

extern "C" void expo_jsi_testhost_prepare_runtime_for_invalidation(
  expo_jsi_testhost_runtime_handle testhostRuntime)
{
  auto *testhost = static_cast<expo_jsi_testhost_runtime_t *>(testhostRuntime);
  if (testhost != nullptr) {
    expo::dotnet::prepareRuntimeHandleForInvalidation(testhost->runtime);
  }
}

extern "C" void expo_jsi_testhost_fail_next_promise_handle_allocation(
  expo_jsi_testhost_runtime_handle testhostRuntime)
{
  if (testhostRuntime != nullptr) {
    expo::dotnet::failNextPromiseHandleAllocationForTesting();
  }
}

extern "C" void expo_jsi_testhost_pause_next_long_lived_registration(
  expo_jsi_testhost_runtime_handle testhostRuntime)
{
  auto *testhost = static_cast<expo_jsi_testhost_runtime_t *>(testhostRuntime);
  if (testhost != nullptr) {
    expo::dotnet::pauseNextLongLivedRegistrationForTesting(testhost->runtime);
  }
}

extern "C" expo_jsi_error expo_jsi_testhost_wait_until_long_lived_registration_paused(
  expo_jsi_testhost_runtime_handle testhostRuntime)
{
  auto *testhost = static_cast<expo_jsi_testhost_runtime_t *>(testhostRuntime);
  if (testhost == nullptr ||
      !expo::dotnet::waitUntilLongLivedRegistrationPausedForTesting(testhost->runtime)) {
    return makeError(21, "Long-lived registration did not pause.");
  }
  return makeOk();
}

extern "C" void expo_jsi_testhost_resume_long_lived_registration(
  expo_jsi_testhost_runtime_handle testhostRuntime)
{
  auto *testhost = static_cast<expo_jsi_testhost_runtime_t *>(testhostRuntime);
  if (testhost != nullptr) {
    expo::dotnet::resumeLongLivedRegistrationForTesting(testhost->runtime);
  }
}

extern "C" void expo_jsi_testhost_invalidate_bridge_runtime_state_without_deleting_handle(
  expo_jsi_testhost_runtime_handle testhostRuntime)
{
  auto *testhost = static_cast<expo_jsi_testhost_runtime_t *>(testhostRuntime);
  if (testhost != nullptr) {
    expo::dotnet::invalidateRuntimeStateWithoutDeletingHandleForTesting(testhost->runtime);
  }
}

extern "C" void expo_jsi_testhost_pause_next_bridge_call(
  expo_jsi_testhost_runtime_handle testhostRuntime, int32_t operation)
{
  auto *testhost = static_cast<expo_jsi_testhost_runtime_t *>(testhostRuntime);
  if (testhost == nullptr) {
    return;
  }
  auto &gate = testhost->bridgeCallGate;
  std::lock_guard<std::mutex> lock(gate.mutex);
  if (gate.armed || gate.blocked) {
    return;
  }
  gate.configuredOperation = operation;
  gate.armed = true;
  gate.blocked = false;
  gate.resumed = false;
  gate.blockedHandle = nullptr;
}

extern "C" expo_jsi_error expo_jsi_testhost_wait_until_bridge_call_blocked(
  expo_jsi_testhost_runtime_handle testhostRuntime)
{
  auto *testhost = static_cast<expo_jsi_testhost_runtime_t *>(testhostRuntime);
  if (testhost == nullptr) {
    return makeError(24, "Testhost runtime is null.");
  }
  auto &gate = testhost->bridgeCallGate;
  std::unique_lock<std::mutex> lock(gate.mutex);
  gate.condition.wait_for(
    lock, expo::dotnet::kGateWaitLimitForTesting, [&gate] { return gate.blocked || !gate.armed; });
  if (!gate.blocked) {
    return makeError(25, "Bridge call did not pause.");
  }
  return makeOk();
}

extern "C" void expo_jsi_testhost_resume_bridge_call(
  expo_jsi_testhost_runtime_handle testhostRuntime)
{
  auto *testhost = static_cast<expo_jsi_testhost_runtime_t *>(testhostRuntime);
  if (testhost == nullptr) {
    return;
  }
  auto &gate = testhost->bridgeCallGate;
  std::lock_guard<std::mutex> lock(gate.mutex);
  gate.armed = false;
  if (gate.blocked) {
    gate.resumed = true;
    gate.condition.notify_all();
  }
}

extern "C" expo_jsi_error expo_jsi_testhost_validate_array_buffer_snapshot(
  expo_jsi_testhost_runtime_handle testhostRuntime,
  uint8_t detached,
  int32_t currentLength,
  int32_t capturedLength)
{
  if (testhostRuntime == nullptr) {
    return makeError(16, "Testhost runtime is null.");
  }
  return expo::dotnet::validateArrayBufferSnapshotForTesting(
    detached, currentLength, capturedLength);
}

extern "C" expo_jsi_error expo_jsi_testhost_validate_array_buffer_length(
  expo_jsi_testhost_runtime_handle testhostRuntime, uint64_t length)
{
  if (testhostRuntime == nullptr) {
    return makeError(17, "Testhost runtime is null.");
  }
  return expo::dotnet::validateArrayBufferLengthForTesting(length);
}

extern "C" void expo_jsi_testhost_release_bridge_runtime_handle(
  expo_jsi_testhost_runtime_handle testhostRuntime)
{
  auto *testhost = static_cast<expo_jsi_testhost_runtime_t *>(testhostRuntime);
  if (testhost == nullptr || testhost->runtime == nullptr) {
    return;
  }
  forgetBridgeRuntimeHandle(
    *testhost, expo::dotnet::releaseRuntimeHandleAndGetLongLivedCounters(testhost->runtime));
}

extern "C" void expo_jsi_testhost_poison_mutable_buffer_dispatch(
  expo_jsi_testhost_runtime_handle testhostRuntime)
{
  auto *testhost = static_cast<expo_jsi_testhost_runtime_t *>(testhostRuntime);
  if (testhost == nullptr) {
    return;
  }
  testhost->countedApi.mutable_buffer_allocate = poisonedMutableBufferAllocate;
  testhost->countedApi.mutable_buffer_copy = poisonedMutableBufferCopy;
  testhost->countedApi.mutable_buffer_clone_handle = poisonedMutableBufferClone;
  testhost->countedApi.mutable_buffer_get_bytes = poisonedMutableBufferBytes;
  testhost->countedApi.mutable_buffer_as_value = poisonedMutableBufferAsValue;
  testhost->countedApi.mutable_buffer_release = poisonedMutableBufferRelease;
}

extern "C" void expo_jsi_testhost_copy_mutable_buffers(
  expo_jsi_testhost_runtime_handle testhostRuntime)
{
  auto *testhost = static_cast<expo_jsi_testhost_runtime_t *>(testhostRuntime);
  if (testhost == nullptr) {
    return;
  }
  testhost->countedApi.mutable_buffer_as_value = countedCopiedMutableBufferAsValue;
}

extern "C" void expo_jsi_testhost_release_runtime(expo_jsi_testhost_runtime_handle testhostRuntime)
{
  auto *testhost = static_cast<expo_jsi_testhost_runtime_t *>(testhostRuntime);
  if (testhost == nullptr) {
    return;
  }
  if (testhost->reactNativeHost != nullptr) {
    testhost->reactNativeHost->release();
    std::lock_guard<std::mutex> waitForEnd(testhost->reactNativeEndMutex);
  }
  // Fixture disposal deliberately models abrupt shutdown: queued managed work
  // must fault without waiting for an active runtime callback. Lifetime tests
  // that require a JSI-safe sweep call prepare_runtime_for_invalidation first.
  if (testhost->runtime != nullptr) {
    unregisterRuntimeForCounters(testhost->runtime);
    expo::dotnet::releaseRuntimeHandle(testhost->runtime);
  }
  testhost->runtime = nullptr;
  // It borrows the runtime that the Hermes connector destroys next.
  testhost->reactNativeConnector.reset();
  if (testhost->connector != nullptr) {
    testhost->connector->invalidate();
  }
  delete testhost;
}
