#pragma once

#include <chrono>
#include <cstdint>

#include <expo_jsi.h>

namespace expo::dotnet {

// Private testhost-only observability and validation hooks. Production hosts
// include ExpoJsiBridge.h instead and do not depend on these test controls.
struct RuntimeLongLivedCounters {
  uint32_t arrayBuffersReleased = 0;
  uint32_t arrayBuffersAbandoned = 0;
  uint32_t weakObjectsReleased = 0;
  uint32_t weakObjectsAbandoned = 0;
  uint32_t promisesReleased = 0;
  uint32_t promisesAbandoned = 0;
  uint32_t remaining = 0;
  uint32_t ownedValuesSwept = 0;
  uint32_t ownedValuesAbandoned = 0;
  uint32_t ownedValuesTracked = 0;
  // How often the runtime state took its locks to give or to check an access, or
  // to drain the pending releases.
  uint32_t lockedAccesses = 0;
  // How many pending releases the drains looked at.
  uint32_t drainVisits = 0;
  // The property names of the record schemas, and the tables that hold them. A reset does not
  // change these counts.
  uint32_t propertyNamesCreated = 0;
  uint32_t propertyNamesDestroyed = 0;
  uint32_t propertyNameTablesReleased = 0;
  uint32_t propertyNameTablesAbandoned = 0;
};

RuntimeLongLivedCounters getRuntimeLongLivedCounters(expo_jsi_runtime_handle runtime) noexcept;
void resetRuntimeLongLivedCounters(expo_jsi_runtime_handle runtime) noexcept;
expo_jsi_error validateArrayBufferSnapshotForTesting(uint8_t detached,
                                                     int32_t currentLength,
                                                     int32_t capturedLength) noexcept;
expo_jsi_error validateArrayBufferLengthForTesting(uint64_t length) noexcept;
#ifdef EXPO_JSI_TESTHOST
// How long a test waits for a call to reach a gate. A call that fails before the
// gate never reaches it, and then the test must fail instead of blocking the run.
inline constexpr std::chrono::seconds kGateWaitLimitForTesting{30};
// Block the next registration of a long-lived entry (an ArrayBuffer, a weak
// object, or a Promise) after its handle check. Compiled out of apps, because
// every registration would lock the process-wide gate.
void pauseNextLongLivedRegistrationForTesting(expo_jsi_runtime_handle runtime) noexcept;
bool waitUntilLongLivedRegistrationPausedForTesting(expo_jsi_runtime_handle runtime) noexcept;
void resumeLongLivedRegistrationForTesting(expo_jsi_runtime_handle runtime) noexcept;
// Runs in a task call after it took the executor and before it uses it, with no
// lock held, so a test can destroy the connector at that point.
using TaskCallHookForTesting = void (*)(expo_jsi_runtime_handle);
void setTaskCallHookForTesting(TaskCallHookForTesting hook) noexcept;
// The conversion of a host without MutableBuffer-backed ArrayBuffers, on any engine.
expo_jsi_value_result copyMutableBufferAsValueForTesting(expo_jsi_runtime_handle runtime,
                                                         expo_jsi_mutable_buffer_handle handle);
#endif
RuntimeLongLivedCounters releaseRuntimeHandleAndGetLongLivedCounters(
  expo_jsi_runtime_handle runtime) noexcept;
void failNextPromiseHandleAllocationForTesting() noexcept;
void invalidateRuntimeStateWithoutDeletingHandleForTesting(
  expo_jsi_runtime_handle runtime) noexcept;

} // namespace expo::dotnet
