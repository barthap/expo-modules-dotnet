#include "AbiCallCounting.h"

#include <atomic>
#include <cstddef>

// The entries of expo_jsi_api that managed code calls through a copy of the table, which it makes
// when the runtime starts. A later swap does not reach that copy, so these wrappers stay in the
// table and count only while counting is on.
#define EXPO_JSI_COPIED_API_ENTRIES(X)                                                             \
  X(mutable_buffer_allocate)                                                                       \
  X(mutable_buffer_copy)                                                                           \
  X(mutable_buffer_clone_handle)                                                                   \
  X(mutable_buffer_get_bytes)                                                                      \
  X(mutable_buffer_release)

// Every other entry. The assertion below fails when the ABI gets or loses an entry.
#define EXPO_JSI_API_ENTRIES(X)                                                                    \
  X(create_number)                                                                                 \
  X(create_bool)                                                                                   \
  X(get_value_kind)                                                                                \
  X(get_bool)                                                                                      \
  X(get_double)                                                                                    \
  X(get_global_object)                                                                             \
  X(create_object)                                                                                 \
  X(value_retain_as)                                                                               \
  X(create_array)                                                                                  \
  X(array_get_length)                                                                              \
  X(array_get_value_at_index)                                                                      \
  X(array_set_value_at_index)                                                                      \
  X(create_promise)                                                                                \
  X(promise_as_value)                                                                              \
  X(promise_settle)                                                                                \
  X(object_set_property)                                                                           \
  X(object_get_property)                                                                           \
  X(object_get_own_property_names)                                                                 \
  X(function_call)                                                                                 \
  X(function_call_with_this)                                                                       \
  X(function_call_as_constructor)                                                                  \
  X(create_host_function)                                                                          \
  X(release_promise)                                                                               \
  X(release_value)                                                                                 \
  X(create_string)                                                                                 \
  X(clone_value)                                                                                   \
  X(create_error)                                                                                  \
  X(get_string)                                                                                    \
  X(runtime_schedule_task)                                                                         \
  X(runtime_can_execute_sync)                                                                      \
  X(runtime_execute_sync)                                                                          \
  X(is_promise)                                                                                    \
  X(is_error)                                                                                      \
  X(coerce_to_string)                                                                              \
  X(create_primitive_value)                                                                        \
  X(create_object_with_prototype)                                                                  \
  X(create_class)                                                                                  \
  X(create_class_with_superclass)                                                                  \
  X(strict_equals)                                                                                 \
  X(object_set_native_state)                                                                       \
  X(object_get_native_state)                                                                       \
  X(object_clear_native_state)                                                                     \
  X(create_host_object)                                                                            \
  X(array_buffer_retain)                                                                           \
  X(array_buffer_clone_handle)                                                                     \
  X(array_buffer_get_bytes)                                                                        \
  X(array_buffer_as_value)                                                                         \
  X(array_buffer_release)                                                                          \
  X(array_buffer_try_get_mutable_buffer)                                                           \
  X(mutable_buffer_as_value)                                                                       \
  X(object_create_weak)                                                                            \
  X(weak_object_lock)                                                                              \
  X(weak_object_release)                                                                           \
  X(object_set_external_memory_pressure)                                                           \
  X(schema_register)                                                                               \
  X(object_read_fields)                                                                            \
  X(object_write_fields)                                                                           \
  X(array_read_numbers)                                                                            \
  X(array_create_from_numbers)

namespace expo::dotnet::testhost {
namespace {

std::atomic<uint32_t> calls{0};
// The entries that the wrappers forward to. Every testhost runtime builds the same table, so one
// copy serves all of them.
expo_jsi_api inner{};
std::atomic<bool> counting{false};
// The entries behind the wrappers of the copied entries.
expo_jsi_api copiedInner{};

template <auto Member, typename Entry> struct CountedEntry;

template <auto Member, typename Result, typename... Arguments>
struct CountedEntry<Member, Result (*)(Arguments...)> {
  static Result call(Arguments... arguments)
  {
    calls.fetch_add(1, std::memory_order_relaxed);
    return (inner.*Member)(arguments...);
  }
};

template <auto Member, typename Entry> struct CopiedEntry;

template <auto Member, typename Result, typename... Arguments>
struct CopiedEntry<Member, Result (*)(Arguments...)> {
  static Result call(Arguments... arguments)
  {
    if (counting.load(std::memory_order_relaxed)) {
      calls.fetch_add(1, std::memory_order_relaxed);
    }
    return (copiedInner.*Member)(arguments...);
  }
};

#define EXPO_JSI_COUNT_ENTRY(name) +1
constexpr size_t kEntryCount =
  0 EXPO_JSI_API_ENTRIES(EXPO_JSI_COUNT_ENTRY) EXPO_JSI_COPIED_API_ENTRIES(EXPO_JSI_COUNT_ENTRY);
#undef EXPO_JSI_COUNT_ENTRY

static_assert(
  sizeof(expo_jsi_api) == offsetof(expo_jsi_api, create_number) + kEntryCount * sizeof(void (*)()),
  "List every expo_jsi_api entry in EXPO_JSI_API_ENTRIES or EXPO_JSI_COPIED_API_ENTRIES.");

} // namespace

void wrapCopiedAbiEntries(expo_jsi_api &table)
{
  copiedInner = table;
#define EXPO_JSI_WRAP_ENTRY(name)                                                                  \
  table.name = CopiedEntry<&expo_jsi_api::name, decltype(expo_jsi_api::name)>::call;
  EXPO_JSI_COPIED_API_ENTRIES(EXPO_JSI_WRAP_ENTRY)
#undef EXPO_JSI_WRAP_ENTRY
}

void startAbiCallCounting(expo_jsi_api &table)
{
  if (counting) {
    return;
  }
  inner = table;
#define EXPO_JSI_WRAP_ENTRY(name)                                                                  \
  table.name = CountedEntry<&expo_jsi_api::name, decltype(expo_jsi_api::name)>::call;
  EXPO_JSI_API_ENTRIES(EXPO_JSI_WRAP_ENTRY)
#undef EXPO_JSI_WRAP_ENTRY
  counting = true;
}

void stopAbiCallCounting(expo_jsi_api &table)
{
  if (!counting) {
    return;
  }
  table = inner;
  counting = false;
}

uint32_t abiCallCount()
{
  return calls.load(std::memory_order_relaxed);
}

void resetAbiCallCount()
{
  calls.store(0, std::memory_order_relaxed);
}

} // namespace expo::dotnet::testhost
