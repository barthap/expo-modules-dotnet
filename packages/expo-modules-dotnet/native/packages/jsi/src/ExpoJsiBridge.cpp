#include "ExpoJsiBridge.h"

#include <algorithm>
#include <array>
#include <atomic>
#include <bit>
#include <cmath>
#include <condition_variable>
#include <cstddef>
#include <cstring>
#include <exception>
#include <functional>
#include <limits>
#include <list>
#include <memory>
#include <mutex>
#include <new>
#include <optional>
#include <stdexcept>
#include <string>
#include <string_view>
#include <unordered_map>
#include <utility>
#include <vector>

#include "ArrayBufferCapabilities.h"
#include "ArrayBufferCreation.h"
#include "ArrayBufferHandles.h"
#include "ExpoJsiBridgeTestHooks.h"
#include "JsiRuntimeConnector.h"
#include "PromiseHandles.h"
#include "RecordSchemas.h"
#include "RuntimeState.h"
#include "ValueHandle.h"
#include "WeakObjectHandles.h"

namespace expo::dotnet {

// Opaque ABI owner of shared RuntimeState. The host owns the connector and its
// JSI runtime; RuntimeState only borrows that connector until invalidation.
//
// A handle is never freed. Managed wrappers copy its pointer and cannot report
// when the last copy is gone, so a freed handle would leave them with a stale
// pointer, or with the address of a newer runtime.
// @ref docs/specs/runtime-and-abi.md "Native runtime lifetime ownership"
class RuntimeHandle final {
public:
  explicit RuntimeHandle(JsiRuntimeConnector &connector)
    : state_(RuntimeState::create(connector))
  {
  }

  jsi::Runtime &runtime()
  {
    return state_->runtime();
  }

  std::shared_ptr<JsiRuntimeExecutor> runtimeExecutor()
  {
    return state_->executor();
  }

  bool isRuntimeValid() const
  {
    return state_->isValid();
  }

  bool isActive() const
  {
    return state_->isActive();
  }
  void drainDeferredReleases(jsi::Runtime &runtime)
  {
    state_->drainDeferredReleases(runtime);
  }
  void prepareForInvalidation()
  {
    state_->prepareForInvalidation();
  }
  void invalidateWithoutRuntime() noexcept
  {
    state_->invalidateWithoutRuntime();
  }
  std::shared_ptr<RuntimeState> state() const noexcept
  {
    return state_;
  }
  RuntimeState &stateRef() const noexcept
  {
    return *state_;
  }

  // Invalidates the handle and keeps it readable for the life of the process.
  // The released handles form a list, so leak checkers still see them as
  // reachable. The link is inside the handle because this must not allocate.
  // Two runtimes can be released on different threads, so the push is atomic.
  void releaseAndKeep() noexcept
  {
    invalidateWithoutRuntime();
    nextReleased_ = releasedHandles_.load(std::memory_order_relaxed);
    while (!releasedHandles_.compare_exchange_weak(
      nextReleased_, this, std::memory_order_release, std::memory_order_relaxed)) {
    }
  }

private:
  ~RuntimeHandle() = default;

  static inline std::atomic<RuntimeHandle *> releasedHandles_{nullptr};

  std::shared_ptr<RuntimeState> state_;
  RuntimeHandle *nextReleased_ = nullptr;
};

ArrayBufferHandle::~ArrayBufferHandle()
{
  if (entry_ == nullptr || !entry_->releaseLease()) {
    return;
  }

  if (state_ == nullptr) {
    return;
  }

  state_->releaseLongLivedObject(entryId_);
}

std::unique_ptr<ArrayBufferHandle> ArrayBufferHandle::clone() const
{
  if (entry_ == nullptr || !entry_->tryRetainLease()) {
    throw std::runtime_error("ArrayBuffer storage is no longer valid.");
  }
  if (!entry_->isLive()) {
    entry_->releaseLease();
    throw std::runtime_error("ArrayBuffer storage is no longer valid.");
  }
  return std::make_unique<ArrayBufferHandle>(state_, entry_, entryId_);
}

} // namespace expo::dotnet

namespace {

namespace jsi = facebook::jsi;

#ifdef EXPO_JSI_TESTHOST
// Blocks one registration of a long-lived entry after the handle check of its
// ABI call, so a test can close the collection at that point.
struct RegistrationGate {
  std::mutex mutex;
  std::condition_variable condition;
  expo_jsi_runtime_handle armedRuntime = nullptr;
  expo_jsi_runtime_handle blockedRuntime = nullptr;
  uint64_t nextAttempt = 0;
  uint64_t armedAttempt = 0;
  uint64_t blockedAttempt = 0;
  uint64_t resumedAttempt = 0;
  bool blocked = false;
  bool resumed = false;
};

RegistrationGate registrationGate;

void waitForRegistrationGate(expo_jsi_runtime_handle runtime)
{
  std::unique_lock<std::mutex> lock(registrationGate.mutex);
  if (registrationGate.armedRuntime != runtime) {
    return;
  }
  const auto attempt = registrationGate.armedAttempt;
  registrationGate.armedRuntime = nullptr;
  registrationGate.blockedRuntime = runtime;
  registrationGate.blockedAttempt = attempt;
  registrationGate.blocked = true;
  registrationGate.condition.notify_all();
  registrationGate.condition.wait(lock, [runtime, attempt] {
    return registrationGate.resumed && registrationGate.blockedRuntime == runtime &&
           registrationGate.resumedAttempt == attempt;
  });
  registrationGate.blocked = false;
  registrationGate.blockedRuntime = nullptr;
  registrationGate.resumed = false;
  registrationGate.condition.notify_all();
}
#endif

std::atomic<bool> failNextPromiseHandleAllocation{false};

// Every long-lived entry registers here. Teardown on another thread can close
// the collection after the handle check of the ABI call. Then this returns no
// id, and the caller must return an error: an entry in a closed collection
// would stay in the released handle for the life of the process.
// @ref docs/specs/promises.md "Terminal Promise Registration"
std::optional<uint64_t> registerLongLivedObject(
  expo_jsi_runtime_handle runtime, std::shared_ptr<expo::dotnet::LongLivedObject> object)
{
#ifdef EXPO_JSI_TESTHOST
  waitForRegistrationGate(runtime);
#endif
  return runtime->stateRef().longLivedObjects().tryAdd(std::move(object));
}

constexpr uint32_t kApiVersion = 30;

struct ErrorResultBuffer {
  explicit ErrorResultBuffer(std::string value)
    : value(std::move(value))
  {
  }

  std::string value;
};

struct StringResultBuffer {
  explicit StringResultBuffer(std::string value)
    : value(std::move(value))
  {
  }

  std::string value;
};

struct PropertyNamesResultBuffer {
  // Property names point into these owned strings until C# copies them.
  std::vector<std::string> strings;
  std::vector<expo_jsi_property_name> names;
};

struct ManagedNativeStateEntry {
  expo_jsi_native_state_token token{};
  void *releaseContext = nullptr;
  expo_jsi_release_native_state_fn release = nullptr;
  bool released = true;

  ManagedNativeStateEntry() = default;

  ManagedNativeStateEntry(expo_jsi_native_state_token token,
                          void *releaseContext,
                          expo_jsi_release_native_state_fn release)
    : token(token),
      releaseContext(releaseContext),
      release(release)
  {
  }

  ManagedNativeStateEntry(const ManagedNativeStateEntry &) = delete;
  ManagedNativeStateEntry &operator=(const ManagedNativeStateEntry &) = delete;

  ManagedNativeStateEntry(ManagedNativeStateEntry &&other) noexcept
    : token(other.token),
      releaseContext(other.releaseContext),
      release(other.release),
      released(other.released)
  {
    other.releaseContext = nullptr;
    other.release = nullptr;
    other.released = true;
  }

  ManagedNativeStateEntry &operator=(ManagedNativeStateEntry &&other) noexcept
  {
    if (this != &other) {
      releaseOnce();
      token = other.token;
      releaseContext = other.releaseContext;
      release = other.release;
      released = other.released;
      other.releaseContext = nullptr;
      other.release = nullptr;
      other.released = true;
    }
    return *this;
  }

  ~ManagedNativeStateEntry()
  {
    releaseOnce();
  }

  void armRelease() noexcept
  {
    released = false;
  }

  void releaseOnce() noexcept
  {
    if (released) {
      return;
    }
    released = true;
    if (release != nullptr) {
      try {
        release(releaseContext, token.type_id, token.registry_id, token.generation);
      } catch (...) {
      }
    }
  }
};

class ManagedNativeStateBag final : public jsi::NativeState {
public:
  ~ManagedNativeStateBag() override
  {
    clear();
  }

  void set(ManagedNativeStateEntry entry)
  {
    auto typeId = entry.token.type_id;
    auto existing = entries_.find(typeId);
    if (existing != entries_.end()) {
      existing->second = std::move(entry);
      existing->second.armRelease();
      return;
    }
    auto inserted = entries_.emplace(typeId, std::move(entry));
    inserted.first->second.armRelease();
  }

  const ManagedNativeStateEntry *get(uint64_t typeId) const
  {
    auto existing = entries_.find(typeId);
    return existing == entries_.end() ? nullptr : &existing->second;
  }

  void clear(uint64_t typeId)
  {
    entries_.erase(typeId);
  }

