#pragma once

#include <atomic>
#include <chrono>
#include <cstdint>
#include <future>
#include <memory>
#include <thread>
#include <utility>

#include <ReactCommon/CallInvoker.h>

#include "JsiRuntimeConnector.h"

// What the fake React Native host saw. A separate object, because the connector
// destroys the call invoker when it is invalidated.
struct FakeReactNativeHost {
  std::atomic<uint32_t> fatalErrors{0};
  std::atomic<uint32_t> callInvokersDestroyedUnderLock{0};
  // The executor of the connector that owns the call invoker.
  std::weak_ptr<expo::dotnet::JsiRuntimeExecutor> connectorExecutor;
};

// Behaves as React Native's RuntimeSchedulerCallInvoker over the modern
// RuntimeScheduler does, on top of the queue of the Hermes executor:
// - Synchronous work runs on the calling thread while the JavaScript thread waits.
// - The scheduler catches an exception of the work, reports it as a fatal
//   JavaScript error, and returns normally.
// - Work that the scheduler drops never runs, and the call returns normally.
//   React Native returns only when the scheduler is already gone. When its
//   JavaScript queue drops the work later, its call never returns. A test cannot
//   wait for that, so here the call returns in both cases.
class FakeCallInvoker final : public facebook::react::CallInvoker {
public:
  FakeCallInvoker(std::weak_ptr<expo::dotnet::JsiRuntimeExecutor> scheduler,
                  std::shared_ptr<FakeReactNativeHost> host)
    : scheduler_(std::move(scheduler)),
      host_(std::move(host))
  {
  }

  // Host code runs here, so the connector must not hold its lock. The question
  // comes from another thread with a limit, because a call on this thread would
  // block the test run instead of failing the test.
  ~FakeCallInvoker() override
  {
    auto executor = host_->connectorExecutor.lock();
    if (executor == nullptr) {
      return;
    }
    auto answered = std::make_shared<std::promise<void>>();
    auto answer = answered->get_future();
    std::thread([executor = std::move(executor), answered = std::move(answered)] {
      (void)executor->canExecuteSync();
      answered->set_value();
    }).detach();
    if (answer.wait_for(std::chrono::seconds(5)) != std::future_status::ready) {
      host_->callInvokersDestroyedUnderLock++;
    }
  }

  void invokeAsync(facebook::react::CallFunc &&func) noexcept override
  {
    if (auto scheduler = scheduler_.lock()) {
      scheduler->executeAsync(
        expo::dotnet::JsiRuntimeTaskPriority::Normal,
        [host = host_, func = std::move(func)](facebook::jsi::Runtime &runtime) {
          runTask(*host, runtime, func);
        });
    }
  }

  void invokeSync(facebook::react::CallFunc &&func) override
  {
    auto scheduler = scheduler_.lock();
    if (scheduler == nullptr) {
      return;
    }

    auto borrowedRuntime = std::make_shared<std::promise<facebook::jsi::Runtime *>>();
    auto runtime = borrowedRuntime->get_future();
    std::promise<void> workDone;
    scheduler->executeAsync(
      expo::dotnet::JsiRuntimeTaskPriority::Immediate,
      [borrowedRuntime = std::move(borrowedRuntime),
       workDone = workDone.get_future().share()](facebook::jsi::Runtime &runtime) {
        borrowedRuntime->set_value(&runtime);
        workDone.wait();
      });
    scheduler.reset();

    facebook::jsi::Runtime *runtimePointer = nullptr;
    try {
      runtimePointer = runtime.get();
    } catch (const std::future_error &) {
      // The queue dropped the task, and that destroyed the promise.
      return;
    }
    runTask(*host_, *runtimePointer, func);
    workDone.set_value();
  }

private:
  static void runTask(FakeReactNativeHost &host,
                      facebook::jsi::Runtime &runtime,
                      const facebook::react::CallFunc &func) noexcept
  {
    try {
      func(runtime);
    } catch (...) {
      host.fatalErrors++;
    }
  }

  std::weak_ptr<expo::dotnet::JsiRuntimeExecutor> scheduler_;
  std::shared_ptr<FakeReactNativeHost> host_;
};
