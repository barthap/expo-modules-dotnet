#pragma once

#include <stdint.h>

#include <expo_jsi.h>

#if defined(_WIN32)
#define EXPO_JSI_TESTHOST_EXPORT __declspec(dllexport)
#else
#define EXPO_JSI_TESTHOST_EXPORT
#endif

#ifdef __cplusplus
extern "C" {
#endif

typedef struct expo_jsi_testhost_runtime_t *expo_jsi_testhost_runtime_handle;

typedef struct expo_jsi_testhost_create_result {
  int32_t ok;
  const expo_jsi_api *api;
  expo_jsi_runtime_handle runtime;
  expo_jsi_testhost_runtime_handle testhost_runtime;
  expo_jsi_error error;
} expo_jsi_testhost_create_result;

typedef struct expo_jsi_testhost_counters {
  uint32_t released_values;
  uint32_t released_promises;
  uint32_t released_strings;
  uint32_t released_errors;
  uint32_t released_task_contexts;
  uint32_t sync_execute_calls;
  uint32_t primitive_value_creates;
  uint32_t deprecated_number_creates;
  uint32_t deprecated_bool_creates;
  uint32_t released_native_states;
  uint32_t released_promises_off_runtime_thread;
  uint32_t long_lived_array_buffers_released;
  uint32_t long_lived_array_buffers_abandoned;
  uint32_t long_lived_weak_objects_released;
  uint32_t long_lived_weak_objects_abandoned;
  uint32_t long_lived_promises_released;
  uint32_t long_lived_promises_abandoned;
  uint32_t long_lived_objects_remaining;
  uint32_t owned_values_swept;
  uint32_t owned_values_abandoned;
  uint32_t owned_values_tracked;
  uint32_t owned_values_created_linked;
  uint32_t owned_values_created_unlinked;
  uint32_t borrowed_values_created;
  uint32_t external_memory_pressure_calls;
  uint64_t external_memory_pressure_last_amount;
  // Calls of API table entries while ABI call counting was on.
  uint32_t abi_calls;
  uint32_t locked_runtime_accesses;
  uint32_t release_drain_visits;
  // The property names of the record schemas, and the tables that hold them, since the runtime was
  // created. A reset does not change these counts.
  uint32_t property_names_created;
  uint32_t property_names_destroyed;
  uint32_t property_name_tables_released;
  uint32_t property_name_tables_abandoned;
} expo_jsi_testhost_counters;

typedef struct expo_jsi_testhost_react_native_report {
  uint32_t fatal_errors;
  uint32_t call_invokers_destroyed_under_lock;
  uint32_t sync_calls;
} expo_jsi_testhost_react_native_report;

EXPO_JSI_TESTHOST_EXPORT expo_jsi_testhost_create_result expo_jsi_testhost_create_runtime(void);

// Creates a runtime whose bridge handle uses the React Native connector with a
// fake call invoker. The Hermes connector stays the owner of the runtime and of
// the queue, so the queue controls also control the fake host. The controls that
// invalidate or destroy the connector act on the React Native connector.
EXPO_JSI_TESTHOST_EXPORT expo_jsi_testhost_create_result
expo_jsi_testhost_create_react_native_runtime(void);

// What the fake React Native host reported since the runtime was created.
EXPO_JSI_TESTHOST_EXPORT expo_jsi_testhost_react_native_report
expo_jsi_testhost_get_react_native_report(expo_jsi_testhost_runtime_handle testhost_runtime);

// Stops the queue of the fake React Native host. The host then drops new work: an
// asynchronous call returns, and a synchronous call blocks until the testhost is
// released.
EXPO_JSI_TESTHOST_EXPORT void expo_jsi_testhost_stop_react_native_queue(
  expo_jsi_testhost_runtime_handle testhost_runtime);

// Ends the record of a React Native runtime with the function that the adapters
// use. The testhost then has no runtime handle and no React Native connector. The
// runtime itself stays alive, because React Native destroys it later.
EXPO_JSI_TESTHOST_EXPORT void expo_jsi_testhost_end_react_native_runtime(
  expo_jsi_testhost_runtime_handle testhost_runtime,
  void *managed_context,
  void (*teardown_managed_context)(void *));

// Runs work that throws through executeSync of the React Native connector and
// returns the error that the caller gets. Managed work cannot do this, because it
// keeps its exceptions on the managed side.
EXPO_JSI_TESTHOST_EXPORT expo_jsi_error expo_jsi_testhost_execute_throwing_work(
  expo_jsi_testhost_runtime_handle testhost_runtime, uint8_t javascript_error);

EXPO_JSI_TESTHOST_EXPORT expo_jsi_value_result
expo_jsi_testhost_evaluate_script(expo_jsi_testhost_runtime_handle testhost_runtime,
                                  const uint8_t *source,
                                  int32_t source_len,
                                  const uint8_t *source_url,
                                  int32_t source_url_len);

EXPO_JSI_TESTHOST_EXPORT expo_jsi_testhost_counters
expo_jsi_testhost_get_counters(expo_jsi_testhost_runtime_handle testhost_runtime);

EXPO_JSI_TESTHOST_EXPORT void expo_jsi_testhost_reset_counters(
  expo_jsi_testhost_runtime_handle testhost_runtime);

// Turns the counting of API table calls on or off for this runtime. Call it only while the runtime
// is idle. Resetting the counters clears the count.
EXPO_JSI_TESTHOST_EXPORT void expo_jsi_testhost_set_abi_call_counting(
  expo_jsi_testhost_runtime_handle testhost_runtime, uint8_t enabled);

EXPO_JSI_TESTHOST_EXPORT void expo_jsi_testhost_drain_tasks(
  expo_jsi_testhost_runtime_handle testhost_runtime);

EXPO_JSI_TESTHOST_EXPORT expo_jsi_error
expo_jsi_testhost_wait_until_idle(expo_jsi_testhost_runtime_handle testhost_runtime);

EXPO_JSI_TESTHOST_EXPORT expo_jsi_error
expo_jsi_testhost_collect_garbage(expo_jsi_testhost_runtime_handle testhost_runtime);

// Reads the external byte count that Hermes reports in its heap information, on the runtime
// executor. Returns an error when Hermes does not report the value.
EXPO_JSI_TESTHOST_EXPORT expo_jsi_error expo_jsi_testhost_get_external_memory_bytes(
  expo_jsi_testhost_runtime_handle testhost_runtime, uint64_t *bytes);

// Returns 1 when this library was compiled with NDEBUG, 0 otherwise. The default Release flags of
// CMake define NDEBUG. This was observed on macOS with clang only. The benchmark header reports it.
EXPO_JSI_TESTHOST_EXPORT uint8_t expo_jsi_testhost_is_optimized_build(void);

EXPO_JSI_TESTHOST_EXPORT expo_jsi_error
expo_jsi_testhost_install_benchmark_controls(expo_jsi_testhost_runtime_handle testhost_runtime);

EXPO_JSI_TESTHOST_EXPORT void expo_jsi_testhost_pause_runtime_executor(
  expo_jsi_testhost_runtime_handle testhost_runtime);
EXPO_JSI_TESTHOST_EXPORT void expo_jsi_testhost_resume_runtime_executor(
  expo_jsi_testhost_runtime_handle testhost_runtime);
EXPO_JSI_TESTHOST_EXPORT void expo_jsi_testhost_drop_next_runtime_task(
  expo_jsi_testhost_runtime_handle testhost_runtime, int32_t priority);
EXPO_JSI_TESTHOST_EXPORT expo_jsi_error expo_jsi_testhost_wait_until_runtime_task_queued(
  expo_jsi_testhost_runtime_handle testhost_runtime, int32_t priority);
EXPO_JSI_TESTHOST_EXPORT expo_jsi_error expo_jsi_testhost_wait_until_runtime_tasks_queued(
  expo_jsi_testhost_runtime_handle testhost_runtime, int32_t priority, int32_t count);
EXPO_JSI_TESTHOST_EXPORT expo_jsi_error expo_jsi_testhost_drop_queued_runtime_task(
  expo_jsi_testhost_runtime_handle testhost_runtime, int32_t priority);
EXPO_JSI_TESTHOST_EXPORT void expo_jsi_testhost_release_bridge_runtime_handle(
  expo_jsi_testhost_runtime_handle testhost_runtime);
EXPO_JSI_TESTHOST_EXPORT void expo_jsi_testhost_poison_mutable_buffer_dispatch(
  expo_jsi_testhost_runtime_handle testhost_runtime);
EXPO_JSI_TESTHOST_EXPORT void expo_jsi_testhost_copy_mutable_buffers(
  expo_jsi_testhost_runtime_handle testhost_runtime);

EXPO_JSI_TESTHOST_EXPORT void expo_jsi_testhost_set_sync_execution_supported(
  expo_jsi_testhost_runtime_handle testhost_runtime, uint8_t supported);
// For a React Native runtime, this invalidates the connector. After the end of
// its record, it destroys the runtime, as React Native does next.
EXPO_JSI_TESTHOST_EXPORT void expo_jsi_testhost_invalidate_runtime(
  expo_jsi_testhost_runtime_handle testhost_runtime);
// Destroys the connector as a host does after it released the bridge runtime
// handle. The counters and the API table stay alive, so a call that is still
// running can return. Controls that need the connector then fail or do nothing.
EXPO_JSI_TESTHOST_EXPORT void expo_jsi_testhost_destroy_connector(
  expo_jsi_testhost_runtime_handle testhost_runtime);
// Runs `hook` before and after each read of a value from a handle, in each runtime of the
// process. Null stops it.
EXPO_JSI_TESTHOST_EXPORT void expo_jsi_testhost_set_value_read_hook(void (*hook)(void));
// Makes the entries that read and write several record fields or numbers of an array available, or
// makes them return EXPO_JSI_FIELDS_UNAVAILABLE. A new runtime has them, unless the environment
// variable EXPO_JSI_TESTHOST_NO_BATCH_ENTRIES is "1".
EXPO_JSI_TESTHOST_EXPORT void expo_jsi_testhost_set_batch_entries(
  expo_jsi_testhost_runtime_handle testhost_runtime, uint8_t available);
// Makes the property names of a schema, ends and destroys the runtime and then the bridge state,
// and returns 1 when the names are still in memory. The end is that of React Native or of a plain
// host.
EXPO_JSI_TESTHOST_EXPORT uint8_t
expo_jsi_testhost_property_names_outlive_state(uint8_t react_native);
EXPO_JSI_TESTHOST_EXPORT void expo_jsi_testhost_prepare_runtime_for_invalidation(
  expo_jsi_testhost_runtime_handle testhost_runtime);
EXPO_JSI_TESTHOST_EXPORT void expo_jsi_testhost_fail_next_promise_handle_allocation(
  expo_jsi_testhost_runtime_handle testhost_runtime);
EXPO_JSI_TESTHOST_EXPORT void expo_jsi_testhost_pause_next_long_lived_registration(
  expo_jsi_testhost_runtime_handle testhost_runtime);
EXPO_JSI_TESTHOST_EXPORT expo_jsi_error expo_jsi_testhost_wait_until_long_lived_registration_paused(
  expo_jsi_testhost_runtime_handle testhost_runtime);
EXPO_JSI_TESTHOST_EXPORT void expo_jsi_testhost_resume_long_lived_registration(
  expo_jsi_testhost_runtime_handle testhost_runtime);
EXPO_JSI_TESTHOST_EXPORT void
expo_jsi_testhost_invalidate_bridge_runtime_state_without_deleting_handle(
  expo_jsi_testhost_runtime_handle testhost_runtime);
EXPO_JSI_TESTHOST_EXPORT void expo_jsi_testhost_pause_next_bridge_call(
  expo_jsi_testhost_runtime_handle testhost_runtime, int32_t operation);
EXPO_JSI_TESTHOST_EXPORT expo_jsi_error
expo_jsi_testhost_wait_until_bridge_call_blocked(expo_jsi_testhost_runtime_handle testhost_runtime);
EXPO_JSI_TESTHOST_EXPORT void expo_jsi_testhost_resume_bridge_call(
  expo_jsi_testhost_runtime_handle testhost_runtime);
EXPO_JSI_TESTHOST_EXPORT expo_jsi_error
expo_jsi_testhost_validate_array_buffer_snapshot(expo_jsi_testhost_runtime_handle testhost_runtime,
                                                 uint8_t detached,
                                                 int32_t current_length,
                                                 int32_t captured_length);
EXPO_JSI_TESTHOST_EXPORT expo_jsi_error expo_jsi_testhost_validate_array_buffer_length(
  expo_jsi_testhost_runtime_handle testhost_runtime, uint64_t length);

EXPO_JSI_TESTHOST_EXPORT void expo_jsi_testhost_release_runtime(
  expo_jsi_testhost_runtime_handle testhost_runtime);

#ifdef __cplusplus
} // extern "C"
#endif