  void clear()
  {
    entries_.clear();
  }

private:
  std::unordered_map<uint64_t, ManagedNativeStateEntry> entries_;
};

expo_jsi_error makeError(int32_t code, const char *message)
{
  auto *buffer = new ErrorResultBuffer(message == nullptr ? "Unknown native exception." : message);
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

expo::dotnet::JsiRuntimeTaskPriority toRuntimeTaskPriority(expo_jsi_task_priority priority)
{
  switch (priority) {
  case EXPO_JSI_TASK_IMMEDIATE:
    return expo::dotnet::JsiRuntimeTaskPriority::Immediate;
  case EXPO_JSI_TASK_USER_BLOCKING:
    return expo::dotnet::JsiRuntimeTaskPriority::UserBlocking;
  case EXPO_JSI_TASK_LOW:
    return expo::dotnet::JsiRuntimeTaskPriority::Low;
  case EXPO_JSI_TASK_IDLE:
    return expo::dotnet::JsiRuntimeTaskPriority::Idle;
  case EXPO_JSI_TASK_NORMAL:
  default:
    return expo::dotnet::JsiRuntimeTaskPriority::Normal;
  }
}

void writeError(expo_jsi_error *error, int32_t code, const char *message)
{
  if (error != nullptr) {
    *error = makeError(code, message);
  }
}

void clearError(expo_jsi_error *error)
{
  if (error != nullptr) {
    *error = makeOk();
  }
}

jsi::Object createObjectWithPrototype(jsi::Runtime &runtime, jsi::Object &prototype)
{
  auto objectClass = runtime.global().getPropertyAsObject(runtime, "Object");
  auto create = objectClass.getPropertyAsFunction(runtime, "create");
  return create.callWithThis(runtime, objectClass, {jsi::Value(runtime, prototype)})
    .asObject(runtime);
}

bool isValidAsciiIdentifier(std::string_view value)
{
  if (value.empty()) {
    return false;
  }

  auto isStart = [](char ch) {
    return (ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z') || ch == '_' || ch == '$';
  };
  auto isPart = [isStart](char ch) { return isStart(ch) || (ch >= '0' && ch <= '9'); };

  if (!isStart(value.front())) {
    return false;
  }
  return std::all_of(value.begin() + 1, value.end(), isPart);
}

jsi::Function createClass(jsi::Runtime &runtime, std::string_view name)
{
  if (!isValidAsciiIdentifier(name)) {
    throw std::invalid_argument("Class name must be a non-empty ASCII JavaScript identifier.");
  }

  std::string source = std::string("(function ") + std::string(name) + "(...args) {})";
  auto sourceBuffer = std::make_shared<jsi::StringBuffer>(source);
  return runtime.evaluateJavaScript(sourceBuffer, "expo-jsi-create-class.js")
    .asObject(runtime)
    .asFunction(runtime);
}

jsi::Function createClassWithSuperclass(jsi::Runtime &runtime,
                                        std::string_view name,
                                        jsi::Function &superclass)
{
  auto superclassPrototype = superclass.getPropertyAsObject(runtime, "prototype");
  auto klass = createClass(runtime, name);
  auto prototype = klass.getPropertyAsObject(runtime, "prototype");

  auto objectClass = runtime.global().getPropertyAsObject(runtime, "Object");
  auto setPrototypeOf = objectClass.getPropertyAsFunction(runtime, "setPrototypeOf");
  setPrototypeOf.callWithThis(
    runtime,
    objectClass,
    {jsi::Value(runtime, prototype), jsi::Value(runtime, superclassPrototype)});
  setPrototypeOf.callWithThis(
    runtime, objectClass, {jsi::Value(runtime, klass), jsi::Value(runtime, superclass)});
  return klass;
}

bool isUtf8Continuation(uint8_t value)
{
  return (value & 0xC0) == 0x80;
}

bool isValidUtf8(const uint8_t *data, int32_t length)
{
  if (length < 0 || (data == nullptr && length > 0)) {
    return false;
  }

  int32_t index = 0;
  while (index < length) {
    const uint8_t first = data[index];
    if (first <= 0x7F) {
      index++;
      continue;
    }

    if (first >= 0xC2 && first <= 0xDF) {
      if (index + 1 >= length || !isUtf8Continuation(data[index + 1])) {
        return false;
      }
      index += 2;
      continue;
    }

    if (first == 0xE0) {
      if (index + 2 >= length || data[index + 1] < 0xA0 || data[index + 1] > 0xBF ||
          !isUtf8Continuation(data[index + 2])) {
        return false;
      }
      index += 3;
      continue;
    }

    if ((first >= 0xE1 && first <= 0xEC) || (first >= 0xEE && first <= 0xEF)) {
      if (index + 2 >= length || !isUtf8Continuation(data[index + 1]) ||
          !isUtf8Continuation(data[index + 2])) {
        return false;
      }
      index += 3;
      continue;
    }

    if (first == 0xED) {
      if (index + 2 >= length || data[index + 1] < 0x80 || data[index + 1] > 0x9F ||
          !isUtf8Continuation(data[index + 2])) {
        return false;
      }
      index += 3;
      continue;
    }

    if (first == 0xF0) {
      if (index + 3 >= length || data[index + 1] < 0x90 || data[index + 1] > 0xBF ||
          !isUtf8Continuation(data[index + 2]) || !isUtf8Continuation(data[index + 3])) {
        return false;
      }
      index += 4;
      continue;
    }

    if (first >= 0xF1 && first <= 0xF3) {
      if (index + 3 >= length || !isUtf8Continuation(data[index + 1]) ||
          !isUtf8Continuation(data[index + 2]) || !isUtf8Continuation(data[index + 3])) {
        return false;
      }
      index += 4;
      continue;
    }

    if (first == 0xF4) {
      if (index + 3 >= length || data[index + 1] < 0x80 || data[index + 1] > 0x8F ||
          !isUtf8Continuation(data[index + 2]) || !isUtf8Continuation(data[index + 3])) {
        return false;
      }
      index += 4;
      continue;
    }

    return false;
  }

  return true;
}

expo::dotnet::RuntimeHandle *tryRuntimeHandle(expo_jsi_runtime_handle runtime,
                                              expo_jsi_error *error)
{
  auto *handle = runtime;
  if (handle == nullptr) {
    writeError(error, 1, "Runtime handle is null.");
    return nullptr;
  }
  try {
    auto &runtimeRef = handle->runtime();
    handle->drainDeferredReleases(runtimeRef);
  } catch (const std::exception &ex) {
    writeError(error, 2, ex.what());
    return nullptr;
  }
  return handle;
}

expo::dotnet::RuntimeHandle *tryRuntimeHandleWithoutAccess(expo_jsi_runtime_handle runtime,
                                                           expo_jsi_error *error)
{
  auto *handle = runtime;
  if (handle == nullptr) {
    writeError(error, 1, "Runtime handle is null.");
    return nullptr;
  }
  if (!handle->isActive() || !handle->isRuntimeValid()) {
    writeError(error, 2, "Runtime connector is invalid.");
    return nullptr;
  }
  return handle;
}

expo_jsi_value_result makeValueResult(std::unique_ptr<expo::dotnet::ValueHandle> value)
{
  return expo_jsi_value_result{
    1,
    value.release(),
    makeOk(),
  };
}

expo_jsi_promise_result makePromiseResult(std::unique_ptr<expo::dotnet::PromiseHandle> promise)
{
  return expo_jsi_promise_result{
    1,
    promise.release(),
    makeOk(),
  };
}

// The message of a JavaScript exception. For an object it is JSError::getMessage(). For a thrown
// primitive, getMessage() has no usable text (a number gives "No message"), so this reads the
// string form of the value instead. It never throws: the runtime access and the conversion both sit
// inside the try, because the runtime can be invalid by now (runtime() throws), and a clause that
// throws would end the process. Any failure falls back to getMessage().
std::string javaScriptExceptionMessage(expo::dotnet::RuntimeHandle *runtimeHandle,
                                       const jsi::JSError &error)
{
  try {
    const auto &thrown = error.value();
    if (!thrown.isObject()) {
      auto &runtime = runtimeHandle->runtime();
      return thrown.toString(runtime).utf8(runtime);
    }
  } catch (...) {
  }
  return error.getMessage();
}

expo_jsi_value_result makeErrorResult(int32_t code, const char *message)
{
  return expo_jsi_value_result{
    0,
    nullptr,
    makeError(code, message),
  };
}

expo_jsi_promise_result makePromiseErrorResult(int32_t code, const char *message)
{
  return expo_jsi_promise_result{0, nullptr, makeError(code, message)};
}

expo_jsi_string_result makeStringResult(std::string value)
{
  auto *buffer = new StringResultBuffer(std::move(value));
  return expo_jsi_string_result{
    1,
    reinterpret_cast<const uint8_t *>(buffer->value.data()),
    static_cast<int32_t>(buffer->value.size()),
    buffer,
    [](void *release_context) { delete static_cast<StringResultBuffer *>(release_context); },
    makeOk(),
  };
}

expo_jsi_string_result makeStringErrorResult(int32_t code, const char *message)
{
  return expo_jsi_string_result{0, nullptr, 0, nullptr, nullptr, makeError(code, message)};
}

expo_jsi_property_names_result makePropertyNamesResult(
  std::unique_ptr<PropertyNamesResultBuffer> buffer)
{
  auto *releaseContext = buffer.release();
  return expo_jsi_property_names_result{
    1,
    releaseContext->names.data(),
    static_cast<int32_t>(releaseContext->names.size()),
    releaseContext,
    [](void *release_context) { delete static_cast<PropertyNamesResultBuffer *>(release_context); },
    makeOk(),
  };
}

expo_jsi_property_names_result makePropertyNamesErrorResult(int32_t code, const char *message)
{
  return expo_jsi_property_names_result{0, nullptr, 0, nullptr, nullptr, makeError(code, message)};
}

expo_jsi_array_buffer_result makeArrayBufferResult(
  std::unique_ptr<expo::dotnet::ArrayBufferHandle> handle, int32_t byteLength)
{
  return expo_jsi_array_buffer_result{1, handle.release(), byteLength, makeOk()};
}

expo_jsi_array_buffer_result makeArrayBufferErrorResult(int32_t code, const char *message)
{
  return expo_jsi_array_buffer_result{0, nullptr, 0, makeError(code, message)};
}

expo_jsi_weak_object_result makeWeakObjectResult(
  std::unique_ptr<expo::dotnet::WeakObjectHandle> handle)
{
  return expo_jsi_weak_object_result{1, handle.release(), makeOk()};
}

expo_jsi_weak_object_result makeWeakObjectErrorResult(int32_t code, const char *message)
{
  return expo_jsi_weak_object_result{0, nullptr, makeError(code, message)};
}

expo_jsi_weak_object_lock_result makeWeakObjectLockNotFoundResult()
{
  return expo_jsi_weak_object_lock_result{1, 0, nullptr, makeOk()};
}

expo_jsi_weak_object_lock_result makeWeakObjectLockResult(
  std::unique_ptr<expo::dotnet::ValueHandle> handle)
{
  return expo_jsi_weak_object_lock_result{1, 1, handle.release(), makeOk()};
}

expo_jsi_weak_object_lock_result makeWeakObjectLockErrorResult(int32_t code, const char *message)
{
  return expo_jsi_weak_object_lock_result{0, 0, nullptr, makeError(code, message)};
}

expo_jsi_mutable_buffer_result makeMutableBufferResult(
  std::unique_ptr<expo::dotnet::MutableBufferHandle> handle, int32_t byteLength)
{
  return expo_jsi_mutable_buffer_result{1, 1, handle.release(), byteLength, makeOk()};
}

expo_jsi_mutable_buffer_result makeMutableBufferNotFoundResult(int32_t byteLength)
{
  return expo_jsi_mutable_buffer_result{1, 0, nullptr, byteLength, makeOk()};
}

expo_jsi_mutable_buffer_result makeMutableBufferErrorResult(int32_t code, const char *message)
{
  return expo_jsi_mutable_buffer_result{0, 0, nullptr, 0, makeError(code, message)};
}

expo_jsi_byte_span_result makeByteSpanResult(uint8_t *data, int32_t length)
{
  return expo_jsi_byte_span_result{1, data, length, makeOk()};
}

expo_jsi_byte_span_result makeByteSpanErrorResult(int32_t code, const char *message)
{
  return expo_jsi_byte_span_result{0, nullptr, 0, makeError(code, message)};
}

jsi::Object checkedObject(jsi::Runtime &runtime, expo_jsi_value_handle value)
{
  if (value == nullptr) {
    throw std::invalid_argument("Value handle is null.");
  }
  const auto &source = value->value();
  if (!source.isObject()) {
    throw std::invalid_argument("Value is not an object.");
  }
  return source.asObject(runtime);
}

jsi::Array checkedArray(jsi::Runtime &runtime, expo_jsi_value_handle value)
{
  if (value == nullptr) {
    throw std::invalid_argument("Value handle is null.");
  }
  const auto &source = value->value();
  if (!source.isObject()) {
    throw std::invalid_argument("Value is not an array.");
  }
  auto object = source.asObject(runtime);
  if (!object.isArray(runtime)) {
    throw std::invalid_argument("Value is not an array.");
  }
  return object.asArray(runtime);
}

jsi::Function checkedFunction(jsi::Runtime &runtime, expo_jsi_value_handle value)
{
  if (value == nullptr) {
    throw std::invalid_argument("Value handle is null.");
  }
  const auto &source = value->value();
  if (!source.isObject()) {
    throw std::invalid_argument("Value is not a function.");
  }
  auto object = source.asObject(runtime);
  if (!object.isFunction(runtime)) {
    throw std::invalid_argument("Value is not a function.");
  }
  return object.asFunction(runtime);
}

jsi::ArrayBuffer checkedArrayBuffer(jsi::Runtime &runtime, expo_jsi_value_handle value)
{
  if (value == nullptr) {
    throw std::invalid_argument("Value handle is null.");
  }
  const auto &source = value->value();
  if (!source.isObject()) {
    throw std::invalid_argument("Value is not an ArrayBuffer.");
  }
  auto object = source.asObject(runtime);
  if (!object.isArrayBuffer(runtime)) {
    throw std::invalid_argument("Value is not an ArrayBuffer.");
  }
  return object.getArrayBuffer(runtime);
}

int32_t checkedArrayBufferLength(size_t length)
{
  if (length > static_cast<size_t>(std::numeric_limits<int32_t>::max())) {
    throw std::overflow_error("ArrayBuffer length exceeds the managed ABI limit.");
  }
  return static_cast<int32_t>(length);
}

void validateArrayBufferSnapshot(bool detached, int32_t currentLength, int32_t capturedLength)
{
  if (detached) {
    throw std::invalid_argument("ArrayBuffer is detached.");
  }
  if (currentLength < 0 || capturedLength < 0 || currentLength != capturedLength) {
    throw std::invalid_argument("ArrayBuffer byte length changed.");
  }
}

void requireSameRuntime(const std::shared_ptr<expo::dotnet::RuntimeState> &expected,
                        const expo::dotnet::RuntimeHandle *actual)
{
  if (expected == nullptr || actual == nullptr || expected != actual->state()) {
    throw std::invalid_argument("ArrayBuffer belongs to a different JavaScript runtime.");
  }
}

std::vector<jsi::Value> copyCallArguments(jsi::Runtime &runtime,
                                          const expo_jsi_value_handle *arguments,
                                          uint32_t argumentCount)
{
  if (argumentCount == 0) {
    return {};
  }
  if (arguments == nullptr) {
    throw std::invalid_argument("Function call arguments are null.");
  }

  std::vector<jsi::Value> copied;
  copied.reserve(argumentCount);
  for (uint32_t index = 0; index < argumentCount; index++) {
    auto *argument = arguments[index];
    if (argument == nullptr) {
      throw std::invalid_argument("Function call argument handle is null.");
    }
    copied.emplace_back(runtime, argument->value());
  }
  return copied;
}

expo_jsi_value_result createNumber(expo_jsi_runtime_handle runtime, double number)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_value_result{0, nullptr, error};
  }

  try {
    return makeValueResult(
      expo::dotnet::ValueHandle::owned(runtimeHandle->stateRef(), jsi::Value(number)));
  } catch (const jsi::JSError &ex) {
    // @ref docs/specs/runtime-and-abi.md "ABI Entries Report JavaScript Exceptions Distinctly"
    // jsi::JSError derives from std::exception, so it must be caught first. It means that
    // JavaScript threw during this entry's JSI work; every entry reports it with one code and the
    // bare message, so managed code can tell it from a native failure.
    return makeErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                           javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeErrorResult(3, ex.what());
  } catch (...) {
    return makeErrorResult(4, "Unknown native exception while creating number.");
  }
}

expo_jsi_value_result createBool(expo_jsi_runtime_handle runtime, uint8_t value)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_value_result{0, nullptr, error};
  }

  try {
    return makeValueResult(
      expo::dotnet::ValueHandle::owned(runtimeHandle->stateRef(), jsi::Value(value != 0)));
  } catch (const jsi::JSError &ex) {
    return makeErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                           javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeErrorResult(12, ex.what());
  } catch (...) {
    return makeErrorResult(13, "Unknown native exception while creating boolean.");
  }
}

expo_jsi_value_result createPrimitiveValue(expo_jsi_runtime_handle runtime,
                                           expo_jsi_value_kind kind,
                                           uint64_t value)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_value_result{0, nullptr, error};
  }

  try {
    switch (kind) {
    case EXPO_JSI_VALUE_UNDEFINED:
      return makeValueResult(
        expo::dotnet::ValueHandle::owned(runtimeHandle->stateRef(), jsi::Value::undefined()));
    case EXPO_JSI_VALUE_NULL:
      return makeValueResult(
        expo::dotnet::ValueHandle::owned(runtimeHandle->stateRef(), jsi::Value::null()));
    case EXPO_JSI_VALUE_BOOL:
      return makeValueResult(
        expo::dotnet::ValueHandle::owned(runtimeHandle->stateRef(), jsi::Value(value != 0)));
    case EXPO_JSI_VALUE_NUMBER: {
      static_assert(sizeof(double) == sizeof(uint64_t));
      double number = std::bit_cast<double>(value);
      return makeValueResult(
        expo::dotnet::ValueHandle::owned(runtimeHandle->stateRef(), jsi::Value(number)));
    }
    default:
      return makeErrorResult(116, "Unsupported primitive value kind.");
    }
  } catch (const jsi::JSError &ex) {
    return makeErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                           javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeErrorResult(117, ex.what());
  } catch (...) {
    return makeErrorResult(118, "Unknown native exception while creating primitive value.");
  }
}

expo_jsi_value_result createString(expo_jsi_runtime_handle runtime,
                                   const uint8_t *data,
                                   int32_t length)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_value_result{0, nullptr, error};
  }
  if (!isValidUtf8(data, length)) {
    return makeErrorResult(42, "String data is not valid UTF-8.");
  }

  try {
    static constexpr uint8_t emptyStringData = 0;
    const uint8_t *utf8 = length == 0 ? &emptyStringData : data;
    auto value = jsi::Value(
      runtimeHandle->runtime(),
      jsi::String::createFromUtf8(runtimeHandle->runtime(), utf8, static_cast<size_t>(length)));
    return makeValueResult(
      expo::dotnet::ValueHandle::owned(runtimeHandle->stateRef(), std::move(value)));
  } catch (const jsi::JSError &ex) {
    return makeErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                           javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeErrorResult(43, ex.what());
  } catch (...) {
    return makeErrorResult(44, "Unknown native exception while creating string.");
  }
}

expo_jsi_value_result cloneValue(expo_jsi_runtime_handle runtime, expo_jsi_value_handle value)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_value_result{0, nullptr, error};
  }
  if (value == nullptr) {
    return makeErrorResult(101, "Value handle is null.");
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    return makeValueResult(expo::dotnet::ValueHandle::owned(runtimeHandle->stateRef(),
                                                            jsi::Value(jsRuntime, value->value())));
  } catch (const jsi::JSError &ex) {
    return makeErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                           javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeErrorResult(102, ex.what());
  } catch (...) {
    return makeErrorResult(103, "Unknown native exception while cloning value.");
  }
}

expo_jsi_value_result createError(expo_jsi_runtime_handle runtime,
                                  const uint8_t *message,
                                  int32_t messageLength)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_value_result{0, nullptr, error};
  }
  if (!isValidUtf8(message, messageLength)) {
    return makeErrorResult(104, "Error message is not valid UTF-8.");
  }

  try {
    const char *text = messageLength == 0 ? "" : reinterpret_cast<const char *>(message);
    auto jsError =
      jsi::JSError(runtimeHandle->runtime(), std::string(text, static_cast<size_t>(messageLength)));
    return makeValueResult(expo::dotnet::ValueHandle::owned(
      runtimeHandle->stateRef(), jsi::Value(runtimeHandle->runtime(), jsError.value())));
  } catch (const jsi::JSError &ex) {
    return makeErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                           javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeErrorResult(105, ex.what());
  } catch (...) {
    return makeErrorResult(106, "Unknown native exception while creating JavaScript error.");
  }
}

expo_jsi_value_kind getValueKind(expo_jsi_runtime_handle runtime,
                                 expo_jsi_value_handle value,
                                 expo_jsi_error *error)
{
  auto *runtimeHandle = tryRuntimeHandle(runtime, error);
  if (runtimeHandle == nullptr) {
    return EXPO_JSI_VALUE_UNDEFINED;
  }
  auto *valueHandle = value;
  if (valueHandle == nullptr) {
    writeError(error, 5, "Value handle is null.");
    return EXPO_JSI_VALUE_UNDEFINED;
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    clearError(error);
    auto &js_value = valueHandle->value();
    if (js_value.isUndefined()) {
      return EXPO_JSI_VALUE_UNDEFINED;
    }
    if (js_value.isNull()) {
      return EXPO_JSI_VALUE_NULL;
    }
    if (js_value.isBool()) {
      return EXPO_JSI_VALUE_BOOL;
    }
    if (js_value.isNumber()) {
      return EXPO_JSI_VALUE_NUMBER;
    }
    if (js_value.isString()) {
      return EXPO_JSI_VALUE_STRING;
    }
    if (js_value.isObject()) {
      auto object = js_value.asObject(jsRuntime);
      if (object.isFunction(jsRuntime)) {
        return EXPO_JSI_VALUE_FUNCTION;
      }
      if (object.isArrayBuffer(jsRuntime)) {
        return EXPO_JSI_VALUE_ARRAY_BUFFER;
      }
      return EXPO_JSI_VALUE_OBJECT;
    }
    // @ref docs/specs/runtime-and-abi.md "Value Kind ABI Classifies Every JSI Value"
    if (js_value.isSymbol()) {
      return EXPO_JSI_VALUE_SYMBOL;
    }
    if (js_value.isBigInt()) {
      return EXPO_JSI_VALUE_BIGINT;
    }
    writeError(error, 188, "Unknown JavaScript value kind.");
    return EXPO_JSI_VALUE_UNDEFINED;
  } catch (const jsi::JSError &ex) {
    writeError(error,
               EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
               javaScriptExceptionMessage(runtimeHandle, ex).c_str());
    return EXPO_JSI_VALUE_UNDEFINED;
  } catch (const std::exception &ex) {
    writeError(error, 6, ex.what());
    return EXPO_JSI_VALUE_UNDEFINED;
  } catch (...) {
    writeError(error, 7, "Unknown native exception while reading value kind.");
    return EXPO_JSI_VALUE_UNDEFINED;
  }
}

uint8_t getBool(expo_jsi_runtime_handle runtime, expo_jsi_value_handle value, expo_jsi_error *error)
{
  // The return value is only the bool payload. Error state is reported through `error`.
  auto *runtimeHandle = tryRuntimeHandle(runtime, error);
  if (runtimeHandle == nullptr) {
    return 0;
  }

  auto *valueHandle = value;
  if (valueHandle == nullptr) {
    writeError(error, 8, "Value handle is null.");
    return 0;
  }

  try {
    const auto &source = valueHandle->value();
    if (!source.isBool()) {
      writeError(error, 9, "Value is not a boolean.");
      return 0;
    }
    clearError(error);
    return source.asBool() ? 1 : 0;
  } catch (const jsi::JSError &ex) {
    writeError(error,
               EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
               javaScriptExceptionMessage(runtimeHandle, ex).c_str());
    return 0;
  } catch (const std::exception &ex) {
    writeError(error, 10, ex.what());
    return 0;
  } catch (...) {
    writeError(error, 11, "Unknown native exception while reading boolean.");
    return 0;
  }
}

