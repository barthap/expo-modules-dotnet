#pragma once

#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
namespace expo::dotnet {
class RuntimeHandle;
class ValueHandle;
class PromiseHandle;
class ArrayBufferHandle;
class MutableBufferHandle;
class WeakObjectHandle;
} // namespace expo::dotnet

using expo_jsi_runtime_t = expo::dotnet::RuntimeHandle;
using expo_jsi_value_t = expo::dotnet::ValueHandle;
using expo_jsi_promise_t = expo::dotnet::PromiseHandle;
using expo_jsi_array_buffer_t = expo::dotnet::ArrayBufferHandle;
using expo_jsi_mutable_buffer_t = expo::dotnet::MutableBufferHandle;
using expo_jsi_weak_object_t = expo::dotnet::WeakObjectHandle;

extern "C" {

typedef expo_jsi_runtime_t *expo_jsi_runtime_handle;
typedef expo_jsi_value_t *expo_jsi_value_handle;
typedef expo_jsi_promise_t *expo_jsi_promise_handle;
typedef expo_jsi_array_buffer_t *expo_jsi_array_buffer_handle;
typedef expo_jsi_mutable_buffer_t *expo_jsi_mutable_buffer_handle;
typedef expo_jsi_weak_object_t *expo_jsi_weak_object_handle;
#else
typedef struct expo_jsi_runtime_t *expo_jsi_runtime_handle;
typedef struct expo_jsi_value_t *expo_jsi_value_handle;
typedef struct expo_jsi_promise_t *expo_jsi_promise_handle;
typedef struct expo_jsi_array_buffer_t *expo_jsi_array_buffer_handle;
typedef struct expo_jsi_mutable_buffer_t *expo_jsi_mutable_buffer_handle;
typedef struct expo_jsi_weak_object_t *expo_jsi_weak_object_handle;
#endif

typedef enum expo_jsi_value_kind {
  EXPO_JSI_VALUE_UNDEFINED = 0,
  EXPO_JSI_VALUE_NULL = 1,
  EXPO_JSI_VALUE_BOOL = 2,
  EXPO_JSI_VALUE_NUMBER = 3,
  EXPO_JSI_VALUE_STRING = 4,
  EXPO_JSI_VALUE_OBJECT = 5,
  EXPO_JSI_VALUE_FUNCTION = 6,
  EXPO_JSI_VALUE_ARRAY_BUFFER = 7,
  // A symbol and a BigInt have their own kinds since ABI version 26. No function reads their
  // contents, and create_primitive_value rejects both kinds.
  EXPO_JSI_VALUE_SYMBOL = 8,
  EXPO_JSI_VALUE_BIGINT = 9
} expo_jsi_value_kind;

typedef enum expo_jsi_task_priority {
  EXPO_JSI_TASK_IMMEDIATE = 1,
  EXPO_JSI_TASK_USER_BLOCKING = 2,
  EXPO_JSI_TASK_NORMAL = 3,
  EXPO_JSI_TASK_LOW = 4,
  EXPO_JSI_TASK_IDLE = 5
} expo_jsi_task_priority;

typedef enum expo_jsi_value_expectation {
  EXPO_JSI_EXPECT_OBJECT = 1,
  EXPO_JSI_EXPECT_ARRAY = 2,
  EXPO_JSI_EXPECT_FUNCTION = 3
} expo_jsi_value_expectation;

typedef enum expo_jsi_promise_settlement {
  EXPO_JSI_PROMISE_RESOLVE = 0,
  EXPO_JSI_PROMISE_REJECT = 1
} expo_jsi_promise_settlement;

typedef void (*expo_jsi_release_error_fn)(void *release_context);

typedef struct expo_jsi_error {
  int32_t code;
  const char *message;
  int32_t message_len;
  void *release_context;
  expo_jsi_release_error_fn release;
} expo_jsi_error;

// The error code of an ABI entry whose JSI work ended with a JavaScript
// exception (jsi::JSError): JavaScript code threw, or a getter, setter, Proxy
// trap, toString, valueOf or Symbol.hasInstance that the entry ran threw.
// The message is JSError::getMessage() for a thrown object, and the string form
// of the value for a thrown primitive (7 gives "7"), without the stack. If that
// conversion throws, it is getMessage(). No other failure returns this code, and
// no other code uses the value 1000 (since ABI version 27).
#define EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION 1000

typedef struct expo_jsi_value_result {
  int32_t ok;
  expo_jsi_value_handle value;
  expo_jsi_error error;
} expo_jsi_value_result;

typedef struct expo_jsi_promise_result {
  int32_t ok;
  expo_jsi_promise_handle promise;
  expo_jsi_error error;
} expo_jsi_promise_result;

typedef void (*expo_jsi_release_string_fn)(void *release_context);

typedef struct expo_jsi_string_result {
  int32_t ok;
  const uint8_t *data;
  int32_t length;
  void *release_context;
  expo_jsi_release_string_fn release;
  expo_jsi_error error;
} expo_jsi_string_result;

typedef void (*expo_jsi_release_property_names_fn)(void *release_context);

typedef struct expo_jsi_property_name {
  const uint8_t *data;
  int32_t length;
} expo_jsi_property_name;

typedef struct expo_jsi_property_names_result {
  int32_t ok;
  const expo_jsi_property_name *names;
  int32_t count;
  void *release_context;
  expo_jsi_release_property_names_fn release;
  expo_jsi_error error;
} expo_jsi_property_names_result;

typedef struct expo_jsi_array_buffer_result {
  int32_t ok;
  expo_jsi_array_buffer_handle array_buffer;
  int32_t byte_length;
  expo_jsi_error error;
} expo_jsi_array_buffer_result;

typedef struct expo_jsi_mutable_buffer_result {
  int32_t ok;
  int32_t found;
  expo_jsi_mutable_buffer_handle mutable_buffer;
  int32_t byte_length;
  expo_jsi_error error;
} expo_jsi_mutable_buffer_result;

typedef struct expo_jsi_byte_span_result {
  int32_t ok;
  uint8_t *data;
  int32_t length;
  expo_jsi_error error;
} expo_jsi_byte_span_result;

typedef struct expo_jsi_weak_object_result {
  int32_t ok;
  expo_jsi_weak_object_handle weak_object;
  expo_jsi_error error;
} expo_jsi_weak_object_result;

typedef struct expo_jsi_weak_object_lock_result {
  int32_t ok;
  int32_t found;
  expo_jsi_value_handle value;
  expo_jsi_error error;
} expo_jsi_weak_object_lock_result;

// NativeState release callbacks may run during JavaScript object destruction,
// entry replacement, explicit clear, or runtime teardown. They must not throw,
// block on JavaScript runtime work, or touch JSI handles.
typedef void (*expo_jsi_release_native_state_fn)(void *release_context,
                                                 uint64_t type_id,
                                                 uint64_t registry_id,
                                                 uint32_t generation);

typedef struct expo_jsi_native_state_token {
  uint64_t type_id;
  uint64_t registry_id;
  uint32_t generation;
} expo_jsi_native_state_token;

typedef struct expo_jsi_native_state_result {
  int32_t ok;
  int32_t found;
  expo_jsi_native_state_token token;
  expo_jsi_error error;
} expo_jsi_native_state_result;

typedef enum expo_jsi_slot_tag {
  EXPO_JSI_SLOT_UNDEFINED = 0,
  EXPO_JSI_SLOT_NULL = 1,
  EXPO_JSI_SLOT_BOOL = 2,
  EXPO_JSI_SLOT_NUMBER = 3,
  EXPO_JSI_SLOT_STRING = 4,
  EXPO_JSI_SLOT_VALUE = 5
} expo_jsi_slot_tag;

typedef union expo_jsi_slot_payload {
  double number;
  uint32_t boolean;
  const uint8_t *utf8;
  expo_jsi_value_handle value;
} expo_jsi_slot_payload;

// One JavaScript value: a plain value, or a handle. The tag is an expo_jsi_slot_tag and names the
// member of `as`. `length` is the number of bytes of a STRING and 0 for the other tags.
typedef struct expo_jsi_slot {
  uint32_t tag;
  uint32_t length;
  expo_jsi_slot_payload as;
} expo_jsi_slot;

// Two flags of a parameter. Without its flag, undefined or null arrives as a VALUE, like each other
// value that is not of the declared kind.
#define EXPO_JSI_PARAM_ACCEPTS_UNDEFINED 0x40
#define EXPO_JSI_PARAM_ACCEPTS_NULL 0x80

// The parameters that a host function declares. create_host_function copies it.
typedef struct expo_jsi_signature {
  // One byte for each parameter: the tag BOOL, NUMBER, STRING or VALUE as its kind, and the flags.
  const uint8_t *params;
  uint32_t param_count;
} expo_jsi_signature;

typedef void (*expo_jsi_release_result_string_fn)(const uint8_t *data,
                                                  size_t length,
                                                  size_t capacity);

// Native clears it before the call. The callback owns nothing in it after it returned.
typedef struct expo_jsi_host_function_result {
  // A VALUE is an owned handle, which native takes and deletes. The bytes of a STRING must be valid
  // UTF-8, because native does not check them, and must stay valid until `release`.
  expo_jsi_slot slot;
  // For a STRING only. Native calls `release` once with the data, the length, and this capacity.
  // Null for bytes that need no release.
  size_t capacity;
  expo_jsi_release_result_string_fn release;
  // For EXPO_JSI_HOST_FUNCTION_THROW_ERROR. Native calls its release callback once when it is set.
  expo_jsi_error error;
} expo_jsi_host_function_result;

typedef enum expo_jsi_host_function_status {
  // Returns the slot to JavaScript.
  EXPO_JSI_HOST_FUNCTION_RETURN = 0,
  // Throws the slot, which must be a VALUE, to JavaScript as is.
  EXPO_JSI_HOST_FUNCTION_THROW_VALUE = 1,
  // Throws a new Error from the length-delimited message of `error`.
  EXPO_JSI_HOST_FUNCTION_THROW_ERROR = 2
} expo_jsi_host_function_status;

// The callback of a host function. Returns an expo_jsi_host_function_status. An unknown status, an
// unknown tag, a VALUE whose handle is null or borrowed, and a STRING with null data or more than
// INT32_MAX bytes throw an Error with a fixed message.
//
// `argument_count` is the number of arguments that JavaScript passed. The callback checks it.
// With a signature, `slot_count` is the smaller one of `argument_count` and the parameter count. An
// argument of the declared kind has the tag of that kind, and undefined and null have their own
// tags for a parameter that accepts them. Each other argument is a VALUE, so the callback reports
// the wrong type. Without a signature, `slot_count` is `argument_count` and each slot is a VALUE.
//
// Making the slots runs no JavaScript. The slots, their handles, their string bytes, and
// `this_value` belong to native and are valid until the callback returns.
//
// The runtime can end while JavaScript runs. With a signature, a call after that throws and does
// not run the callback. A result that is not a VALUE throws when the runtime ended during the call.
typedef int32_t (*expo_jsi_host_function_callback_fn)(void *callback_context,
                                                      expo_jsi_runtime_handle runtime,
                                                      expo_jsi_value_handle this_value,
                                                      const expo_jsi_slot *slots,
                                                      uint32_t slot_count,
                                                      uint32_t argument_count,
                                                      expo_jsi_host_function_result *result);

typedef void (*expo_jsi_release_callback_context_fn)(void *callback_context);

typedef expo_jsi_value_result (*expo_jsi_host_object_get_fn)(void *callback_context,
                                                             expo_jsi_runtime_handle runtime,
                                                             const char *name,
                                                             int32_t name_len);

typedef expo_jsi_error (*expo_jsi_host_object_set_fn)(void *callback_context,
                                                      expo_jsi_runtime_handle runtime,
                                                      const char *name,
                                                      int32_t name_len,
                                                      expo_jsi_value_handle value);

typedef expo_jsi_property_names_result (*expo_jsi_host_object_get_property_names_fn)(
  void *callback_context, expo_jsi_runtime_handle runtime);

typedef void (*expo_jsi_task_callback_fn)(void *task_context);

typedef void (*expo_jsi_release_task_context_fn)(void *task_context);

// Deprecated: use expo_jsi_create_primitive_value_fn with EXPO_JSI_VALUE_NUMBER.
typedef expo_jsi_value_result (*expo_jsi_create_number_fn)(expo_jsi_runtime_handle runtime,
                                                           double value);

// Deprecated: use expo_jsi_create_primitive_value_fn with EXPO_JSI_VALUE_BOOL.
typedef expo_jsi_value_result (*expo_jsi_create_bool_fn)(expo_jsi_runtime_handle runtime,
                                                         uint8_t value);

typedef expo_jsi_value_result (*expo_jsi_create_primitive_value_fn)(expo_jsi_runtime_handle runtime,
                                                                    expo_jsi_value_kind kind,
                                                                    uint64_t value);

typedef expo_jsi_value_result (*expo_jsi_create_string_fn)(expo_jsi_runtime_handle runtime,
                                                           const uint8_t *data,
                                                           int32_t length);

typedef expo_jsi_value_result (*expo_jsi_clone_value_fn)(expo_jsi_runtime_handle runtime,
                                                         expo_jsi_value_handle value);

typedef expo_jsi_value_result (*expo_jsi_create_error_fn)(expo_jsi_runtime_handle runtime,
                                                          const uint8_t *message,
                                                          int32_t message_len);

typedef expo_jsi_value_kind (*expo_jsi_get_value_kind_fn)(expo_jsi_runtime_handle runtime,
                                                          expo_jsi_value_handle value,
                                                          expo_jsi_error *error);

// Boolean ABI values are encoded as 0 or 1. Failures also return 0 and are
// distinguished from false by the structured error out-parameter.
typedef uint8_t (*expo_jsi_get_bool_fn)(expo_jsi_runtime_handle runtime,
                                        expo_jsi_value_handle value,
                                        expo_jsi_error *error);

typedef double (*expo_jsi_get_double_fn)(expo_jsi_runtime_handle runtime,
                                         expo_jsi_value_handle value,
                                         expo_jsi_error *error);

typedef expo_jsi_string_result (*expo_jsi_get_string_fn)(expo_jsi_runtime_handle runtime,
                                                         expo_jsi_value_handle value);

typedef expo_jsi_value_result (*expo_jsi_get_global_object_fn)(expo_jsi_runtime_handle runtime);

typedef expo_jsi_value_result (*expo_jsi_create_object_fn)(expo_jsi_runtime_handle runtime);

typedef expo_jsi_value_result (*expo_jsi_value_retain_as_fn)(
  expo_jsi_runtime_handle runtime,
  expo_jsi_value_handle value,
  expo_jsi_value_expectation expectation);

typedef expo_jsi_value_result (*expo_jsi_create_array_fn)(expo_jsi_runtime_handle runtime,
                                                          uint32_t length);

typedef uint32_t (*expo_jsi_array_get_length_fn)(expo_jsi_runtime_handle runtime,
                                                 expo_jsi_value_handle array,
                                                 expo_jsi_error *error);

typedef expo_jsi_value_result (*expo_jsi_array_get_value_at_index_fn)(
  expo_jsi_runtime_handle runtime, expo_jsi_value_handle array, uint32_t index);

typedef expo_jsi_error (*expo_jsi_array_set_value_at_index_fn)(expo_jsi_runtime_handle runtime,
                                                               expo_jsi_value_handle array,
                                                               uint32_t index,
                                                               expo_jsi_value_handle value);

typedef expo_jsi_promise_result (*expo_jsi_create_promise_fn)(expo_jsi_runtime_handle runtime);

typedef expo_jsi_value_result (*expo_jsi_promise_as_value_fn)(expo_jsi_runtime_handle runtime,
                                                              expo_jsi_promise_handle promise);

typedef expo_jsi_error (*expo_jsi_promise_settle_fn)(expo_jsi_runtime_handle runtime,
                                                     expo_jsi_promise_handle promise,
                                                     expo_jsi_promise_settlement settlement,
                                                     expo_jsi_value_handle value);

typedef expo_jsi_error (*expo_jsi_object_set_property_fn)(expo_jsi_runtime_handle runtime,
                                                          expo_jsi_value_handle object,
                                                          const char *name,
                                                          int32_t name_len,
                                                          expo_jsi_value_handle value);

typedef expo_jsi_value_result (*expo_jsi_object_get_property_fn)(expo_jsi_runtime_handle runtime,
                                                                 expo_jsi_value_handle object,
                                                                 const char *name,
                                                                 int32_t name_len);

typedef expo_jsi_property_names_result (*expo_jsi_object_get_own_property_names_fn)(
  expo_jsi_runtime_handle runtime, expo_jsi_value_handle object);

typedef expo_jsi_error (*expo_jsi_object_set_native_state_fn)(
  expo_jsi_runtime_handle runtime,
  expo_jsi_value_handle object,
  expo_jsi_native_state_token token,
  void *release_context,
  expo_jsi_release_native_state_fn release);

typedef expo_jsi_native_state_result (*expo_jsi_object_get_native_state_fn)(
  expo_jsi_runtime_handle runtime, expo_jsi_value_handle object, uint64_t type_id);

typedef expo_jsi_error (*expo_jsi_object_clear_native_state_fn)(expo_jsi_runtime_handle runtime,
                                                                expo_jsi_value_handle object,
                                                                uint64_t type_id);

typedef expo_jsi_value_result (*expo_jsi_function_call_fn)(expo_jsi_runtime_handle runtime,
                                                           expo_jsi_value_handle function,
                                                           const expo_jsi_value_handle *arguments,
                                                           uint32_t argument_count);

typedef expo_jsi_value_result (*expo_jsi_function_call_with_this_fn)(
  expo_jsi_runtime_handle runtime,
  expo_jsi_value_handle function,
  expo_jsi_value_handle this_object,
  const expo_jsi_value_handle *arguments,
  uint32_t argument_count);

typedef expo_jsi_value_result (*expo_jsi_function_call_as_constructor_fn)(
  expo_jsi_runtime_handle runtime,
  expo_jsi_value_handle function,
  const expo_jsi_value_handle *arguments,
  uint32_t argument_count);

// `length` is the `length` property of the function. It can be smaller than the parameter count of
// the signature, because optional parameters do not count. `signature` is null for a variadic
// function.
//
// Native calls `release_callback_context` once when it destroys the function, on any thread. When
// the creation fails, native can call it or not, so the caller needs a context that accepts a
// second release.
typedef expo_jsi_value_result (*expo_jsi_create_host_function_fn)(
  expo_jsi_runtime_handle runtime,
  const char *name,
  int32_t name_len,
  uint32_t length,
  const expo_jsi_signature *signature,
  expo_jsi_host_function_callback_fn callback,
  void *callback_context,
  expo_jsi_release_callback_context_fn release_callback_context);

typedef expo_jsi_value_result (*expo_jsi_create_host_object_fn)(
  expo_jsi_runtime_handle runtime,
  expo_jsi_host_object_get_fn get,
  expo_jsi_host_object_set_fn set,
  expo_jsi_host_object_get_property_names_fn get_property_names,
  void *callback_context,
  expo_jsi_release_callback_context_fn release_callback_context);

typedef void (*expo_jsi_release_value_fn)(expo_jsi_runtime_handle runtime,
                                          expo_jsi_value_handle value);

typedef void (*expo_jsi_release_promise_fn)(expo_jsi_runtime_handle runtime,
                                            expo_jsi_promise_handle promise);

typedef expo_jsi_error (*expo_jsi_runtime_schedule_task_fn)(
  expo_jsi_runtime_handle runtime,
  expo_jsi_task_priority priority,
  expo_jsi_task_callback_fn callback,
  void *task_context,
  expo_jsi_release_task_context_fn release_task_context);

typedef uint8_t (*expo_jsi_runtime_can_execute_sync_fn)(expo_jsi_runtime_handle runtime);

typedef expo_jsi_error (*expo_jsi_runtime_execute_sync_fn)(
  expo_jsi_runtime_handle runtime,
  expo_jsi_task_callback_fn callback,
  void *task_context,
  expo_jsi_release_task_context_fn release_task_context);

typedef uint8_t (*expo_jsi_is_promise_fn)(expo_jsi_runtime_handle runtime,
                                          expo_jsi_value_handle value,
                                          expo_jsi_error *error);

typedef uint8_t (*expo_jsi_is_error_fn)(expo_jsi_runtime_handle runtime,
                                        expo_jsi_value_handle value,
                                        expo_jsi_error *error);

typedef expo_jsi_string_result (*expo_jsi_coerce_to_string_fn)(expo_jsi_runtime_handle runtime,
                                                               expo_jsi_value_handle value);

typedef expo_jsi_value_result (*expo_jsi_create_object_with_prototype_fn)(
  expo_jsi_runtime_handle runtime, expo_jsi_value_handle prototype);

typedef expo_jsi_value_result (*expo_jsi_create_class_fn)(expo_jsi_runtime_handle runtime,
                                                          const char *name,
                                                          int32_t name_len);

typedef expo_jsi_value_result (*expo_jsi_create_class_with_superclass_fn)(
  expo_jsi_runtime_handle runtime,
  const char *name,
  int32_t name_len,
  expo_jsi_value_handle superclass);

typedef uint8_t (*expo_jsi_strict_equals_fn)(expo_jsi_runtime_handle runtime,
                                             expo_jsi_value_handle left,
                                             expo_jsi_value_handle right,
                                             expo_jsi_error *error);

typedef expo_jsi_array_buffer_result (*expo_jsi_array_buffer_retain_fn)(
  expo_jsi_runtime_handle runtime, expo_jsi_value_handle value);

typedef expo_jsi_array_buffer_result (*expo_jsi_array_buffer_clone_handle_fn)(
  expo_jsi_array_buffer_handle array_buffer);

typedef expo_jsi_byte_span_result (*expo_jsi_array_buffer_get_bytes_fn)(
  expo_jsi_runtime_handle runtime, expo_jsi_array_buffer_handle array_buffer);

typedef expo_jsi_value_result (*expo_jsi_array_buffer_as_value_fn)(
  expo_jsi_runtime_handle runtime, expo_jsi_array_buffer_handle array_buffer);

typedef void (*expo_jsi_array_buffer_release_fn)(expo_jsi_array_buffer_handle array_buffer);

typedef expo_jsi_mutable_buffer_result (*expo_jsi_array_buffer_try_get_mutable_buffer_fn)(
  expo_jsi_runtime_handle runtime, expo_jsi_value_handle value);

typedef expo_jsi_mutable_buffer_result (*expo_jsi_mutable_buffer_allocate_fn)(int32_t length);

typedef expo_jsi_mutable_buffer_result (*expo_jsi_mutable_buffer_copy_fn)(const uint8_t *data,
                                                                          int32_t length);

typedef expo_jsi_mutable_buffer_result (*expo_jsi_mutable_buffer_clone_handle_fn)(
  expo_jsi_mutable_buffer_handle mutable_buffer);

typedef expo_jsi_byte_span_result (*expo_jsi_mutable_buffer_get_bytes_fn)(
  expo_jsi_mutable_buffer_handle mutable_buffer);

typedef expo_jsi_value_result (*expo_jsi_mutable_buffer_as_value_fn)(
  expo_jsi_runtime_handle runtime, expo_jsi_mutable_buffer_handle mutable_buffer);

typedef void (*expo_jsi_mutable_buffer_release_fn)(expo_jsi_mutable_buffer_handle mutable_buffer);

typedef expo_jsi_weak_object_result (*expo_jsi_object_create_weak_fn)(
  expo_jsi_runtime_handle runtime, expo_jsi_value_handle value);

typedef expo_jsi_weak_object_lock_result (*expo_jsi_weak_object_lock_fn)(
  expo_jsi_runtime_handle runtime, expo_jsi_weak_object_handle weak_object);

typedef void (*expo_jsi_weak_object_release_fn)(expo_jsi_weak_object_handle weak_object);

// Reports `amount` bytes of native memory that the object keeps alive. A later call replaces the
// amount. The runtime may ignore the amount; that is not an error. Returns an error only for an
// invalid runtime handle, a null value handle, or a value that is not an object.
typedef expo_jsi_error (*expo_jsi_object_set_external_memory_pressure_fn)(
  expo_jsi_runtime_handle runtime, expo_jsi_value_handle object, uint64_t amount);

// The fields of a record (since ABI version 29). One entry reads or writes several properties, with
// names that the bridge keeps for each runtime.

// A number is in the range when min <= trunc(number) < end. So NaN is in no range.
typedef struct expo_jsi_number_range {
  double min;
  double end;
} expo_jsi_number_range;

typedef struct expo_jsi_field_desc {
  // Valid UTF-8 without a terminator.
  const char *name;
  uint32_t name_length;
  // The tag BOOL, NUMBER, STRING or VALUE as the kind, and the flags
  // EXPO_JSI_PARAM_ACCEPTS_UNDEFINED and EXPO_JSI_PARAM_ACCEPTS_NULL, as in expo_jsi_signature.
  uint32_t kind;
  // For the kind NUMBER only: the numbers that the caller accepts, or null for all of them.
  const expo_jsi_number_range *range;
} expo_jsi_field_desc;

// Copies the fields and gives an id that is not 0. It needs no runtime and works on any thread. The
// id is valid until the process ends, for each runtime of this bridge. Two calls give two ids, also
// for equal fields. Returns 1, or 0 for an invalid field and when no memory is left.
typedef uint8_t (*expo_jsi_schema_register_fn)(const expo_jsi_field_desc *fields,
                                               uint32_t field_count,
                                               uint32_t *out_schema_id);

typedef enum expo_jsi_fields_status {
  EXPO_JSI_FIELDS_OK = 0,
  // `error` has the reason, with the code EXPO_JSI_ERROR_JAVASCRIPT_EXCEPTION when JavaScript
  // threw.
  EXPO_JSI_FIELDS_FAILED = 1,
  // The entry did nothing. The caller uses object_get_property, create_object and
  // object_set_property for the same fields, and these report what is wrong.
  EXPO_JSI_FIELDS_UNAVAILABLE = 2
} expo_jsi_fields_status;

// Reads the fields from `first_field` to the last one, in their order, into slots[0], slots[1] and
// so on. `slot_count` is the number of these fields.
//
// A value of the kind of its field has the tag of that kind. Undefined and null have their own tags
// for a field that accepts them. After each other value the entry stops: it is an owned VALUE,
// which the caller releases. So the caller can check it before the next property is read. Such a
// value is also a number outside of the range of its field, and a string that does not fit into
// `text`. The entry also stops, with a VALUE, when the runtime ended during the read.
// `out_next_field` is the first field that was not read. It is larger than `first_field` with the
// status OK.
//
// `text` has room for `text_capacity` bytes, for all strings of this entry. The bytes of a STRING
// point into it. The caller must not use such a slot after it reuses `text`. `text` can be null
// when `text_capacity` is 0. Then only the empty string is a STRING.
//
// A failed entry leaves no handle in the slots.
//
// The status is UNAVAILABLE without a callback of this runtime on the stack of this thread, after
// the end of the runtime, when `object` is not an object, and for `first_field` 0 when it is a
// function or an ArrayBuffer.
typedef uint32_t (*expo_jsi_object_read_fields_fn)(expo_jsi_runtime_handle runtime,
                                                   expo_jsi_value_handle object,
                                                   uint32_t schema_id,
                                                   uint32_t first_field,
                                                   expo_jsi_slot *slots,
                                                   uint32_t slot_count,
                                                   uint8_t *text,
                                                   uint32_t text_capacity,
                                                   uint32_t *out_next_field,
                                                   expo_jsi_error *error);

// Sets `slot_count` fields from `first_field`, in their order. A null handle in `object` makes a
// new object first, whose owned handle the caller gets there.
//
// The tags are all of expo_jsi_slot_tag. The kind of the field does not matter. The caller keeps
// the handles in the slots, and the bytes of a STRING, which it must not change or free before the
// entry returned. The bytes must be valid UTF-8, as in expo_jsi_host_function_result: the bridge
// does not check them. It makes each string directly before it sets the field.
//
// The entry stops when the runtime ended during a set. `out_next_field` is the first field that was
// not set. A failed entry gives no new object.
//
// The status is UNAVAILABLE without a callback of this runtime on the stack of this thread, and
// after the end of the runtime.
typedef uint32_t (*expo_jsi_object_write_fields_fn)(expo_jsi_runtime_handle runtime,
                                                    expo_jsi_value_handle *object,
                                                    uint32_t schema_id,
                                                    uint32_t first_field,
                                                    const expo_jsi_slot *slots,
                                                    uint32_t slot_count,
                                                    uint32_t *out_next_field,
                                                    expo_jsi_error *error);

// Arrays of numbers (since ABI version 30). The status is an expo_jsi_fields_status. It is
// UNAVAILABLE without a callback of this runtime on the stack of this thread, and after the end of
// the runtime. The caller then uses the entries for one element, and these report what is wrong.

// Reads the elements from `first_index`, in their order, into values[0], values[1] and so on, at
// most `count`. `out_count` is the number of values.
//
// The entry stops after the first element that is not a number in `range`, or not a number when
// `range` is null. It gives this element in `out_value` as an owned handle, which the caller
// releases. So the caller can check it before the next element is read. The entry also stops, with
// a handle, when the runtime ended during the read. Otherwise `out_value` is null and `out_count`
// is `count`.
//
// A failed entry gives no handle. The status is also UNAVAILABLE when `array` is not an object.
typedef uint32_t (*expo_jsi_array_read_numbers_fn)(expo_jsi_runtime_handle runtime,
                                                   expo_jsi_value_handle array,
                                                   uint32_t first_index,
                                                   const expo_jsi_number_range *range,
                                                   double *values,
                                                   uint32_t count,
                                                   uint32_t *out_count,
                                                   expo_jsi_value_handle *out_value,
                                                   expo_jsi_error *error);

// Makes an array of `count` numbers. The caller gets its owned handle. An index setter of a
// prototype runs once for each element that it is for, in the order of the elements. `out_array` is
// null with the status OK when such a setter ended the runtime.
typedef uint32_t (*expo_jsi_array_create_from_numbers_fn)(expo_jsi_runtime_handle runtime,
                                                          const double *values,
                                                          uint32_t count,
                                                          expo_jsi_value_handle *out_array,
                                                          expo_jsi_error *error);

typedef struct expo_jsi_api {
  uint32_t size;
  uint32_t version;

  expo_jsi_create_number_fn create_number;
  expo_jsi_create_bool_fn create_bool;
  expo_jsi_get_value_kind_fn get_value_kind;
  expo_jsi_get_bool_fn get_bool;
  expo_jsi_get_double_fn get_double;
  expo_jsi_get_global_object_fn get_global_object;
  expo_jsi_create_object_fn create_object;
  expo_jsi_value_retain_as_fn value_retain_as;
  expo_jsi_create_array_fn create_array;
  expo_jsi_array_get_length_fn array_get_length;
  expo_jsi_array_get_value_at_index_fn array_get_value_at_index;
  expo_jsi_array_set_value_at_index_fn array_set_value_at_index;
  expo_jsi_create_promise_fn create_promise;
  expo_jsi_promise_as_value_fn promise_as_value;
  expo_jsi_promise_settle_fn promise_settle;
  expo_jsi_object_set_property_fn object_set_property;
  expo_jsi_object_get_property_fn object_get_property;
  expo_jsi_object_get_own_property_names_fn object_get_own_property_names;
  expo_jsi_function_call_fn function_call;
  expo_jsi_function_call_with_this_fn function_call_with_this;
  expo_jsi_function_call_as_constructor_fn function_call_as_constructor;
  expo_jsi_create_host_function_fn create_host_function;
  expo_jsi_release_promise_fn release_promise;
  expo_jsi_release_value_fn release_value;
  expo_jsi_create_string_fn create_string;
  expo_jsi_clone_value_fn clone_value;
  expo_jsi_create_error_fn create_error;
  expo_jsi_get_string_fn get_string;
  expo_jsi_runtime_schedule_task_fn runtime_schedule_task;
  expo_jsi_runtime_can_execute_sync_fn runtime_can_execute_sync;
  expo_jsi_runtime_execute_sync_fn runtime_execute_sync;
  expo_jsi_is_promise_fn is_promise;
  expo_jsi_is_error_fn is_error;
  expo_jsi_coerce_to_string_fn coerce_to_string;
  expo_jsi_create_primitive_value_fn create_primitive_value;
  expo_jsi_create_object_with_prototype_fn create_object_with_prototype;
  expo_jsi_create_class_fn create_class;
  expo_jsi_create_class_with_superclass_fn create_class_with_superclass;
  expo_jsi_strict_equals_fn strict_equals;
  expo_jsi_object_set_native_state_fn object_set_native_state;
  expo_jsi_object_get_native_state_fn object_get_native_state;
  expo_jsi_object_clear_native_state_fn object_clear_native_state;
  expo_jsi_create_host_object_fn create_host_object;
  expo_jsi_array_buffer_retain_fn array_buffer_retain;
  expo_jsi_array_buffer_clone_handle_fn array_buffer_clone_handle;
  expo_jsi_array_buffer_get_bytes_fn array_buffer_get_bytes;
  expo_jsi_array_buffer_as_value_fn array_buffer_as_value;
  expo_jsi_array_buffer_release_fn array_buffer_release;
  expo_jsi_array_buffer_try_get_mutable_buffer_fn array_buffer_try_get_mutable_buffer;
  expo_jsi_mutable_buffer_allocate_fn mutable_buffer_allocate;
  expo_jsi_mutable_buffer_copy_fn mutable_buffer_copy;
  expo_jsi_mutable_buffer_clone_handle_fn mutable_buffer_clone_handle;
  expo_jsi_mutable_buffer_get_bytes_fn mutable_buffer_get_bytes;
  expo_jsi_mutable_buffer_as_value_fn mutable_buffer_as_value;
  expo_jsi_mutable_buffer_release_fn mutable_buffer_release;
  expo_jsi_object_create_weak_fn object_create_weak;
  expo_jsi_weak_object_lock_fn weak_object_lock;
  expo_jsi_weak_object_release_fn weak_object_release;
  expo_jsi_object_set_external_memory_pressure_fn object_set_external_memory_pressure;
  expo_jsi_schema_register_fn schema_register;
  expo_jsi_object_read_fields_fn object_read_fields;
  expo_jsi_object_write_fields_fn object_write_fields;
  expo_jsi_array_read_numbers_fn array_read_numbers;
  expo_jsi_array_create_from_numbers_fn array_create_from_numbers;
} expo_jsi_api;

#ifdef __cplusplus
} // extern "C"
#endif
