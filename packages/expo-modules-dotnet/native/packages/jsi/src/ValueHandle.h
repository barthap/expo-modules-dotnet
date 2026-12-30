#pragma once

#include <atomic>
#include <memory>
#include <stdexcept>

#include <jsi/jsi.h>

namespace expo::dotnet {

namespace jsi = facebook::jsi;

class RuntimeState;
class OwnedValueList;

#ifdef EXPO_JSI_TESTHOST
// Runs before and after each read of a value from a handle, so a test can end the runtime
// at that point. Compiled out of apps.
inline std::atomic<void (*)()> valueReadHookForTesting{nullptr};

inline void runValueReadHookForTesting()
{
  if (auto *hook = valueReadHookForTesting.load(std::memory_order_acquire); hook != nullptr) {
    hook();
  }
}
#endif

// Opaque ABI value handle. An owned handle that holds an object, string,
// symbol, or bigint links into its runtime state's OwnedValueList, so runtime
// teardown can release or abandon its JSI value. After that, a read of the handle
// fails and its destruction frees only native memory.
class ValueHandle final {
public:
  static std::unique_ptr<ValueHandle> owned(RuntimeState &state, jsi::Value value);

  static std::unique_ptr<ValueHandle> borrowed(const jsi::Value &value)
  {
    return std::unique_ptr<ValueHandle>(new ValueHandle(&value));
  }

  // A borrowed handle in the storage of the caller, for a value that is borrowed
  // for one call.
  static ValueHandle borrowedInPlace(const jsi::Value &value) noexcept
  {
    return ValueHandle(&value);
  }

  // Moves the JSI value out of an owned handle and frees the handle. The value is
  // undefined when a teardown already swept or abandoned it. The caller must have
  // runtime access, because it destroys the value later.
  static jsi::Value take(std::unique_ptr<ValueHandle> handle) noexcept;

  ~ValueHandle();
  ValueHandle(const ValueHandle &) = delete;
  ValueHandle &operator=(const ValueHandle &) = delete;

  // An entry reads the value of a handle once and keeps the reference, because a
  // teardown on another thread can take the value at any time. It abandons the value
  // and does not free it, so the reference stays valid. Throws when the value is gone:
  // the runtime ended then, and the caller must not see another value.
  // @ref docs/specs/ownership-and-scoped-refs.md "An Entry Reads An Owned Handle Once"
  const jsi::Value &value() const
  {
#ifdef EXPO_JSI_TESTHOST
    runValueReadHookForTesting();
#endif
    const auto *value = tryValue();
#ifdef EXPO_JSI_TESTHOST
    runValueReadHookForTesting();
#endif
    if (value == nullptr) {
      throw std::runtime_error("Runtime connector is invalid.");
    }
    return *value;
  }

  // Null when a teardown swept or abandoned the value.
  const jsi::Value *tryValue() const noexcept
  {
    return owned_ ? ownedValue_.load(std::memory_order_acquire) : borrowedValue_;
  }

  bool isOwned() const noexcept
  {
    return owned_;
  }

private:
  friend class OwnedValueList;

  explicit ValueHandle(std::unique_ptr<jsi::Value> value)
    : ownedValue_(value.release()),
      owned_(true)
  {
  }

  explicit ValueHandle(const jsi::Value *value)
    : borrowedValue_(value)
  {
  }

  // Empties the handle. Exactly one caller gets the value: the list for a teardown or a
  // release, or take().
  std::unique_ptr<jsi::Value> takeOwnedValue() noexcept
  {
    return std::unique_ptr<jsi::Value>(ownedValue_.exchange(nullptr, std::memory_order_acq_rel));
  }

  // Atomic, because an entry reads it while a teardown on another thread empties it.
  std::atomic<jsi::Value *> ownedValue_{nullptr};
  const jsi::Value *borrowedValue_ = nullptr;
  bool owned_ = false;
  // Set in owned() after the link succeeds and cleared only by take(), so
  // primitive handles can skip the link mutex in the destructor.
  bool linkedAtCreation_ = false;
  // Guarded by ownedValueLinkMutex(). Non-null while the handle is linked.
  OwnedValueList *list_ = nullptr;
  ValueHandle *prev_ = nullptr;
  ValueHandle *next_ = nullptr;
};

} // namespace expo::dotnet