double getDouble(expo_jsi_runtime_handle runtime,
                 expo_jsi_value_handle value,
                 expo_jsi_error *error)
{
  auto *runtimeHandle = tryRuntimeHandle(runtime, error);
  if (runtimeHandle == nullptr) {
    return 0.0;
  }
  auto *valueHandle = value;
  if (valueHandle == nullptr) {
    writeError(error, 8, "Value handle is null.");
    return 0.0;
  }

  try {
    const auto &source = valueHandle->value();
    if (!source.isNumber()) {
      writeError(error, 9, "Value is not a number.");
      return 0.0;
    }
    clearError(error);
    return source.asNumber();
  } catch (const jsi::JSError &ex) {
    writeError(error,
               EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
               javaScriptExceptionMessage(runtimeHandle, ex).c_str());
    return 0.0;
  } catch (const std::exception &ex) {
    writeError(error, 10, ex.what());
    return 0.0;
  } catch (...) {
    writeError(error, 11, "Unknown native exception while reading number.");
    return 0.0;
  }
}

expo_jsi_string_result getString(expo_jsi_runtime_handle runtime, expo_jsi_value_handle value)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_string_result{0, nullptr, 0, nullptr, nullptr, error};
  }
  auto *valueHandle = value;
  if (valueHandle == nullptr) {
    return makeStringErrorResult(45, "Value handle is null.");
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    const auto &source = valueHandle->value();
    if (!source.isString()) {
      return makeStringErrorResult(46, "Value is not a string.");
    }
    return makeStringResult(source.getString(jsRuntime).utf8(jsRuntime));
  } catch (const jsi::JSError &ex) {
    return makeStringErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                                 javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeStringErrorResult(47, ex.what());
  } catch (...) {
    return makeStringErrorResult(48, "Unknown native exception while reading string.");
  }
}

expo_jsi_string_result coerceToString(expo_jsi_runtime_handle runtime, expo_jsi_value_handle value)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_string_result{0, nullptr, 0, nullptr, nullptr, error};
  }
  auto *valueHandle = value;
  if (valueHandle == nullptr) {
    return makeStringErrorResult(113, "Value handle is null.");
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    return makeStringResult(valueHandle->value().toString(jsRuntime).utf8(jsRuntime));
  } catch (const jsi::JSError &ex) {
    return makeStringErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                                 javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeStringErrorResult(114, ex.what());
  } catch (...) {
    return makeStringErrorResult(115, "Unknown native exception while coercing value to string.");
  }
}

expo_jsi_value_result getGlobalObject(expo_jsi_runtime_handle runtime)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_value_result{0, nullptr, error};
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    return makeValueResult(expo::dotnet::ValueHandle::owned(
      runtimeHandle->stateRef(), jsi::Value(jsRuntime, jsRuntime.global())));
  } catch (const jsi::JSError &ex) {
    return makeErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                           javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeErrorResult(14, ex.what());
  } catch (...) {
    return makeErrorResult(15, "Unknown native exception while getting global object.");
  }
}

expo_jsi_value_result createObject(expo_jsi_runtime_handle runtime)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_value_result{0, nullptr, error};
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    return makeValueResult(expo::dotnet::ValueHandle::owned(
      runtimeHandle->stateRef(), jsi::Value(jsRuntime, jsi::Object(jsRuntime))));
  } catch (const jsi::JSError &ex) {
    return makeErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                           javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeErrorResult(16, ex.what());
  } catch (...) {
    return makeErrorResult(17, "Unknown native exception while creating object.");
  }
}

expo_jsi_value_result createObjectWithPrototypeValue(expo_jsi_runtime_handle runtime,
                                                     expo_jsi_value_handle prototype)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_value_result{0, nullptr, error};
  }
  if (prototype == nullptr) {
    return makeErrorResult(119, "Prototype value handle is null.");
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    auto jsPrototype = checkedObject(jsRuntime, prototype);
    auto object = createObjectWithPrototype(jsRuntime, jsPrototype);
    return makeValueResult(
      expo::dotnet::ValueHandle::owned(runtimeHandle->stateRef(), jsi::Value(jsRuntime, object)));
  } catch (const jsi::JSError &ex) {
    return makeErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                           javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeErrorResult(120, ex.what());
  } catch (...) {
    return makeErrorResult(121, "Unknown native exception while creating object with prototype.");
  }
}

expo_jsi_value_result createClassValue(expo_jsi_runtime_handle runtime,
                                       const char *name,
                                       int32_t name_len)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_value_result{0, nullptr, error};
  }
  if (name == nullptr || name_len < 0) {
    return makeErrorResult(122, "Class name is invalid.");
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    auto className = std::string(name, static_cast<size_t>(name_len));
    auto klass = createClass(jsRuntime, className);
    return makeValueResult(
      expo::dotnet::ValueHandle::owned(runtimeHandle->stateRef(), jsi::Value(jsRuntime, klass)));
  } catch (const jsi::JSError &ex) {
    return makeErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                           javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeErrorResult(123, ex.what());
  } catch (...) {
    return makeErrorResult(124, "Unknown native exception while creating class.");
  }
}

expo_jsi_value_result createClassWithSuperclassValue(expo_jsi_runtime_handle runtime,
                                                     const char *name,
                                                     int32_t name_len,
                                                     expo_jsi_value_handle superclass)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_value_result{0, nullptr, error};
  }
  if (name == nullptr || name_len < 0) {
    return makeErrorResult(125, "Class name is invalid.");
  }
  if (superclass == nullptr) {
    return makeErrorResult(126, "Superclass value handle is null.");
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    auto className = std::string(name, static_cast<size_t>(name_len));
    auto jsSuperclass = checkedFunction(jsRuntime, superclass);
    auto klass = createClassWithSuperclass(jsRuntime, className, jsSuperclass);
    return makeValueResult(
      expo::dotnet::ValueHandle::owned(runtimeHandle->stateRef(), jsi::Value(jsRuntime, klass)));
  } catch (const jsi::JSError &ex) {
    return makeErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                           javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeErrorResult(127, ex.what());
  } catch (...) {
    return makeErrorResult(128, "Unknown native exception while creating class with superclass.");
  }
}

uint8_t strictEquals(expo_jsi_runtime_handle runtime,
                     expo_jsi_value_handle left,
                     expo_jsi_value_handle right,
                     expo_jsi_error *error)
{
  auto *runtimeHandle = tryRuntimeHandle(runtime, error);
  if (runtimeHandle == nullptr) {
    return 0;
  }
  if (left == nullptr || right == nullptr) {
    writeError(error, 129, "Value handle is null.");
    return 0;
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    const auto &leftValue = left->value();
    const auto &rightValue = right->value();
    clearError(error);
    return jsi::Value::strictEquals(jsRuntime, leftValue, rightValue) ? 1 : 0;
  } catch (const jsi::JSError &ex) {
    writeError(error,
               EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
               javaScriptExceptionMessage(runtimeHandle, ex).c_str());
    return 0;
  } catch (const std::exception &ex) {
    writeError(error, 130, ex.what());
    return 0;
  } catch (...) {
    writeError(error, 131, "Unknown native exception while comparing values.");
    return 0;
  }
}

expo_jsi_mutable_buffer_result tryGetMutableBuffer(expo_jsi_runtime_handle runtime,
                                                   expo_jsi_value_handle value)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_mutable_buffer_result{0, 0, nullptr, 0, error};
  }
  try {
    auto &jsRuntime = runtimeHandle->runtime();
    auto arrayBuffer = checkedArrayBuffer(jsRuntime, value);
    if (expo::dotnet::detail::isArrayBufferDetached(jsRuntime, arrayBuffer)) {
      return makeMutableBufferErrorResult(140, "ArrayBuffer is detached.");
    }
    auto byteLength = checkedArrayBufferLength(arrayBuffer.size(jsRuntime));
    auto mutableBuffer =
      expo::dotnet::detail::tryGetArrayBufferMutableBuffer(jsRuntime, arrayBuffer);
    if (mutableBuffer == nullptr) {
      return makeMutableBufferNotFoundResult(0);
    }
    return makeMutableBufferResult(
      std::make_unique<expo::dotnet::MutableBufferHandle>(std::move(mutableBuffer)), byteLength);
  } catch (const jsi::JSError &ex) {
    return makeMutableBufferErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                                        javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeMutableBufferErrorResult(141, ex.what());
  } catch (...) {
    return makeMutableBufferErrorResult(142,
                                        "Unknown native exception while reading MutableBuffer.");
  }
}

expo_jsi_array_buffer_result retainArrayBuffer(expo_jsi_runtime_handle runtime,
                                               expo_jsi_value_handle value)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_array_buffer_result{0, nullptr, 0, error};
  }
  try {
    auto &jsRuntime = runtimeHandle->runtime();
    auto arrayBuffer = checkedArrayBuffer(jsRuntime, value);
    if (expo::dotnet::detail::isArrayBufferDetached(jsRuntime, arrayBuffer)) {
      return makeArrayBufferErrorResult(143, "ArrayBuffer is detached.");
    }
    auto byteLength = checkedArrayBufferLength(arrayBuffer.size(jsRuntime));
    if (expo::dotnet::detail::isArrayBufferMutableBufferBacked(jsRuntime, arrayBuffer)) {
      return makeArrayBufferErrorResult(144, "ArrayBuffer has MutableBuffer-backed storage.");
    }
    auto state = runtimeHandle->state();
    auto entry = std::make_shared<expo::dotnet::ArrayBufferEntry>(
      state,
      std::make_unique<jsi::ArrayBuffer>(std::move(arrayBuffer)),
      static_cast<size_t>(byteLength));
    auto entryId = registerLongLivedObject(runtime, entry);
    if (!entryId.has_value()) {
      return makeArrayBufferErrorResult(145, "Runtime connector is invalid.");
    }
    return makeArrayBufferResult(
      std::make_unique<expo::dotnet::ArrayBufferHandle>(state, std::move(entry), *entryId),
      byteLength);
  } catch (const jsi::JSError &ex) {
    return makeArrayBufferErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                                      javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeArrayBufferErrorResult(145, ex.what());
  } catch (...) {
    return makeArrayBufferErrorResult(146, "Unknown native exception while retaining ArrayBuffer.");
  }
}

expo_jsi_array_buffer_result cloneArrayBufferHandle(expo_jsi_array_buffer_handle handle)
{
  if (handle == nullptr) {
    return makeArrayBufferErrorResult(147, "ArrayBuffer handle is null.");
  }
  try {
    return makeArrayBufferResult(handle->clone(),
                                 checkedArrayBufferLength(handle->entry()->byteLength()));
  } catch (const jsi::JSError &ex) {
    // This entry has no runtime to read a primitive's string form from, and it runs no JavaScript.
    return makeArrayBufferErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION, ex.getMessage().c_str());
  } catch (const std::exception &ex) {
    return makeArrayBufferErrorResult(148, ex.what());
  } catch (...) {
    return makeArrayBufferErrorResult(149, "Unknown native exception while cloning ArrayBuffer.");
  }
}

expo_jsi_byte_span_result getArrayBufferBytes(expo_jsi_runtime_handle runtime,
                                              expo_jsi_array_buffer_handle handle)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_byte_span_result{0, nullptr, 0, error};
  }
  if (handle == nullptr) {
    return makeByteSpanErrorResult(150, "ArrayBuffer handle is null.");
  }
  try {
    requireSameRuntime(handle->state(), runtimeHandle);
    auto &jsRuntime = runtimeHandle->runtime();
    auto &arrayBuffer = handle->entry()->buffer();
    if (expo::dotnet::detail::isArrayBufferDetached(jsRuntime, arrayBuffer)) {
      return makeByteSpanErrorResult(151, "ArrayBuffer is detached.");
    }
    auto length = checkedArrayBufferLength(arrayBuffer.size(jsRuntime));
    try {
      validateArrayBufferSnapshot(
        expo::dotnet::detail::isArrayBufferDetached(jsRuntime, arrayBuffer),
        length,
        checkedArrayBufferLength(handle->entry()->byteLength()));
    } catch (const std::invalid_argument &error) {
      return makeByteSpanErrorResult(152, error.what());
    }
    return makeByteSpanResult(arrayBuffer.data(jsRuntime), length);
  } catch (const jsi::JSError &ex) {
    return makeByteSpanErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                                   javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeByteSpanErrorResult(153, ex.what());
  } catch (...) {
    return makeByteSpanErrorResult(154,
                                   "Unknown native exception while reading ArrayBuffer bytes.");
  }
}

expo_jsi_value_result arrayBufferAsValue(expo_jsi_runtime_handle runtime,
                                         expo_jsi_array_buffer_handle handle)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_value_result{0, nullptr, error};
  }
  if (handle == nullptr) {
    return makeErrorResult(155, "ArrayBuffer handle is null.");
  }
  try {
    requireSameRuntime(handle->state(), runtimeHandle);
    auto &jsRuntime = runtimeHandle->runtime();
    auto &arrayBuffer = handle->entry()->buffer();
    auto length = checkedArrayBufferLength(arrayBuffer.size(jsRuntime));
    try {
      validateArrayBufferSnapshot(
        expo::dotnet::detail::isArrayBufferDetached(jsRuntime, arrayBuffer),
        length,
        checkedArrayBufferLength(handle->entry()->byteLength()));
    } catch (const std::invalid_argument &error) {
      return makeErrorResult(156, error.what());
    }
    return makeValueResult(expo::dotnet::ValueHandle::owned(runtimeHandle->stateRef(),
                                                            jsi::Value(jsRuntime, arrayBuffer)));
  } catch (const jsi::JSError &ex) {
    return makeErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                           javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeErrorResult(157, ex.what());
  } catch (...) {
    return makeErrorResult(158, "Unknown native exception while converting ArrayBuffer.");
  }
}

void releaseArrayBuffer(expo_jsi_array_buffer_handle handle)
{
  delete handle;
}

expo_jsi_weak_object_result createWeakObject(expo_jsi_runtime_handle runtime,
                                             expo_jsi_value_handle value)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_weak_object_result{0, nullptr, error};
  }
  try {
    auto &jsRuntime = runtimeHandle->runtime();
    auto object = checkedObject(jsRuntime, value);
    auto state = runtimeHandle->state();
    auto entry = std::make_shared<expo::dotnet::WeakObjectEntry>(
      state, expo::dotnet::detail::createWeakObjectPayload(jsRuntime, std::move(object)));
    auto entryId = registerLongLivedObject(runtime, entry);
    if (!entryId.has_value()) {
      return makeWeakObjectErrorResult(178, "Runtime connector is invalid.");
    }
    return makeWeakObjectResult(
      std::make_unique<expo::dotnet::WeakObjectHandle>(state, std::move(entry), *entryId));
  } catch (const jsi::JSError &ex) {
    return makeWeakObjectErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                                     javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeWeakObjectErrorResult(178, ex.what());
  } catch (...) {
    return makeWeakObjectErrorResult(179, "Unknown native exception while creating WeakObject.");
  }
}

expo_jsi_weak_object_lock_result lockWeakObject(expo_jsi_runtime_handle runtime,
                                                expo_jsi_weak_object_handle weakObject)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_weak_object_lock_result{0, 0, nullptr, error};
  }
  if (weakObject == nullptr) {
    return makeWeakObjectLockErrorResult(180, "WeakObject handle is null.");
  }
  try {
    if (weakObject->state() != runtimeHandle->state()) {
      return makeWeakObjectLockErrorResult(181,
                                           "WeakObject belongs to a different JavaScript runtime.");
    }
    auto object = weakObject->entry()->lock(runtimeHandle->runtime());
    if (!object.has_value()) {
      return makeWeakObjectLockNotFoundResult();
    }
    return makeWeakObjectLockResult(expo::dotnet::ValueHandle::owned(
      runtimeHandle->stateRef(), jsi::Value(runtimeHandle->runtime(), std::move(*object))));
  } catch (const jsi::JSError &ex) {
    return makeWeakObjectLockErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                                         javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeWeakObjectLockErrorResult(182, ex.what());
  } catch (...) {
    return makeWeakObjectLockErrorResult(183, "Unknown native exception while locking WeakObject.");
  }
}

void releaseWeakObject(expo_jsi_weak_object_handle weakObject)
{
  delete weakObject;
}

expo_jsi_mutable_buffer_result allocateMutableBuffer(int32_t length)
{
  if (length < 0) {
    return makeMutableBufferErrorResult(159, "MutableBuffer length is negative.");
  }
  try {
    auto buffer = std::make_shared<expo::dotnet::OwnedMutableBuffer>(static_cast<size_t>(length));
    return makeMutableBufferResult(
      std::make_unique<expo::dotnet::MutableBufferHandle>(std::move(buffer)), length);
  } catch (const std::exception &ex) {
    return makeMutableBufferErrorResult(160, ex.what());
  } catch (...) {
    return makeMutableBufferErrorResult(161,
                                        "Unknown native exception while allocating MutableBuffer.");
  }
}

