#pragma once

#include <functional>

// The part of React Native's CallInvoker.h that ReactNativeRuntimeConnector
// compiles against, the same in React Native 0.81 to 0.86. The overloads that
// take a callable without a runtime stay here, so overload resolution also works
// as in an app.
namespace facebook::jsi {
class Runtime;
}

namespace facebook::react {

using CallFunc = std::function<void(jsi::Runtime &)>;

class CallInvoker {
public:
  virtual void invokeAsync(CallFunc &&func) noexcept = 0;
  virtual void invokeSync(CallFunc &&func) = 0;

  virtual void invokeAsync(std::function<void()> &&func) noexcept
  {
    invokeAsync([func](jsi::Runtime &) { func(); });
  }

  virtual void invokeSync(std::function<void()> &&func)
  {
    invokeSync([func](jsi::Runtime &) { func(); });
  }

  virtual ~CallInvoker() = default;
};

} // namespace facebook::react
