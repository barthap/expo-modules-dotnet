#define EXPO_JSI_HAS_WEAK_OBJECT 0
#include "WeakObjectHandles.h"

namespace {

void compileAgainstLegacyWeakObject(facebook::jsi::Runtime &runtime, facebook::jsi::Object object)
{
  try {
    auto payload = expo::dotnet::detail::createWeakObjectPayload(runtime, std::move(object));
    auto entry = std::make_shared<expo::dotnet::WeakObjectEntry>(nullptr, std::move(payload));
    [[maybe_unused]] auto value = entry->lock(runtime);
    [[maybe_unused]] expo::dotnet::WeakObjectHandle handle(nullptr, std::move(entry), 0);
  } catch (const std::runtime_error &) {
  }
}

} // namespace