expo_jsi_mutable_buffer_result copyMutableBuffer(const uint8_t *data, int32_t length)
{
  if (length < 0 || (data == nullptr && length > 0)) {
    return makeMutableBufferErrorResult(162, "MutableBuffer source is invalid.");
  }
  try {
    auto bytes = std::span<const uint8_t>(data, static_cast<size_t>(length));
    auto buffer = std::make_shared<expo::dotnet::OwnedMutableBuffer>(bytes);
    return makeMutableBufferResult(
      std::make_unique<expo::dotnet::MutableBufferHandle>(std::move(buffer)), length);
  } catch (const std::exception &ex) {
    return makeMutableBufferErrorResult(163, ex.what());
  } catch (...) {
    return makeMutableBufferErrorResult(164,
                                        "Unknown native exception while copying MutableBuffer.");
  }
}

expo_jsi_mutable_buffer_result cloneMutableBuffer(expo_jsi_mutable_buffer_handle handle)
{
  if (handle == nullptr) {
    return makeMutableBufferErrorResult(165, "MutableBuffer handle is null.");
  }
  try {
    return makeMutableBufferResult(
      std::make_unique<expo::dotnet::MutableBufferHandle>(handle->buffer()),
      checkedArrayBufferLength(handle->size()));
  } catch (const std::exception &ex) {
    return makeMutableBufferErrorResult(166, ex.what());
  } catch (...) {
    return makeMutableBufferErrorResult(167,
                                        "Unknown native exception while cloning MutableBuffer.");
  }
}

expo_jsi_byte_span_result getMutableBufferBytes(expo_jsi_mutable_buffer_handle handle)
{
  if (handle == nullptr) {
    return makeByteSpanErrorResult(168, "MutableBuffer handle is null.");
  }
  try {
    return makeByteSpanResult(handle->buffer()->data(), checkedArrayBufferLength(handle->size()));
  } catch (const std::exception &ex) {
    return makeByteSpanErrorResult(169, ex.what());
  } catch (...) {
    return makeByteSpanErrorResult(170,
                                   "Unknown native exception while reading MutableBuffer bytes.");
  }
}

template <auto CreateArrayBuffer>
expo_jsi_value_result convertMutableBuffer(expo_jsi_runtime_handle runtime,
                                           expo_jsi_mutable_buffer_handle handle)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_value_result{0, nullptr, error};
  }
  if (handle == nullptr) {
    return makeErrorResult(171, "MutableBuffer handle is null.");
  }
  try {
    auto arrayBuffer = CreateArrayBuffer(runtimeHandle->runtime(), handle->buffer());
    return makeValueResult(expo::dotnet::ValueHandle::owned(
      runtimeHandle->stateRef(), jsi::Value(runtimeHandle->runtime(), std::move(arrayBuffer))));
  } catch (const jsi::JSError &ex) {
    return makeErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                           javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeErrorResult(172, ex.what());
  } catch (...) {
    return makeErrorResult(173, "Unknown native exception while converting MutableBuffer.");
  }
}

expo_jsi_value_result mutableBufferAsValue(expo_jsi_runtime_handle runtime,
                                           expo_jsi_mutable_buffer_handle handle)
{
  return convertMutableBuffer<expo::dotnet::detail::createArrayBuffer>(runtime, handle);
}

void releaseMutableBuffer(expo_jsi_mutable_buffer_handle handle)
{
  delete handle;
}

expo_jsi_value_result valueRetainAs(expo_jsi_runtime_handle runtime,
                                    expo_jsi_value_handle value,
                                    expo_jsi_value_expectation expectation)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_value_result{0, nullptr, error};
  }
  if (value == nullptr) {
    return makeErrorResult(38, "Value handle is null.");
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    jsi::Value retained;
    switch (expectation) {
    case EXPO_JSI_EXPECT_OBJECT:
      retained = checkedObject(jsRuntime, value);
      break;
    case EXPO_JSI_EXPECT_ARRAY:
      retained = checkedArray(jsRuntime, value);
      break;
    case EXPO_JSI_EXPECT_FUNCTION:
      retained = checkedFunction(jsRuntime, value);
      break;
    default:
      return makeErrorResult(39, "Unknown value expectation.");
    }

    return makeValueResult(
      expo::dotnet::ValueHandle::owned(runtimeHandle->stateRef(), std::move(retained)));
  } catch (const jsi::JSError &ex) {
    return makeErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                           javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeErrorResult(40, ex.what());
  } catch (...) {
    return makeErrorResult(41, "Unknown native exception while retaining checked value.");
  }
}

expo_jsi_value_result createArray(expo_jsi_runtime_handle runtime, uint32_t length)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_value_result{0, nullptr, error};
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    auto array = jsi::Array(jsRuntime, length);
    return makeValueResult(
      expo::dotnet::ValueHandle::owned(runtimeHandle->stateRef(), jsi::Value(jsRuntime, array)));
  } catch (const jsi::JSError &ex) {
    return makeErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                           javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeErrorResult(63, ex.what());
  } catch (...) {
    return makeErrorResult(64, "Unknown native exception while creating array.");
  }
}

uint32_t arrayGetLength(expo_jsi_runtime_handle runtime,
                        expo_jsi_value_handle array,
                        expo_jsi_error *error)
{
  auto *runtimeHandle = tryRuntimeHandle(runtime, error);
  if (runtimeHandle == nullptr) {
    return 0;
  }
  if (array == nullptr) {
    writeError(error, 76, "Array handle is null.");
    return 0;
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    auto jsArray = checkedArray(jsRuntime, array);
    clearError(error);
    return static_cast<uint32_t>(jsArray.length(jsRuntime));
  } catch (const jsi::JSError &ex) {
    writeError(error,
               EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
               javaScriptExceptionMessage(runtimeHandle, ex).c_str());
    return 0;
  } catch (const std::exception &ex) {
    writeError(error, 77, ex.what());
    return 0;
  } catch (...) {
    writeError(error, 78, "Unknown native exception while reading array length.");
    return 0;
  }
}

expo_jsi_value_result arrayGetValueAtIndex(expo_jsi_runtime_handle runtime,
                                           expo_jsi_value_handle array,
                                           uint32_t index)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_value_result{0, nullptr, error};
  }
  if (array == nullptr) {
    return makeErrorResult(79, "Array handle is null.");
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    auto jsArray = checkedArray(jsRuntime, array);
    return makeValueResult(expo::dotnet::ValueHandle::owned(
      runtimeHandle->stateRef(), jsArray.getValueAtIndex(jsRuntime, index)));
  } catch (const jsi::JSError &ex) {
    return makeErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                           javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeErrorResult(80, ex.what());
  } catch (...) {
    return makeErrorResult(81, "Unknown native exception while reading array value.");
  }
}

expo_jsi_error arraySetValueAtIndex(expo_jsi_runtime_handle runtime,
                                    expo_jsi_value_handle array,
                                    uint32_t index,
                                    expo_jsi_value_handle value)
{
  auto *runtimeHandle = tryRuntimeHandle(runtime, nullptr);
  if (runtimeHandle == nullptr) {
    return makeError(82, "Runtime handle is invalid.");
  }
  if (array == nullptr) {
    return makeError(83, "Array handle is null.");
  }
  if (value == nullptr) {
    return makeError(84, "Value handle is null.");
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    auto jsArray = checkedArray(jsRuntime, array);
    jsArray.setValueAtIndex(jsRuntime, index, value->value());
    return makeOk();
  } catch (const jsi::JSError &ex) {
    return makeError(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                     javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeError(85, ex.what());
  } catch (...) {
    return makeError(86, "Unknown native exception while setting array value.");
  }
}

expo_jsi_promise_result createPromise(expo_jsi_runtime_handle runtime)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_promise_result{0, nullptr, error};
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    std::optional<jsi::Function> resolveFunction;
    std::optional<jsi::Function> rejectFunction;

    auto setup = jsi::Function::createFromHostFunction(
      jsRuntime,
      jsi::PropNameID::forAscii(jsRuntime, "promiseExecutor"),
      2,
      [&resolveFunction, &rejectFunction](jsi::Runtime &runtime,
                                          const jsi::Value &,
                                          const jsi::Value *arguments,
                                          size_t count) -> jsi::Value {
        if (count < 2 || !arguments[0].isObject() || !arguments[1].isObject()) {
          throw jsi::JSError(runtime, "Promise executor expected resolve and reject.");
        }

        auto resolveObject = arguments[0].asObject(runtime);
        auto rejectObject = arguments[1].asObject(runtime);
        if (!resolveObject.isFunction(runtime) || !rejectObject.isFunction(runtime)) {
          throw jsi::JSError(runtime, "Promise executor arguments must be functions.");
        }

        resolveFunction = resolveObject.asFunction(runtime);
        rejectFunction = rejectObject.asFunction(runtime);
        return jsi::Value::undefined();
      });

    auto promiseConstructor = jsRuntime.global().getPropertyAsFunction(jsRuntime, "Promise");
    auto promiseValue = promiseConstructor.callAsConstructor(jsRuntime, setup);
    if (!promiseValue.isObject() || !resolveFunction.has_value() || !rejectFunction.has_value()) {
      return makePromiseErrorResult(85, "Failed to create JavaScript promise.");
    }

    auto state = runtimeHandle->state();
    auto entry = std::make_shared<expo::dotnet::PromiseEntry>(
      state,
      std::make_unique<jsi::Object>(promiseValue.asObject(jsRuntime)),
      std::make_unique<jsi::Function>(std::move(*resolveFunction)),
      std::make_unique<jsi::Function>(std::move(*rejectFunction)));
    auto entryId = registerLongLivedObject(runtime, entry);
    if (!entryId.has_value())
      return makePromiseErrorResult(85, "Promise runtime is no longer active.");
    try {
      if (failNextPromiseHandleAllocation.exchange(false, std::memory_order_acq_rel))
        throw std::bad_alloc();
      return makePromiseResult(
        std::make_unique<expo::dotnet::PromiseHandle>(state, std::move(entry), *entryId));
    } catch (...) {
      state->longLivedObjects().completeRelease(*entryId, jsRuntime);
      throw;
    }
  } catch (const jsi::JSError &ex) {
    return makePromiseErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                                  javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makePromiseErrorResult(86, ex.what());
  } catch (...) {
    return makePromiseErrorResult(87, "Unknown native exception while creating promise.");
  }
}

expo_jsi_value_result promiseAsValue(expo_jsi_runtime_handle runtime,
                                     expo_jsi_promise_handle promise)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_value_result{0, nullptr, error};
  }
  if (promise == nullptr) {
    return makeErrorResult(88, "Promise handle is null.");
  }

  try {
    auto entry = promise->entry();
    return makeValueResult(expo::dotnet::ValueHandle::owned(
      runtimeHandle->stateRef(), entry->promiseValue(runtimeHandle->runtime())));
  } catch (const jsi::JSError &ex) {
    return makeErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                           javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeErrorResult(89, ex.what());
  } catch (...) {
    return makeErrorResult(90, "Unknown native exception while converting promise to value.");
  }
}

uint8_t isInstanceOfGlobalConstructor(expo_jsi_runtime_handle runtime,
                                      expo_jsi_value_handle value,
                                      const char *constructorName,
                                      int32_t nullValueErrorCode,
                                      int32_t exceptionErrorCode,
                                      int32_t unknownErrorCode,
                                      expo_jsi_error *error)
{
  auto *runtimeHandle = tryRuntimeHandle(runtime, error);
  if (runtimeHandle == nullptr) {
    return 0;
  }
  if (value == nullptr) {
    writeError(error, nullValueErrorCode, "Value handle is null.");
    return 0;
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    clearError(error);
    const auto &source = value->value();
    if (!source.isObject()) {
      return 0;
    }
    // Before the property read, because a getter can end the runtime, which frees the value.
    auto object = source.asObject(jsRuntime);

    auto constructorValue = jsRuntime.global().getProperty(jsRuntime, constructorName);
    if (!constructorValue.isObject()) {
      return 0;
    }

    auto constructorObject = constructorValue.asObject(jsRuntime);
    if (!constructorObject.isFunction(jsRuntime)) {
      return 0;
    }

    auto constructor = constructorObject.asFunction(jsRuntime);
    return object.instanceOf(jsRuntime, constructor) ? 1 : 0;
  } catch (const jsi::JSError &ex) {
    writeError(error,
               EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
               javaScriptExceptionMessage(runtimeHandle, ex).c_str());
    return 0;
  } catch (const std::exception &ex) {
    writeError(error, exceptionErrorCode, ex.what());
    return 0;
  } catch (...) {
    writeError(error, unknownErrorCode, "Unknown native exception while checking value type.");
    return 0;
  }
}

uint8_t isPromise(expo_jsi_runtime_handle runtime,
                  expo_jsi_value_handle value,
                  expo_jsi_error *error)
{
  return isInstanceOfGlobalConstructor(runtime, value, "Promise", 107, 108, 109, error);
}

uint8_t isError(expo_jsi_runtime_handle runtime, expo_jsi_value_handle value, expo_jsi_error *error)
{
  return isInstanceOfGlobalConstructor(runtime, value, "Error", 110, 111, 112, error);
}

