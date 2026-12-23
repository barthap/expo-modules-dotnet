#pragma once

#include <cstring>
#include <memory>
#include <stdexcept>
#include <utility>

#include <jsi/jsi.h>

namespace expo::dotnet::detail {

// The JavaScript object shares the bytes with `storage` and keeps it alive.
inline facebook::jsi::ArrayBuffer createSharedArrayBuffer(
  facebook::jsi::Runtime &runtime, const std::shared_ptr<facebook::jsi::MutableBuffer> &storage)
{
  return facebook::jsi::ArrayBuffer(runtime, storage);
}

// The JavaScript object owns a copy of the bytes and keeps no reference to `storage`.
inline facebook::jsi::ArrayBuffer createCopiedArrayBuffer(
  facebook::jsi::Runtime &runtime, const std::shared_ptr<facebook::jsi::MutableBuffer> &storage)
{
  const auto length = storage->size();
  auto object = runtime.global()
                  .getPropertyAsFunction(runtime, "ArrayBuffer")
                  .callAsConstructor(runtime, static_cast<double>(length))
                  .asObject(runtime);
  // A script can replace the global constructor, so check the result before the write.
  if (!object.isArrayBuffer(runtime)) {
    throw std::runtime_error("The ArrayBuffer constructor did not return an ArrayBuffer.");
  }
  auto arrayBuffer = std::move(object).getArrayBuffer(runtime);
  if (arrayBuffer.size(runtime) != length) {
    throw std::runtime_error("The ArrayBuffer constructor returned a buffer of another length.");
  }
  if (length != 0) {
    std::memcpy(arrayBuffer.data(runtime), storage->data(), length);
  }
  return arrayBuffer;
}

inline facebook::jsi::ArrayBuffer createArrayBuffer(
  facebook::jsi::Runtime &runtime, const std::shared_ptr<facebook::jsi::MutableBuffer> &storage)
{
  // A build sets this define when jsi::Runtime::createArrayBuffer is not usable in its host. The
  // call can stop the process there, so the bridge cannot probe for it at run time.
  // @ref docs/specs/managed-jsi-wrappers.md "Low-Level ArrayBuffer Wrappers"
#ifdef EXPO_JSI_NO_MUTABLE_BUFFER_BACKED_ARRAY_BUFFER
  return createCopiedArrayBuffer(runtime, storage);
#else
  return createSharedArrayBuffer(runtime, storage);
#endif
}

} // namespace expo::dotnet::detail