expo_jsi_error promiseSettle(expo_jsi_runtime_handle runtime,
                             expo_jsi_promise_handle promise,
                             expo_jsi_promise_settlement settlement,
                             expo_jsi_value_handle value)
{
  auto *runtimeHandle = tryRuntimeHandle(runtime, nullptr);
  if (runtimeHandle == nullptr) {
    return makeError(91, "Runtime handle is invalid.");
  }
  if (promise == nullptr) {
    return makeError(92, "Promise handle is null.");
  }
  if (value == nullptr) {
    return makeError(93, "Value handle is null.");
  }

  try {
    auto entry = promise->entry();
    if (settlement == EXPO_JSI_PROMISE_RESOLVE) {
      entry->resolve(runtimeHandle->runtime(), value->value());
    } else if (settlement == EXPO_JSI_PROMISE_REJECT) {
      entry->reject(runtimeHandle->runtime(), value->value());
    } else {
      return makeError(94, "Unknown promise settlement.");
    }
    return makeOk();
  } catch (const jsi::JSError &ex) {
    return makeError(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                     javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeError(95, ex.what());
  } catch (...) {
    return makeError(96, "Unknown native exception while settling promise.");
  }
}

expo_jsi_error objectSetProperty(expo_jsi_runtime_handle runtime,
                                 expo_jsi_value_handle object,
                                 const char *name,
                                 int32_t name_len,
                                 expo_jsi_value_handle value)
{
  auto *runtimeHandle = tryRuntimeHandle(runtime, nullptr);
  if (runtimeHandle == nullptr) {
    return makeError(21, "Runtime handle is invalid.");
  }
  if (object == nullptr) {
    return makeError(22, "Value handle is null.");
  }
  if (name == nullptr || name_len < 0) {
    return makeError(23, "Property name is invalid.");
  }
  if (!isValidUtf8(reinterpret_cast<const uint8_t *>(name), name_len)) {
    return makeError(139, "Property name is not valid UTF-8.");
  }
  if (value == nullptr) {
    return makeError(24, "Value handle is null.");
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    auto propertyName = jsi::PropNameID::forUtf8(
      jsRuntime, reinterpret_cast<const uint8_t *>(name), static_cast<size_t>(name_len));
    auto jsObject = checkedObject(jsRuntime, object);
    jsObject.setProperty(jsRuntime, propertyName, value->value());
    return makeOk();
  } catch (const jsi::JSError &ex) {
    return makeError(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                     javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeError(25, ex.what());
  } catch (...) {
    return makeError(26, "Unknown native exception while setting object property.");
  }
}

expo_jsi_value_result objectGetProperty(expo_jsi_runtime_handle runtime,
                                        expo_jsi_value_handle object,
                                        const char *name,
                                        int32_t name_len)
{
  auto *runtimeHandle = tryRuntimeHandle(runtime, nullptr);
  if (runtimeHandle == nullptr) {
    return makeErrorResult(49, "Runtime handle is invalid.");
  }
  if (object == nullptr) {
    return makeErrorResult(50, "Value handle is null.");
  }
  if (name == nullptr || name_len < 0) {
    return makeErrorResult(51, "Property name is invalid.");
  }
  if (!isValidUtf8(reinterpret_cast<const uint8_t *>(name), name_len)) {
    return makeErrorResult(140, "Property name is not valid UTF-8.");
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    auto propertyName = jsi::PropNameID::forUtf8(
      jsRuntime, reinterpret_cast<const uint8_t *>(name), static_cast<size_t>(name_len));
    auto jsObject = checkedObject(jsRuntime, object);
    return makeValueResult(expo::dotnet::ValueHandle::owned(
      runtimeHandle->stateRef(), jsObject.getProperty(jsRuntime, propertyName)));
  } catch (const jsi::JSError &ex) {
    return makeErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                           javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeErrorResult(52, ex.what());
  } catch (...) {
    return makeErrorResult(53, "Unknown native exception while getting object property.");
  }
}

expo_jsi_property_names_result objectGetOwnPropertyNames(expo_jsi_runtime_handle runtime,
                                                         expo_jsi_value_handle object)
{
  auto *runtimeHandle = tryRuntimeHandle(runtime, nullptr);
  if (runtimeHandle == nullptr) {
    return makePropertyNamesErrorResult(97, "Runtime handle is invalid.");
  }
  if (object == nullptr) {
    return makePropertyNamesErrorResult(98, "Value handle is null.");
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    auto jsObject = checkedObject(jsRuntime, object);
    auto objectConstructor = jsRuntime.global().getPropertyAsObject(jsRuntime, "Object");
    auto getOwnPropertyNames =
      objectConstructor.getPropertyAsFunction(jsRuntime, "getOwnPropertyNames");
    auto propertyNamesValue = getOwnPropertyNames.call(jsRuntime, jsi::Value(jsRuntime, jsObject));
    auto propertyNames = propertyNamesValue.asObject(jsRuntime).asArray(jsRuntime);
    auto length = propertyNames.size(jsRuntime);
    auto buffer = std::make_unique<PropertyNamesResultBuffer>();
    buffer->strings.reserve(length);
    buffer->names.reserve(length);

    for (size_t index = 0; index < length; index++) {
      auto nameValue = propertyNames.getValueAtIndex(jsRuntime, index);
      buffer->strings.push_back(nameValue.asString(jsRuntime).utf8(jsRuntime));
    }

    for (const auto &name : buffer->strings) {
      buffer->names.push_back(expo_jsi_property_name{
        reinterpret_cast<const uint8_t *>(name.data()),
        static_cast<int32_t>(name.size()),
      });
    }

    return makePropertyNamesResult(std::move(buffer));
  } catch (const jsi::JSError &ex) {
    return makePropertyNamesErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                                        javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makePropertyNamesErrorResult(99, ex.what());
  } catch (...) {
    return makePropertyNamesErrorResult(
      100, "Unknown native exception while getting object property names.");
  }
}

expo_jsi_native_state_result makeNativeStateResult(expo_jsi_native_state_token token)
{
  return expo_jsi_native_state_result{1, 1, token, makeOk()};
}

expo_jsi_native_state_result makeNativeStateNotFoundResult()
{
  return expo_jsi_native_state_result{1, 0, expo_jsi_native_state_token{0, 0, 0}, makeOk()};
}

expo_jsi_native_state_result makeNativeStateErrorResult(int32_t code, const char *message)
{
  return expo_jsi_native_state_result{
    0,
    0,
    expo_jsi_native_state_token{0, 0, 0},
    makeError(code, message),
  };
}

std::shared_ptr<ManagedNativeStateBag> getNativeStateBag(jsi::Runtime &runtime,
                                                         jsi::Object &object,
                                                         bool create)
{
  if (object.hasNativeState<ManagedNativeStateBag>(runtime)) {
    return object.getNativeState<ManagedNativeStateBag>(runtime);
  }
  if (object.hasNativeState<jsi::NativeState>(runtime)) {
    throw std::runtime_error("JavaScript object has incompatible native state.");
  }
  if (!create) {
    return nullptr;
  }

  auto bag = std::make_shared<ManagedNativeStateBag>();
  object.setNativeState(runtime, bag);
  return bag;
}

expo_jsi_error objectSetNativeState(expo_jsi_runtime_handle runtime,
                                    expo_jsi_value_handle object,
                                    expo_jsi_native_state_token token,
                                    void *releaseContext,
                                    expo_jsi_release_native_state_fn release)
{
  auto *runtimeHandle = tryRuntimeHandle(runtime, nullptr);
  if (runtimeHandle == nullptr) {
    return makeError(122, "Runtime handle is invalid.");
  }
  if (object == nullptr) {
    return makeError(123, "Value handle is null.");
  }
  if (token.type_id == 0 || token.registry_id == 0 || token.generation == 0) {
    return makeError(124, "NativeState token is invalid.");
  }
  if (release == nullptr) {
    return makeError(125, "NativeState release callback is null.");
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    auto jsObject = checkedObject(jsRuntime, object);
    auto bag = getNativeStateBag(jsRuntime, jsObject, true);
    bag->set(ManagedNativeStateEntry(token, releaseContext, release));
    return makeOk();
  } catch (const jsi::JSError &ex) {
    return makeError(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                     javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeError(126, ex.what());
  } catch (...) {
    return makeError(127, "Unknown native exception while setting object native state.");
  }
}

expo_jsi_native_state_result objectGetNativeState(expo_jsi_runtime_handle runtime,
                                                  expo_jsi_value_handle object,
                                                  uint64_t typeId)
{
  auto *runtimeHandle = tryRuntimeHandle(runtime, nullptr);
  if (runtimeHandle == nullptr) {
    return makeNativeStateErrorResult(128, "Runtime handle is invalid.");
  }
  if (object == nullptr) {
    return makeNativeStateErrorResult(129, "Value handle is null.");
  }
  if (typeId == 0) {
    return makeNativeStateErrorResult(130, "NativeState type id is invalid.");
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    auto jsObject = checkedObject(jsRuntime, object);
    auto bag = getNativeStateBag(jsRuntime, jsObject, false);
    if (bag == nullptr) {
      return makeNativeStateNotFoundResult();
    }

    auto *entry = bag->get(typeId);
    return entry == nullptr ? makeNativeStateNotFoundResult() : makeNativeStateResult(entry->token);
  } catch (const jsi::JSError &ex) {
    return makeNativeStateErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                                      javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeNativeStateErrorResult(131, ex.what());
  } catch (...) {
    return makeNativeStateErrorResult(
      132, "Unknown native exception while getting object native state.");
  }
}

expo_jsi_error objectClearNativeState(expo_jsi_runtime_handle runtime,
                                      expo_jsi_value_handle object,
                                      uint64_t typeId)
{
  auto *runtimeHandle = tryRuntimeHandle(runtime, nullptr);
  if (runtimeHandle == nullptr) {
    return makeError(133, "Runtime handle is invalid.");
  }
  if (object == nullptr) {
    return makeError(134, "Value handle is null.");
  }
  if (typeId == 0) {
    return makeError(135, "NativeState type id is invalid.");
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    auto jsObject = checkedObject(jsRuntime, object);
    auto bag = getNativeStateBag(jsRuntime, jsObject, false);
    if (bag != nullptr) {
      bag->clear(typeId);
    }
    return makeOk();
  } catch (const jsi::JSError &ex) {
    return makeError(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                     javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeError(136, ex.what());
  } catch (...) {
    return makeError(137, "Unknown native exception while clearing object native state.");
  }
}

expo_jsi_error objectSetExternalMemoryPressure(expo_jsi_runtime_handle runtime,
                                               expo_jsi_value_handle object,
                                               uint64_t amount)
{
  auto *runtimeHandle = tryRuntimeHandle(runtime, nullptr);
  if (runtimeHandle == nullptr) {
    return makeError(184, "Runtime handle is invalid.");
  }
  if (object == nullptr) {
    return makeError(185, "Value handle is null.");
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    auto jsObject = checkedObject(jsRuntime, object);
    if constexpr (sizeof(size_t) < sizeof(uint64_t)) {
      if (amount > std::numeric_limits<size_t>::max()) {
        return makeOk();
      }
    }
    // @ref docs/specs/runtime-and-abi.md "Object External Memory Pressure ABI"
    // The amount is a hint. Hermes throws for a proxy, for an amount above 32 bits, and for an
    // amount above its heap limit; the caller gets success in each case.
    try {
      jsObject.setExternalMemoryPressure(jsRuntime, static_cast<size_t>(amount));
    } catch (...) {
    }
    return makeOk();
  } catch (const jsi::JSError &ex) {
    return makeError(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                     javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeError(186, ex.what());
  } catch (...) {
    return makeError(187, "Unknown native exception while setting external memory pressure.");
  }
}

expo_jsi_value_result callFunction(expo_jsi_runtime_handle runtime,
                                   expo_jsi_value_handle function,
                                   const expo_jsi_value_handle *arguments,
                                   uint32_t argumentCount)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_value_result{0, nullptr, error};
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    auto jsFunction = checkedFunction(jsRuntime, function);
    auto copiedArguments = copyCallArguments(jsRuntime, arguments, argumentCount);
    const jsi::Value *argumentData = copiedArguments.empty() ? nullptr : copiedArguments.data();
    auto result = jsFunction.call(jsRuntime, argumentData, copiedArguments.size());
    return makeValueResult(
      expo::dotnet::ValueHandle::owned(runtimeHandle->stateRef(), std::move(result)));
  } catch (const jsi::JSError &ex) {
    return makeErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                           javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeErrorResult(105, ex.what());
  } catch (...) {
    return makeErrorResult(106, "Unknown native exception while calling function.");
  }
}

expo_jsi_value_result callFunctionWithThis(expo_jsi_runtime_handle runtime,
                                           expo_jsi_value_handle function,
                                           expo_jsi_value_handle thisObject,
                                           const expo_jsi_value_handle *arguments,
                                           uint32_t argumentCount)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_value_result{0, nullptr, error};
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    auto jsFunction = checkedFunction(jsRuntime, function);
    auto receiver = checkedObject(jsRuntime, thisObject);
    auto copiedArguments = copyCallArguments(jsRuntime, arguments, argumentCount);
    const jsi::Value *argumentData = copiedArguments.empty() ? nullptr : copiedArguments.data();
    auto result =
      jsFunction.callWithThis(jsRuntime, receiver, argumentData, copiedArguments.size());
    return makeValueResult(
      expo::dotnet::ValueHandle::owned(runtimeHandle->stateRef(), std::move(result)));
  } catch (const jsi::JSError &ex) {
    return makeErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                           javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeErrorResult(107, ex.what());
  } catch (...) {
    return makeErrorResult(108, "Unknown native exception while calling function with this.");
  }
}

expo_jsi_value_result callFunctionAsConstructor(expo_jsi_runtime_handle runtime,
                                                expo_jsi_value_handle function,
                                                const expo_jsi_value_handle *arguments,
                                                uint32_t argumentCount)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_value_result{0, nullptr, error};
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    auto jsFunction = checkedFunction(jsRuntime, function);
    auto copiedArguments = copyCallArguments(jsRuntime, arguments, argumentCount);
    const jsi::Value *argumentData = copiedArguments.empty() ? nullptr : copiedArguments.data();
    auto result = jsFunction.callAsConstructor(jsRuntime, argumentData, copiedArguments.size());
    return makeValueResult(
      expo::dotnet::ValueHandle::owned(runtimeHandle->stateRef(), std::move(result)));
  } catch (const jsi::JSError &ex) {
    return makeErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                           javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeErrorResult(109, ex.what());
  } catch (...) {
    return makeErrorResult(110, "Unknown native exception while calling function as constructor.");
  }
}

std::string copyAndReleaseErrorMessage(expo_jsi_error error, const char *fallback)
{
  std::string message;
  if (error.message != nullptr && error.message_len > 0) {
    message.assign(error.message, static_cast<size_t>(error.message_len));
  }
  if (error.release != nullptr) {
    error.release(error.release_context);
  }
  return message.empty() ? std::string(fallback) : message;
}

// Makes a callback result with a borrowed handle a result without a value. The
// bridge owns borrowed handles, and one can be on the stack of a call that still
// runs, so nothing may delete it through the result.
// @ref docs/specs/runtime-and-abi.md "Callback Results Own Their Value Handle"
expo_jsi_value_result withoutBorrowedValue(expo_jsi_value_result result) noexcept
{
  if (result.value != nullptr && !result.value->isOwned()) {
    result.value = nullptr;
  }
  return result;
}

// Moves the value out of a result and frees its handle. It clears the pointer
// first, so a catch block that deletes the handle does not delete it twice.
jsi::Value takeValue(expo_jsi_value_result &result) noexcept
{
  return expo::dotnet::ValueHandle::take(
    std::unique_ptr<expo::dotnet::ValueHandle>(std::exchange(result.value, nullptr)));
}

class ManagedHostObject final : public jsi::HostObject {
public:
  ManagedHostObject(expo_jsi_runtime_handle runtime,
                    expo_jsi_host_object_get_fn get,
                    expo_jsi_host_object_set_fn set,
                    expo_jsi_host_object_get_property_names_fn getPropertyNames,
                    void *callbackContext,
                    expo_jsi_release_callback_context_fn releaseContext)
    : runtime_(runtime),
      get_(get),
      set_(set),
      getPropertyNames_(getPropertyNames),
      callbackContext_(callbackContext),
      releaseContext_(releaseContext)
  {
  }

  ~ManagedHostObject() override
  {
    if (releaseContext_ != nullptr && callbackContext_ != nullptr) {
      releaseContext_(callbackContext_);
    }
  }

  jsi::Value get(jsi::Runtime &runtime, const jsi::PropNameID &name) override
  {
    expo::dotnet::ActiveRuntimeScope scope(runtime_->stateRef(), runtime);
    auto propertyName = name.utf8(runtime);
    auto result = withoutBorrowedValue(get_(
      callbackContext_, runtime_, propertyName.data(), static_cast<int32_t>(propertyName.size())));
    if (result.ok == 0 || result.value == nullptr) {
      delete result.value;
      throw jsi::JSError(
        runtime, copyAndReleaseErrorMessage(result.error, "Managed host object getter failed."));
    }

    return takeValue(result);
  }

  void set(jsi::Runtime &runtime, const jsi::PropNameID &name, const jsi::Value &value) override
  {
    expo::dotnet::ActiveRuntimeScope scope(runtime_->stateRef(), runtime);
    auto propertyName = name.utf8(runtime);
    if (set_ == nullptr) {
      throw jsi::JSError(runtime,
                         "Cannot set property '" + propertyName + "' on a read-only host object.");
    }

    auto valueHandle = expo::dotnet::ValueHandle::borrowed(value);
    auto error = set_(callbackContext_,
                      runtime_,
                      propertyName.data(),
                      static_cast<int32_t>(propertyName.size()),
                      valueHandle.get());
    if (error.code != 0) {
      throw jsi::JSError(runtime,
                         copyAndReleaseErrorMessage(error, "Managed host object setter failed."));
    }
  }

  std::vector<jsi::PropNameID> getPropertyNames(jsi::Runtime &runtime) override
  {
    expo::dotnet::ActiveRuntimeScope scope(runtime_->stateRef(), runtime);
    if (getPropertyNames_ == nullptr) {
      return {};
    }

    auto result = getPropertyNames_(callbackContext_, runtime_);
    if (result.ok == 0) {
      throw jsi::JSError(
        runtime,
        copyAndReleaseErrorMessage(result.error, "Managed host object property names failed."));
    }

    struct ResultReleaseGuard {
      expo_jsi_property_names_result *result;

      ~ResultReleaseGuard()
      {
        if (result != nullptr && result->release != nullptr) {
          result->release(result->release_context);
        }
      }

      void release()
      {
        if (result != nullptr && result->release != nullptr) {
          result->release(result->release_context);
          result = nullptr;
        }
      }
    } releaseGuard{&result};

    if (result.count < 0) {
      throw jsi::JSError(runtime, "Managed host object returned a negative property count.");
    }
    if (result.count > 0 && result.names == nullptr) {
      throw jsi::JSError(runtime, "Managed host object returned null property names.");
    }

    std::vector<jsi::PropNameID> names;
    names.reserve(static_cast<size_t>(result.count));
    for (int32_t index = 0; index < result.count; index++) {
      auto propertyName = result.names[index];
      if (propertyName.length < 0 || (propertyName.length > 0 && propertyName.data == nullptr)) {
        throw jsi::JSError(runtime, "Managed host object returned an invalid property name.");
      }
      if (!isValidUtf8(propertyName.data, propertyName.length)) {
        throw jsi::JSError(runtime,
                           "Managed host object returned a property name that is not valid UTF-8.");
      }
      names.push_back(jsi::PropNameID::forUtf8(
        runtime, propertyName.data, static_cast<size_t>(propertyName.length)));
    }

    releaseGuard.release();
    return names;
  }

private:
  expo_jsi_runtime_handle runtime_;
  expo_jsi_host_object_get_fn get_;
  expo_jsi_host_object_set_fn set_;
  expo_jsi_host_object_get_property_names_fn getPropertyNames_;
  void *callbackContext_;
  expo_jsi_release_callback_context_fn releaseContext_;
};

class ScheduledTaskContext final {
public:
  ScheduledTaskContext(expo_jsi_runtime_handle runtime,
                       expo_jsi_task_callback_fn callback,
                       void *taskContext,
                       expo_jsi_release_task_context_fn releaseTaskContext)
    : runtime_(runtime),
      callback_(callback),
      taskContext_(taskContext),
      releaseTaskContext_(releaseTaskContext)
  {
  }

  ~ScheduledTaskContext()
  {
    releaseOnce();
  }

  void invoke(jsi::Runtime &runtime)
  {
    expo::dotnet::ActiveRuntimeScope scope(runtime_->stateRef(), runtime);
    try {
      callback_(taskContext_);
      releaseOnce();
    } catch (...) {
      releaseOnce();
      throw;
    }
  }

private:
  void releaseOnce() noexcept
  {
    if (released_) {
      return;
    }
    released_ = true;
    if (releaseTaskContext_ != nullptr) {
      releaseTaskContext_(taskContext_);
    }
  }

  // Null only in a task that fails its handle check, which never runs.
  expo_jsi_runtime_handle runtime_;
  expo_jsi_task_callback_fn callback_;
  void *taskContext_;
  expo_jsi_release_task_context_fn releaseTaskContext_;
  bool released_ = false;
};

std::shared_ptr<ScheduledTaskContext> makeScheduledTaskContext(
  expo_jsi_runtime_handle runtime,
  expo_jsi_task_callback_fn callback,
  void *taskContext,
  expo_jsi_release_task_context_fn releaseTaskContext)
{
  try {
    return std::make_shared<ScheduledTaskContext>(
      runtime, callback, taskContext, releaseTaskContext);
  } catch (...) {
    if (releaseTaskContext != nullptr) {
      releaseTaskContext(taskContext);
    }
    throw;
  }
}

// Managed code reads and writes this layout, also on 32-bit targets.
static_assert(sizeof(expo_jsi_slot) == 16);
static_assert(offsetof(expo_jsi_slot, as) == 8);

constexpr const char *kHostFunctionFailedMessage = "Managed host function failed.";

// The text that managed code makes for an ABI entry that fails because the runtime ended. A call
// can need no ABI entry, so the bridge makes the same check and gives the same text.
// @ref docs/specs/host-functions-and-errors.md "Calls After The Runtime Ended"
constexpr const char *kRuntimeEndedMessage =
  "System.InvalidOperationException: Native JSI error 2: Runtime connector is invalid.";

// The arguments of a call that need no heap memory.
constexpr size_t kInlineArgumentCount = 8;

constexpr uint8_t kParameterFlags = EXPO_JSI_PARAM_ACCEPTS_UNDEFINED | EXPO_JSI_PARAM_ACCEPTS_NULL;

// The string of a STRING slot. No value for invalid data. The bytes are not checked: managed code
// encodes them strictly.
// @ref docs/specs/runtime-and-abi.md "UTF-8 String Contract"
std::optional<jsi::String> stringOfSlot(jsi::Runtime &runtime, const expo_jsi_slot &slot)
{
  if (slot.length == 0) {
    return jsi::String::createFromAscii(runtime, "", 0);
  }
  if (slot.as.utf8 == nullptr ||
      slot.length > static_cast<uint32_t>(std::numeric_limits<int32_t>::max())) {
    return std::nullopt;
  }
  return jsi::String::createFromUtf8(runtime, slot.as.utf8, slot.length);
}

// The slots of one call and what they point to. It is on the stack of the call, so nested calls
// share nothing.
template <bool HasStrings> class ArgumentFrame final {
public:
  explicit ArgumentFrame(size_t count)
  {
    if (count > kInlineArgumentCount) {
      heapSlots_ = std::unique_ptr<expo_jsi_slot[]>(new expo_jsi_slot[count]);
      heapHandles_ = std::unique_ptr<HandleStorage[]>(new HandleStorage[count]);
      slots_ = heapSlots_.get();
      handles_ = heapHandles_.get();
      if constexpr (HasStrings) {
        heapStrings_ = std::make_unique<std::string[]>(count);
        strings_ = heapStrings_.get();
      }
    }
  }

  ArgumentFrame(const ArgumentFrame &) = delete;
  ArgumentFrame &operator=(const ArgumentFrame &) = delete;

  const expo_jsi_slot *slots() const noexcept
  {
    return slots_;
  }

  void setValue(size_t index, const jsi::Value &value) noexcept
  {
    auto &slot = slots_[index];
    slot.tag = EXPO_JSI_SLOT_VALUE;
    slot.length = 0;
    slot.as.value = new (&handles_[index])
      expo::dotnet::ValueHandle(expo::dotnet::ValueHandle::borrowedInPlace(value));
  }

  // Runs no JavaScript. An argument that is not of the declared kind becomes a VALUE, so managed
  // code has the only implementation of the type errors.
  void set(jsi::Runtime &runtime, size_t index, uint8_t parameter, const jsi::Value &value)
  {
    auto &slot = slots_[index];
    const auto kind = parameter & ~kParameterFlags;
    slot.length = 0;
    if (kind == EXPO_JSI_SLOT_NUMBER && value.isNumber()) {
      slot.tag = EXPO_JSI_SLOT_NUMBER;
      slot.as.number = value.getNumber();
      return;
    }
    if (kind == EXPO_JSI_SLOT_BOOL && value.isBool()) {
      slot.tag = EXPO_JSI_SLOT_BOOL;
      slot.as.boolean = value.getBool() ? 1 : 0;
      return;
    }
    if constexpr (HasStrings) {
      if (kind == EXPO_JSI_SLOT_STRING && value.isString() && setString(runtime, index, value)) {
        return;
      }
    }
    if ((parameter & EXPO_JSI_PARAM_ACCEPTS_UNDEFINED) != 0 && value.isUndefined()) {
      slot.tag = EXPO_JSI_SLOT_UNDEFINED;
      return;
    }
    if ((parameter & EXPO_JSI_PARAM_ACCEPTS_NULL) != 0 && value.isNull()) {
      slot.tag = EXPO_JSI_SLOT_NULL;
      return;
    }
    setValue(index, value);
  }

private:
  // Nothing destroys the handles, because a borrowed handle owns nothing. The destructor would cost
  // time for each argument.
  struct alignas(expo::dotnet::ValueHandle) HandleStorage {
    std::byte bytes[sizeof(expo::dotnet::ValueHandle)];
  };

  // The string stays at a fixed address, because a short string has its bytes inside the object.
  // Gives false for a string that managed code must read through the ABI, which reports the
  // failure.
  bool setString(jsi::Runtime &runtime, size_t index, const jsi::Value &value) noexcept
  {
    try {
      auto &text = strings_[index];
      text = value.getString(runtime).utf8(runtime);
      if (text.size() > static_cast<size_t>(std::numeric_limits<int32_t>::max())) {
        return false;
      }
      auto &slot = slots_[index];
      slot.tag = EXPO_JSI_SLOT_STRING;
      slot.length = static_cast<uint32_t>(text.size());
      slot.as.utf8 = reinterpret_cast<const uint8_t *>(text.data());
      return true;
    } catch (...) {
      return false;
    }
  }

  // Not initialized: a call writes only the slots and the handles that it uses.
  expo_jsi_slot inlineSlots_[kInlineArgumentCount];
  HandleStorage inlineHandles_[kInlineArgumentCount];
  // A signature without strings does not pay for their construction.
  std::array<std::string, HasStrings ? kInlineArgumentCount : 0> inlineStrings_;
  std::unique_ptr<expo_jsi_slot[]> heapSlots_;
  std::unique_ptr<HandleStorage[]> heapHandles_;
  std::unique_ptr<std::string[]> heapStrings_;
  expo_jsi_slot *slots_ = inlineSlots_;
  HandleStorage *handles_ = inlineHandles_;
  std::string *strings_ = inlineStrings_.data();
};

// The result of one call. Releases what the callback gave to the bridge once, also when JSI throws.
struct HostFunctionResult final {
  HostFunctionResult() = default;
  HostFunctionResult(const HostFunctionResult &) = delete;
  HostFunctionResult &operator=(const HostFunctionResult &) = delete;

  ~HostFunctionResult()
  {
    if (raw.slot.tag == EXPO_JSI_SLOT_STRING && raw.release != nullptr) {
      raw.release(raw.slot.as.utf8, raw.slot.length, raw.capacity);
    }
    if (hasOwnedValue()) {
      delete raw.slot.as.value;
    }
    if (raw.error.release != nullptr) {
      raw.error.release(raw.error.release_context);
    }
  }

  // The bridge owns borrowed handles, and one can be on the stack of a call that still runs, so
  // nothing takes or deletes one through the result.
  // @ref docs/specs/runtime-and-abi.md "Callback Results Own Their Value Handle"
  bool hasOwnedValue() const noexcept
  {
    return raw.slot.tag == EXPO_JSI_SLOT_VALUE && raw.slot.as.value != nullptr &&
           raw.slot.as.value->isOwned();
  }

  jsi::Value takeOwnedValue() noexcept
  {
    return expo::dotnet::ValueHandle::take(
      std::unique_ptr<expo::dotnet::ValueHandle>(std::exchange(raw.slot.as.value, nullptr)));
  }

  expo_jsi_host_function_result raw{};
};

class HostFunctionContext final {
public:
  HostFunctionContext(const expo_jsi_signature *signature,
                      expo_jsi_host_function_callback_fn callback,
                      void *callbackContext,
                      expo_jsi_release_callback_context_fn releaseCallbackContext,
                      expo_jsi_runtime_handle runtimeHandle)
    : callback_(callback),
      callbackContext_(callbackContext),
      releaseCallbackContext_(releaseCallbackContext),
      runtimeHandle_(runtimeHandle)
  {
    if (signature != nullptr && signature->param_count > 0) {
      parameters_.assign(signature->params, signature->params + signature->param_count);
    }
  }

  HostFunctionContext(const HostFunctionContext &) = delete;
  HostFunctionContext &operator=(const HostFunctionContext &) = delete;

  ~HostFunctionContext()
  {
    if (releaseCallbackContext_ != nullptr && callbackContext_ != nullptr) {
      releaseCallbackContext_(callbackContext_);
    }
  }

  template <bool HasStrings>
  jsi::Value callWithSignature(jsi::Runtime &runtime,
                               const jsi::Value &thisValue,
                               const jsi::Value *arguments,
                               size_t count) const
  {
    return inCallback(runtime, [&]() {
      // The callback can work without an ABI entry, so nothing else would stop a call after the end
      // of the runtime.
      requireActiveRuntime(runtime);
      const auto slotCount = std::min(count, parameters_.size());
      ArgumentFrame<HasStrings> frame(slotCount);
      for (size_t index = 0; index < slotCount; index++) {
        frame.set(runtime, index, parameters_[index], arguments[index]);
      }
      return invoke(runtime, thisValue, frame.slots(), slotCount, count);
    });
  }

  jsi::Value callVariadic(jsi::Runtime &runtime,
                          const jsi::Value &thisValue,
                          const jsi::Value *arguments,
                          size_t count) const
  {
    return inCallback(runtime, [&]() {
      ArgumentFrame<false> frame(count);
      for (size_t index = 0; index < count; index++) {
        frame.setValue(index, arguments[index]);
      }
      return invoke(runtime, thisValue, frame.slots(), count, count);
    });
  }

private:
  template <typename Body> jsi::Value inCallback(jsi::Runtime &runtime, Body body) const
  {
    expo::dotnet::ActiveRuntimeScope scope(runtimeHandle_->stateRef(), runtime);
    try {
      return body();
    } catch (const jsi::JSError &) {
      throw;
    } catch (const std::exception &ex) {
      throw jsi::JSError(runtime, ex.what());
    }
  }

  // Makes the check that each ABI entry makes, and also drains the pending releases as an entry
  // does.
  void requireActiveRuntime(jsi::Runtime &runtime) const
  {
    try {
      runtimeHandle_->drainDeferredReleases(runtimeHandle_->runtime());
    } catch (const std::exception &) {
      throw jsi::JSError(runtime, kRuntimeEndedMessage);
    }
  }

  jsi::Value invoke(jsi::Runtime &runtime,
                    const jsi::Value &thisValue,
                    const expo_jsi_slot *slots,
                    size_t slotCount,
                    size_t argumentCount) const
  {
    auto thisHandle = expo::dotnet::ValueHandle::borrowedInPlace(thisValue);
    HostFunctionResult result;
    const auto status = callback_(callbackContext_,
                                  runtimeHandle_,
                                  &thisHandle,
                                  slots,
                                  static_cast<uint32_t>(slotCount),
                                  static_cast<uint32_t>(argumentCount),
                                  &result.raw);
    if (status == EXPO_JSI_HOST_FUNCTION_RETURN) {
      return toJavaScript(runtime, result);
    }
    // @ref docs/specs/runtime-and-abi.md "Host-Function Results Can Carry A Thrown Value"
    if (status == EXPO_JSI_HOST_FUNCTION_THROW_VALUE && result.hasOwnedValue()) {
      throw jsi::JSError(runtime, result.takeOwnedValue());
    }
    throw jsi::JSError(
      runtime,
      copyAndReleaseErrorMessage(std::exchange(result.raw.error, {}), kHostFunctionFailedMessage));
  }

  jsi::Value toJavaScript(jsi::Runtime &runtime, HostFunctionResult &result) const
  {
    if (result.hasOwnedValue()) {
      return result.takeOwnedValue();
    }
    const auto &slot = result.raw.slot;
    // The callback or another thread can end the runtime during the call.
    if (slot.tag != EXPO_JSI_SLOT_VALUE) {
      requireActiveRuntime(runtime);
    }
    switch (slot.tag) {
    case EXPO_JSI_SLOT_UNDEFINED:
      return jsi::Value::undefined();
    case EXPO_JSI_SLOT_NULL:
      return jsi::Value::null();
    case EXPO_JSI_SLOT_BOOL:
      return jsi::Value(slot.as.boolean != 0);
    case EXPO_JSI_SLOT_NUMBER:
      return jsi::Value(slot.as.number);
    case EXPO_JSI_SLOT_STRING:
      if (auto text = stringOfSlot(runtime, slot)) {
        return std::move(*text);
      }
      break;
    default:
      break;
    }
    throw jsi::JSError(
      runtime,
      copyAndReleaseErrorMessage(std::exchange(result.raw.error, {}), kHostFunctionFailedMessage));
  }

  std::vector<uint8_t> parameters_;
  expo_jsi_host_function_callback_fn callback_;
  void *callbackContext_;
  expo_jsi_release_callback_context_fn releaseCallbackContext_;
  expo_jsi_runtime_handle runtimeHandle_;
};

// Selects the call form once, when the function is made.
jsi::HostFunctionType hostFunctionOf(const expo_jsi_signature *signature,
                                     std::shared_ptr<HostFunctionContext> context)
{
  if (signature == nullptr) {
    return [context = std::move(context)](jsi::Runtime &runtime,
                                          const jsi::Value &thisValue,
                                          const jsi::Value *arguments,
                                          size_t count) {
      return context->callVariadic(runtime, thisValue, arguments, count);
    };
  }
  const auto hasStrings = std::any_of(
    signature->params, signature->params + signature->param_count, [](uint8_t parameter) {
      return (parameter & ~kParameterFlags) == EXPO_JSI_SLOT_STRING;
    });
  if (hasStrings) {
    return [context = std::move(context)](jsi::Runtime &runtime,
                                          const jsi::Value &thisValue,
                                          const jsi::Value *arguments,
                                          size_t count) {
      return context->callWithSignature<true>(runtime, thisValue, arguments, count);
    };
  }
  return [context = std::move(context)](jsi::Runtime &runtime,
                                        const jsi::Value &thisValue,
                                        const jsi::Value *arguments,
                                        size_t count) {
    return context->callWithSignature<false>(runtime, thisValue, arguments, count);
  };
}

expo_jsi_value_result createHostFunction(
  expo_jsi_runtime_handle runtime,
  const char *name,
  int32_t name_len,
  uint32_t length,
  const expo_jsi_signature *signature,
  expo_jsi_host_function_callback_fn callback,
  void *callback_context,
  expo_jsi_release_callback_context_fn release_callback_context)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_value_result{0, nullptr, error};
  }
  if (callback == nullptr) {
    return makeErrorResult(27, "Host function callback is null.");
  }
  if (name == nullptr || name_len < 0) {
    return makeErrorResult(28, "Host function name is invalid.");
  }
  if (!isValidUtf8(reinterpret_cast<const uint8_t *>(name), name_len)) {
    return makeErrorResult(141, "Host function name is not valid UTF-8.");
  }
  if (signature != nullptr) {
    if (signature->params == nullptr && signature->param_count > 0) {
      return makeErrorResult(189, "Host function signature has no parameter kinds.");
    }
    for (uint32_t index = 0; index < signature->param_count; index++) {
      const auto kind = signature->params[index] & ~kParameterFlags;
      if (kind < EXPO_JSI_SLOT_BOOL || kind > EXPO_JSI_SLOT_VALUE) {
        return makeErrorResult(190, "Host function signature has an unknown parameter kind.");
      }
    }
  }

  try {
    auto &jsRuntime = runtimeHandle->runtime();
    auto context = std::make_shared<HostFunctionContext>(
      signature, callback, callback_context, release_callback_context, runtime);
    auto function = jsi::Function::createFromHostFunction(
      jsRuntime,
      jsi::PropNameID::forUtf8(jsRuntime, std::string(name, static_cast<size_t>(name_len))),
      length,
      hostFunctionOf(signature, std::move(context)));

    return makeValueResult(
      expo::dotnet::ValueHandle::owned(runtimeHandle->stateRef(), jsi::Value(jsRuntime, function)));
  } catch (const jsi::JSError &ex) {
    return makeErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                           javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    return makeErrorResult(29, ex.what());
  } catch (...) {
    return makeErrorResult(30, "Unknown native exception while creating host function.");
  }
}

expo_jsi_value_result createHostObject(expo_jsi_runtime_handle runtime,
                                       expo_jsi_host_object_get_fn get,
                                       expo_jsi_host_object_set_fn set,
                                       expo_jsi_host_object_get_property_names_fn getPropertyNames,
                                       void *callbackContext,
                                       expo_jsi_release_callback_context_fn releaseCallbackContext)
{
  expo_jsi_error error{};
  auto *runtimeHandle = tryRuntimeHandle(runtime, &error);
  if (runtimeHandle == nullptr) {
    return expo_jsi_value_result{0, nullptr, error};
  }
  if (get == nullptr) {
    return makeErrorResult(136, "Host object getter callback is null.");
  }

  auto releaseOnError = true;
  try {
    auto &jsRuntime = runtimeHandle->runtime();
    std::shared_ptr<ManagedHostObject> hostObject;
    hostObject = std::make_shared<ManagedHostObject>(
      runtime, get, set, getPropertyNames, callbackContext, releaseCallbackContext);
    releaseOnError = false;
    auto object = jsi::Object::createFromHostObject(jsRuntime, std::move(hostObject));
    return makeValueResult(
      expo::dotnet::ValueHandle::owned(runtimeHandle->stateRef(), jsi::Value(jsRuntime, object)));
  } catch (const jsi::JSError &ex) {
    if (releaseOnError && releaseCallbackContext != nullptr && callbackContext != nullptr) {
      releaseCallbackContext(callbackContext);
    }
    return makeErrorResult(EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION,
                           javaScriptExceptionMessage(runtimeHandle, ex).c_str());
  } catch (const std::exception &ex) {
    if (releaseOnError && releaseCallbackContext != nullptr && callbackContext != nullptr) {
      releaseCallbackContext(callbackContext);
    }
    return makeErrorResult(137, ex.what());
  } catch (...) {
    if (releaseOnError && releaseCallbackContext != nullptr && callbackContext != nullptr) {
      releaseCallbackContext(callbackContext);
    }
    return makeErrorResult(138, "Unknown native exception while creating host object.");
  }
}

uint8_t registerSchema(const expo_jsi_field_desc *fields,
                       uint32_t field_count,
                       uint32_t *out_schema_id)
{
  if (out_schema_id == nullptr || (fields == nullptr && field_count > 0)) {
    return 0;
  }
  try {
    expo::dotnet::RecordSchema schema;
    schema.reserve(field_count);
    for (uint32_t index = 0; index < field_count; ++index) {
      const auto &field = fields[index];
      const auto kind = field.kind & ~static_cast<uint32_t>(kParameterFlags);
      if (kind < EXPO_JSI_SLOT_BOOL || kind > EXPO_JSI_SLOT_VALUE) {
        return 0;
      }
      std::optional<expo_jsi_number_range> range;
      if (field.range != nullptr) {
        if (kind != EXPO_JSI_SLOT_NUMBER) {
          return 0;
        }
        range = *field.range;
      }
      if (field.name == nullptr ||
          field.name_length > static_cast<uint32_t>(std::numeric_limits<int32_t>::max()) ||
          !isValidUtf8(reinterpret_cast<const uint8_t *>(field.name),
                       static_cast<int32_t>(field.name_length))) {
        return 0;
      }
      schema.push_back({std::string(field.name, field.name_length),
                        kind,
                        (field.kind & EXPO_JSI_PARAM_ACCEPTS_UNDEFINED) != 0,
                        (field.kind & EXPO_JSI_PARAM_ACCEPTS_NULL) != 0,
                        range});
    }
    *out_schema_id = expo::dotnet::RecordSchemaRegistry::shared().add(std::move(schema));
    return 1;
  } catch (...) {
    return 0;
  }
}

bool isInRange(double number, const expo_jsi_number_range &range)
{
  const auto truncated = std::trunc(number);
  return truncated >= range.min && truncated < range.end;
}

// The rest of the text buffer of the caller.
struct TextBuffer {
  uint8_t *data;
  uint32_t capacity;
};

// Whether the UTF-8 form of a string can fit. No string has fewer bytes than UTF-16 units, so a
// long string is not converted for nothing. A JSI without String::length gives no answer before the
// conversion.
template <typename String>
bool mayFit(jsi::Runtime &runtime, const String &string, uint32_t capacity)
{
  if constexpr (requires { string.length(runtime); }) {
    return string.length(runtime) <= capacity;
  } else {
    return true;
  }
}

// Moves a string to the text buffer. Gives false, and keeps the string in `value`, when it does
// not fit or its conversion fails. Managed code then reads it through a handle, and `get_string`
// reports a failure. Runs no JavaScript.
bool lowerText(jsi::Runtime &runtime, jsi::Value &value, TextBuffer &text, expo_jsi_slot &slot)
{
  auto string = std::move(value).getString(runtime);
  try {
    if (mayFit(runtime, string, text.capacity)) {
      const auto utf8 = string.utf8(runtime);
      if (utf8.size() <= text.capacity) {
        const auto length = static_cast<uint32_t>(utf8.size());
        std::copy_n(utf8.data(), length, text.data);
        slot.tag = EXPO_JSI_SLOT_STRING;
        slot.length = length;
        slot.as.utf8 = text.data;
        text.data += length;
        text.capacity -= length;
        return true;
      }
    }
  } catch (...) {
  }
  value = jsi::Value(std::move(string));
  return false;
}

// Whether `value` crosses as a plain value for a field. Only a value that managed code accepts
// does. Otherwise `value` does not change. Runs no JavaScript.
bool lowerField(jsi::Runtime &runtime,
                const expo::dotnet::RecordField &field,
                jsi::Value &value,
                TextBuffer &text,
                expo_jsi_slot &slot)
{
  slot.length = 0;
  if (field.kind == EXPO_JSI_SLOT_NUMBER && value.isNumber()) {
    const auto number = value.getNumber();
    if (field.range && !isInRange(number, *field.range)) {
      return false;
    }
    slot.tag = EXPO_JSI_SLOT_NUMBER;
    slot.as.number = number;
    return true;
  }
  if (field.kind == EXPO_JSI_SLOT_STRING && value.isString()) {
    return lowerText(runtime, value, text, slot);
  }
  if (field.kind == EXPO_JSI_SLOT_BOOL && value.isBool()) {
    slot.tag = EXPO_JSI_SLOT_BOOL;
    slot.as.boolean = value.getBool() ? 1 : 0;
    return true;
  }
  if (field.acceptsUndefined && value.isUndefined()) {
    slot.tag = EXPO_JSI_SLOT_UNDEFINED;
    return true;
  }
  if (field.acceptsNull && value.isNull()) {
    slot.tag = EXPO_JSI_SLOT_NULL;
    return true;
  }
  return false;
}

// @ref docs/specs/runtime-and-abi.md "Record Fields Cross In One Entry"
uint32_t readFields(expo_jsi_runtime_handle runtime,
                    expo_jsi_value_handle object,
                    uint32_t schema_id,
                    uint32_t first_field,
                    expo_jsi_slot *slots,
                    uint32_t slot_count,
                    uint8_t *text,
                    uint32_t text_capacity,
                    uint32_t *out_next_field,
                    expo_jsi_error *error)
{
  if (runtime == nullptr || object == nullptr) {
    return EXPO_JSI_FIELDS_UNAVAILABLE;
  }
  auto &state = runtime->stateRef();
  auto *active = state.tryRuntimeInCallback();
  if (active == nullptr) {
    return EXPO_JSI_FIELDS_UNAVAILABLE;
  }
  if (slots == nullptr || out_next_field == nullptr) {
    writeError(error, 198, "Record field output is null.");
    return EXPO_JSI_FIELDS_FAILED;
  }

  try {
    auto &jsRuntime = *active;
    // Once, because a teardown on another thread can take the value out of the handle. It
    // leaks that value, so this reference stays valid.
    const auto &source = object->value();
    if (!source.isObject()) {
      return EXPO_JSI_FIELDS_UNAVAILABLE;
    }
    // A getter can release the handle of the caller, but not this reference.
    const auto jsObject = source.getObject(jsRuntime);
    if (first_field == 0 && (jsObject.isFunction(jsRuntime) || jsObject.isArrayBuffer(jsRuntime))) {
      return EXPO_JSI_FIELDS_UNAVAILABLE;
    }
    const auto names = state.recordNames(jsRuntime, schema_id);
    if (names == nullptr) {
      return EXPO_JSI_FIELDS_UNAVAILABLE;
    }
    const auto &fields = names->fields;
    if (first_field >= fields.size() || slot_count != fields.size() - first_field) {
      writeError(error, 199, "Record field range is invalid.");
      return EXPO_JSI_FIELDS_FAILED;
    }
    TextBuffer buffer{text, text != nullptr ? text_capacity : 0};
    for (uint32_t index = 0; index < slot_count; ++index) {
      const auto &field = fields[first_field + index];
      auto &slot = slots[index];
      auto value = jsObject.getProperty(jsRuntime, field.name);
      // Managed code must check each other value before the next property is read. After the end
      // of the runtime it must check each value, because its check then fails.
      // @ref docs/specs/modules-core-records-and-enums.md "Record Fields Cross In One Call"
      if (!state.tryAccessInCallback(jsRuntime) ||
          !lowerField(jsRuntime, field.field, value, buffer, slot)) {
        slot.as.value = expo::dotnet::ValueHandle::owned(state, std::move(value)).release();
        slot.tag = EXPO_JSI_SLOT_VALUE;
        *out_next_field = first_field + index + 1;
        return EXPO_JSI_FIELDS_OK;
      }
    }
    *out_next_field = first_field + slot_count;
    return EXPO_JSI_FIELDS_OK;
  } catch (const jsi::JSError &ex) {
    writeError(
      error, EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION, javaScriptExceptionMessage(runtime, ex).c_str());
  } catch (const std::exception &ex) {
    // The codes of objectGetProperty().
    writeError(error, 52, ex.what());
  } catch (...) {
    writeError(error, 53, "Unknown native exception while getting object property.");
  }
  return EXPO_JSI_FIELDS_FAILED;
}

// The value of a slot that the caller filled. Null for an unknown tag, for a VALUE
// without a handle and for a STRING with invalid data. A handle gives a copy, so a setter can
// release the handle.
std::optional<jsi::Value> slotValue(jsi::Runtime &runtime, const expo_jsi_slot &slot)
{
  switch (slot.tag) {
  case EXPO_JSI_SLOT_UNDEFINED:
    return jsi::Value::undefined();
  case EXPO_JSI_SLOT_NULL:
    return jsi::Value::null();
  case EXPO_JSI_SLOT_BOOL:
    return jsi::Value(slot.as.boolean != 0);
  case EXPO_JSI_SLOT_NUMBER:
    return jsi::Value(slot.as.number);
  case EXPO_JSI_SLOT_STRING:
    if (auto text = stringOfSlot(runtime, slot)) {
      return jsi::Value(std::move(*text));
    }
    return std::nullopt;
  case EXPO_JSI_SLOT_VALUE:
    if (slot.as.value != nullptr) {
      return jsi::Value(runtime, slot.as.value->value());
    }
    return std::nullopt;
  default:
    return std::nullopt;
  }
}

// @ref docs/specs/runtime-and-abi.md "Record Fields Cross In One Entry"
uint32_t writeFields(expo_jsi_runtime_handle runtime,
                     expo_jsi_value_handle *object,
                     uint32_t schema_id,
                     uint32_t first_field,
                     const expo_jsi_slot *slots,
                     uint32_t slot_count,
                     uint32_t *out_next_field,
                     expo_jsi_error *error)
{
  if (runtime == nullptr) {
    return EXPO_JSI_FIELDS_UNAVAILABLE;
  }
  auto &state = runtime->stateRef();
  auto *active = state.tryRuntimeInCallback();
  if (active == nullptr) {
    return EXPO_JSI_FIELDS_UNAVAILABLE;
  }
  if (object == nullptr || slots == nullptr || out_next_field == nullptr) {
    writeError(error, 198, "Record field output is null.");
    return EXPO_JSI_FIELDS_FAILED;
  }

  bool makesText = false;
  try {
    auto &jsRuntime = *active;
    const auto names = state.recordNames(jsRuntime, schema_id);
    if (names == nullptr) {
      return EXPO_JSI_FIELDS_UNAVAILABLE;
    }
    const auto &fields = names->fields;
    if (first_field > fields.size() || slot_count > fields.size() - first_field) {
      writeError(error, 199, "Record field range is invalid.");
      return EXPO_JSI_FIELDS_FAILED;
    }
    std::unique_ptr<expo::dotnet::ValueHandle> created;
    const auto jsObject =
      *object == nullptr ? jsi::Object(jsRuntime) : checkedObject(jsRuntime, *object);
    if (*object == nullptr) {
      // Before the first set, because no handle can be made after a setter ended the runtime.
      try {
        created = expo::dotnet::ValueHandle::owned(state, jsi::Value(jsRuntime, jsObject));
      } catch (const std::exception &ex) {
        // The code of createObject().
        writeError(error, 16, ex.what());
        return EXPO_JSI_FIELDS_FAILED;
      }
    }
    uint32_t next = first_field;
    for (uint32_t index = 0; index < slot_count; ++index) {
      // A setter of Object.prototype can end the runtime.
      if (index > 0 && !state.tryAccessInCallback(jsRuntime)) {
        break;
      }
      makesText = slots[index].tag == EXPO_JSI_SLOT_STRING;
      auto value = slotValue(jsRuntime, slots[index]);
      makesText = false;
      if (!value) {
        writeError(error, 200, "Record field slot is invalid.");
        return EXPO_JSI_FIELDS_FAILED;
      }
      jsObject.setProperty(jsRuntime, fields[next].name, std::move(*value));
      ++next;
    }
    if (created != nullptr) {
      *object = created.release();
    }
    *out_next_field = next;
    return EXPO_JSI_FIELDS_OK;
  } catch (const jsi::JSError &ex) {
    writeError(
      error, EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION, javaScriptExceptionMessage(runtime, ex).c_str());
  } catch (const std::exception &ex) {
    // The codes of createString(), or of objectSetProperty().
    writeError(error, makesText ? 43 : 25, ex.what());
  } catch (...) {
    if (makesText) {
      writeError(error, 44, "Unknown native exception while creating string.");
    } else {
      writeError(error, 26, "Unknown native exception while setting object property.");
    }
  }
  return EXPO_JSI_FIELDS_FAILED;
}

// @ref docs/specs/runtime-and-abi.md "Number Arrays Cross In One Entry"
uint32_t readNumbers(expo_jsi_runtime_handle runtime,
                     expo_jsi_value_handle array,
                     uint32_t first_index,
                     const expo_jsi_number_range *range,
                     double *values,
                     uint32_t count,
                     uint32_t *out_count,
                     expo_jsi_value_handle *out_value,
                     expo_jsi_error *error)
{
  if (runtime == nullptr || array == nullptr) {
    return EXPO_JSI_FIELDS_UNAVAILABLE;
  }
  auto &state = runtime->stateRef();
  auto *active = state.tryRuntimeInCallback();
  if (active == nullptr) {
    return EXPO_JSI_FIELDS_UNAVAILABLE;
  }
  if (values == nullptr || out_count == nullptr || out_value == nullptr) {
    writeError(error, 201, "Number array output is null.");
    return EXPO_JSI_FIELDS_FAILED;
  }
  if (count > std::numeric_limits<uint32_t>::max() - first_index) {
    writeError(error, 202, "Number array range is invalid.");
    return EXPO_JSI_FIELDS_FAILED;
  }

  try {
    auto &jsRuntime = *active;
    const auto &source = array->value();
    if (!source.isObject()) {
      return EXPO_JSI_FIELDS_UNAVAILABLE;
    }
    // A getter can release the handle of the caller, but not this reference.
    auto jsObject = source.getObject(jsRuntime);
    if (!jsObject.isArray(jsRuntime)) {
      throw std::invalid_argument("Value is not an array.");
    }
    const auto jsArray = std::move(jsObject).getArray(jsRuntime);
    for (uint32_t index = 0; index < count; ++index) {
      // Again for each element, as arrayGetValueAtIndex() does, because a getter can revoke a
      // proxy.
      if (index > 0 && !jsArray.isArray(jsRuntime)) {
        throw std::invalid_argument("Value is not an array.");
      }
      auto value = jsArray.getValueAtIndex(jsRuntime, first_index + index);
      // Managed code must check each other element before the next one is read. After the end of
      // the runtime it must check each element, because its check then fails.
      // @ref docs/specs/modules-core-nullable-and-collection-codecs.md "Number Lists Cross In One Call"
      if (!state.tryAccessInCallback(jsRuntime) || !value.isNumber() ||
          (range != nullptr && !isInRange(value.getNumber(), *range))) {
        *out_value = expo::dotnet::ValueHandle::owned(state, std::move(value)).release();
        *out_count = index;
        return EXPO_JSI_FIELDS_OK;
      }
      values[index] = value.getNumber();
    }
    *out_value = nullptr;
    *out_count = count;
    return EXPO_JSI_FIELDS_OK;
  } catch (const jsi::JSError &ex) {
    writeError(
      error, EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION, javaScriptExceptionMessage(runtime, ex).c_str());
  } catch (const std::exception &ex) {
    // The codes of arrayGetValueAtIndex().
    writeError(error, 80, ex.what());
  } catch (...) {
    writeError(error, 81, "Unknown native exception while reading array value.");
  }
  return EXPO_JSI_FIELDS_FAILED;
}

// Array::push takes several elements in one engine call. The JSI of React Native 0.81 does not have
// it.
template <typename Array>
concept HasPush = requires(Array array, jsi::Runtime &runtime, const jsi::Value *elements) {
  array.push(runtime, elements, size_t{1});
};

// Adds the numbers to an empty array. Gives false when the runtime ended.
template <HasPush Array>
bool addNumbers(expo::dotnet::RuntimeState &state,
                jsi::Runtime &runtime,
                Array &array,
                const double *values,
                uint32_t count)
{
  constexpr uint32_t kPartSize = 64;
  std::array<jsi::Value, kPartSize> part;
  // Only these exact types select the `push` of several elements. Others are elements themselves.
  const jsi::Value *elements = part.data();
  for (uint32_t done = 0; done < count;) {
    const size_t size = std::min(kPartSize, count - done);
    for (size_t index = 0; index < size; ++index) {
      part[index] = jsi::Value(values[done + index]);
    }
    array.push(runtime, elements, size);
    // JavaScript runs in a `push` only in an index setter of a prototype. It can end the runtime.
    if (!state.tryAccessInCallback(runtime)) {
      return false;
    }
    done += static_cast<uint32_t>(size);
    // Such a setter can also leave out the last element, and the next `push` starts at `length`.
    if (array.length(runtime) != done) {
      array.setProperty(runtime, "length", jsi::Value(static_cast<double>(done)));
    }
  }
  return true;
}

template <typename Array>
bool addNumbers(expo::dotnet::RuntimeState &state,
                jsi::Runtime &runtime,
                Array &array,
                const double *values,
                uint32_t count)
{
  // setValueAtIndex() accepts only an index below the length.
  array.setProperty(runtime, "length", jsi::Value(static_cast<double>(count)));
  for (uint32_t index = 0; index < count; ++index) {
    array.setValueAtIndex(runtime, index, jsi::Value(values[index]));
    if (!state.tryAccessInCallback(runtime)) {
      return false;
    }
  }
  return true;
}

// @ref docs/specs/runtime-and-abi.md "Number Arrays Cross In One Entry"
uint32_t createArrayFromNumbers(expo_jsi_runtime_handle runtime,
                                const double *values,
                                uint32_t count,
                                expo_jsi_value_handle *out_array,
                                expo_jsi_error *error)
{
  if (runtime == nullptr) {
    return EXPO_JSI_FIELDS_UNAVAILABLE;
  }
  auto &state = runtime->stateRef();
  auto *active = state.tryRuntimeInCallback();
  if (active == nullptr) {
    return EXPO_JSI_FIELDS_UNAVAILABLE;
  }
  if (out_array == nullptr || (values == nullptr && count > 0)) {
    writeError(error, 201, "Number array output is null.");
    return EXPO_JSI_FIELDS_FAILED;
  }

  // The codes of createArray(), then of arraySetValueAtIndex().
  int32_t exceptionCode = 63;
  int32_t unknownCode = 64;
  try {
    auto &jsRuntime = *active;
    auto array = jsi::Array(jsRuntime, 0);
    // Before the first element, because no handle can be made after a setter ended the runtime.
    auto handle = expo::dotnet::ValueHandle::owned(state, jsi::Value(jsRuntime, array));
    exceptionCode = 85;
    unknownCode = 86;
    *out_array = addNumbers(state, jsRuntime, array, values, count) ? handle.release() : nullptr;
    return EXPO_JSI_FIELDS_OK;
  } catch (const jsi::JSError &ex) {
    writeError(
      error, EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION, javaScriptExceptionMessage(runtime, ex).c_str());
  } catch (const std::exception &ex) {
    writeError(error, exceptionCode, ex.what());
  } catch (...) {
    writeError(error, unknownCode, "Unknown native exception while creating a number array.");
  }
  return EXPO_JSI_FIELDS_FAILED;
}

void releaseValue(expo_jsi_runtime_handle, expo_jsi_value_handle value)
{
  auto *valueHandle = value;
  if (valueHandle != nullptr && !valueHandle->isOwned()) {
    return;
  }
  delete valueHandle;
}

void releasePromise(expo_jsi_runtime_handle, expo_jsi_promise_handle promise)
{
  delete promise;
}

#ifdef EXPO_JSI_TESTHOST
std::atomic<expo::dotnet::TaskCallHookForTesting> taskCallHook{nullptr};
#endif

// Every task call uses the executor through this copy, with no RuntimeState lock
// held: synchronous work calls back into the runtime state, and a host may run
// asynchronous work inline. The copy keeps the executor alive until the call
// returns, also when the host destroys the connector meanwhile.
// @ref docs/specs/runtime-and-abi.md "Native runtime lifetime ownership"
std::shared_ptr<expo::dotnet::JsiRuntimeExecutor> takeExecutor(
  expo::dotnet::RuntimeHandle &runtimeHandle)
{
  auto executor = runtimeHandle.runtimeExecutor();
#ifdef EXPO_JSI_TESTHOST
  if (auto *hook = taskCallHook.load(std::memory_order_acquire); hook != nullptr) {
    hook(&runtimeHandle);
  }
#endif
  return executor;
}

expo_jsi_error scheduleTask(expo_jsi_runtime_handle runtime,
                            expo_jsi_task_priority priority,
                            expo_jsi_task_callback_fn callback,
                            void *taskContext,
                            expo_jsi_release_task_context_fn releaseTaskContext)
{
  if (callback == nullptr) {
    return makeError(54, "Task callback is null.");
  }

  try {
    // From this point native owns taskContext. If validation fails, the local
    // RAII wrapper releases it before returning the error to managed code.
    auto task = makeScheduledTaskContext(runtime, callback, taskContext, releaseTaskContext);

    expo_jsi_error error{};
    auto *runtimeHandle = tryRuntimeHandleWithoutAccess(runtime, &error);
    if (runtimeHandle == nullptr) {
      return error;
    }

    auto executor = takeExecutor(*runtimeHandle);
    executor->executeAsync(toRuntimeTaskPriority(priority),
                           [task](jsi::Runtime &jsRuntime) { task->invoke(jsRuntime); });
    return makeOk();
  } catch (const std::exception &ex) {
    return makeError(55, ex.what());
  } catch (...) {
    return makeError(56, "Unknown native exception while scheduling runtime task.");
  }
}

uint8_t canExecuteSync(expo_jsi_runtime_handle runtime)
{
  // This entry has no error output, so every failure is a plain "no". The
  // handle check gets no error to fill: nothing here would release its message.
  // The connector can become invalid after that check, and then the executor
  // accessor throws. No exception may leave the C ABI.
  try {
    auto *runtimeHandle = tryRuntimeHandleWithoutAccess(runtime, nullptr);
    if (runtimeHandle == nullptr) {
      return 0;
    }
    auto executor = takeExecutor(*runtimeHandle);
    return executor->canExecuteSync() ? 1 : 0;
  } catch (...) {
    return 0;
  }
}

expo_jsi_error executeSync(expo_jsi_runtime_handle runtime,
                           expo_jsi_task_callback_fn callback,
                           void *taskContext,
                           expo_jsi_release_task_context_fn releaseTaskContext)
{
  if (callback == nullptr) {
    return makeError(57, "Task callback is null.");
  }

  try {
    // From this point native owns taskContext. This avoids a double-release
    // when shutdown clears queued sync work and executeSync returns an error.
    auto task = makeScheduledTaskContext(runtime, callback, taskContext, releaseTaskContext);

    expo_jsi_error error{};
    auto *runtimeHandle = tryRuntimeHandleWithoutAccess(runtime, &error);
    if (runtimeHandle == nullptr) {
      return error;
    }
    auto executor = takeExecutor(*runtimeHandle);
    if (!executor->canExecuteSync()) {
      return makeError(58, "Synchronous runtime execution is not supported.");
    }

    executor->executeSync([task](jsi::Runtime &jsRuntime) { task->invoke(jsRuntime); });
    return makeOk();
  } catch (const std::exception &ex) {
    return makeError(59, ex.what());
  } catch (...) {
    return makeError(60, "Unknown native exception while executing runtime task.");
  }
}

const expo_jsi_api kApi{
  sizeof(expo_jsi_api),
  kApiVersion,
  createNumber,
  createBool,
  getValueKind,
  getBool,
  getDouble,
  getGlobalObject,
  createObject,
  valueRetainAs,
  createArray,
  arrayGetLength,
  arrayGetValueAtIndex,
  arraySetValueAtIndex,
  createPromise,
  promiseAsValue,
  promiseSettle,
  objectSetProperty,
  objectGetProperty,
  objectGetOwnPropertyNames,
  callFunction,
  callFunctionWithThis,
  callFunctionAsConstructor,
  createHostFunction,
  releasePromise,
  releaseValue,
  createString,
  cloneValue,
  createError,
  getString,
  scheduleTask,
  canExecuteSync,
  executeSync,
  isPromise,
  isError,
  coerceToString,
  createPrimitiveValue,
  createObjectWithPrototypeValue,
  createClassValue,
  createClassWithSuperclassValue,
  strictEquals,
  objectSetNativeState,
  objectGetNativeState,
  objectClearNativeState,
  createHostObject,
  retainArrayBuffer,
  cloneArrayBufferHandle,
  getArrayBufferBytes,
  arrayBufferAsValue,
  releaseArrayBuffer,
  tryGetMutableBuffer,
  allocateMutableBuffer,
  copyMutableBuffer,
  cloneMutableBuffer,
  getMutableBufferBytes,
  mutableBufferAsValue,
  releaseMutableBuffer,
  createWeakObject,
  lockWeakObject,
  releaseWeakObject,
  objectSetExternalMemoryPressure,
  registerSchema,
  readFields,
  writeFields,
  readNumbers,
  createArrayFromNumbers,
};

} // namespace

namespace expo::dotnet {

expo_jsi_runtime_handle createRuntimeHandle(JsiRuntimeConnector &connector)
{
  return new RuntimeHandle(connector);
}

void prepareRuntimeHandleForInvalidation(expo_jsi_runtime_handle runtime)
{
  if (runtime != nullptr) {
    runtime->prepareForInvalidation();
  }
}

RuntimeLongLivedCounters getRuntimeLongLivedCounters(expo_jsi_runtime_handle runtime) noexcept
{
  if (runtime == nullptr) {
    return {};
  }
  auto state = runtime->state();
  const auto &names = state->propertyNameCounters();
  return RuntimeLongLivedCounters{
    state->arrayBuffersReleased(),
    state->arrayBuffersAbandoned(),
    state->weakObjectsReleased(),
    state->weakObjectsAbandoned(),
    state->promisesReleased(),
    state->promisesAbandoned(),
    state->longLivedObjectCount(),
    state->ownedValues().swept(),
    state->ownedValues().abandoned(),
    state->ownedValues().tracked(),
    state->lockedAccesses(),
    state->longLivedObjects().drainVisits(),
    names.created,
    names.destroyed,
    names.tablesReleased,
    names.tablesAbandoned,
  };
}

void resetRuntimeLongLivedCounters(expo_jsi_runtime_handle runtime) noexcept
{
  if (runtime != nullptr) {
    auto state = runtime->state();
    state->resetArrayBufferCounters();
    state->resetWeakObjectCounters();
    state->resetPromiseCounters();
    state->ownedValues().resetCounters();
    state->resetLockedAccesses();
    state->longLivedObjects().resetDrainVisits();
  }
}

void failNextPromiseHandleAllocationForTesting() noexcept
{
  failNextPromiseHandleAllocation.store(true, std::memory_order_release);
}

#ifdef EXPO_JSI_TESTHOST
void pauseNextLongLivedRegistrationForTesting(expo_jsi_runtime_handle runtime) noexcept
{
  std::lock_guard<std::mutex> lock(registrationGate.mutex);
  if (registrationGate.blocked || registrationGate.armedRuntime != nullptr)
    return;
  registrationGate.armedRuntime = runtime;
  registrationGate.armedAttempt = ++registrationGate.nextAttempt;
  registrationGate.blocked = false;
  registrationGate.resumed = false;
  registrationGate.blockedRuntime = nullptr;
}

bool waitUntilLongLivedRegistrationPausedForTesting(expo_jsi_runtime_handle runtime) noexcept
{
  std::unique_lock<std::mutex> lock(registrationGate.mutex);
  registrationGate.condition.wait_for(lock, kGateWaitLimitForTesting, [runtime] {
    return registrationGate.blockedRuntime == runtime || registrationGate.armedRuntime != runtime;
  });
  return registrationGate.blocked && registrationGate.blockedRuntime == runtime;
}

void resumeLongLivedRegistrationForTesting(expo_jsi_runtime_handle runtime) noexcept
{
  std::lock_guard<std::mutex> lock(registrationGate.mutex);
  if (registrationGate.armedRuntime == runtime) {
    registrationGate.armedRuntime = nullptr;
    registrationGate.armedAttempt = 0;
    registrationGate.condition.notify_all();
  } else if (registrationGate.blockedRuntime == runtime) {
    registrationGate.armedRuntime = nullptr;
    registrationGate.resumedAttempt = registrationGate.blockedAttempt;
    registrationGate.resumed = true;
    registrationGate.condition.notify_all();
  }
}

void setTaskCallHookForTesting(TaskCallHookForTesting hook) noexcept
{
  taskCallHook.store(hook, std::memory_order_release);
}
#endif

void invalidateRuntimeStateWithoutDeletingHandleForTesting(expo_jsi_runtime_handle runtime) noexcept
{
  if (runtime != nullptr) {
    runtime->invalidateWithoutRuntime();
  }
}

expo_jsi_error validateArrayBufferSnapshotForTesting(uint8_t detached,
                                                     int32_t currentLength,
                                                     int32_t capturedLength) noexcept
{
  try {
    validateArrayBufferSnapshot(detached != 0, currentLength, capturedLength);
    return makeOk();
  } catch (const std::exception &error) {
    return makeError(174, error.what());
  } catch (...) {
    return makeError(175, "Unknown ArrayBuffer snapshot validation error.");
  }
}

#ifdef EXPO_JSI_TESTHOST
expo_jsi_value_result copyMutableBufferAsValueForTesting(expo_jsi_runtime_handle runtime,
                                                         expo_jsi_mutable_buffer_handle handle)
{
  return convertMutableBuffer<detail::createCopiedArrayBuffer>(runtime, handle);
}
#endif

expo_jsi_error validateArrayBufferLengthForTesting(uint64_t length) noexcept
{
  try {
    (void)checkedArrayBufferLength(static_cast<size_t>(length));
    return makeOk();
  } catch (const std::exception &error) {
    return makeError(176, error.what());
  } catch (...) {
    return makeError(177, "Unknown ArrayBuffer length validation error.");
  }
}

RuntimeLongLivedCounters releaseRuntimeHandleAndGetLongLivedCounters(
  expo_jsi_runtime_handle runtime) noexcept
{
  if (runtime == nullptr) {
    return {};
  }
  runtime->releaseAndKeep();
  return getRuntimeLongLivedCounters(runtime);
}

void releaseRuntimeHandle(expo_jsi_runtime_handle runtime)
{
  (void)releaseRuntimeHandleAndGetLongLivedCounters(runtime);
}

expo_jsi_value_handle createOwnedValueHandle(expo_jsi_runtime_handle runtime, jsi::Value value)
{
  return ValueHandle::owned(runtime->stateRef(), std::move(value)).release();
}

const expo_jsi_api *api()
{
  return &kApi;
}

} // namespace expo::dotnet
