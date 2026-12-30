#include <expo_jsi.h>
#include <jsi/jsilib.h>

#include <chrono>
#include <iostream>
#include <memory>
#include <stdexcept>
#include <string>
#include <thread>

#include "ExpoJsiBridge.h"
#include "HermesConsoleRuntimeConnector.h"
#include "ManagedProofLoader.h"
#include "jsi/jsi.h"

namespace {

namespace jsi = facebook::jsi;
namespace proof = expo::dotnet::experiments;

struct ReleaseCounter {
  expo_jsi_api api;
  const expo_jsi_api *inner_api;
  uint32_t value_release_count = 0;
  uint32_t string_release_count = 0;
};

ReleaseCounter *active_release_counter = nullptr;

struct CountedStringReleaseContext {
  expo_jsi_release_string_fn release;
  void *release_context;
};

void counted_release_value(expo_jsi_runtime_handle runtime, expo_jsi_value_handle value)
{
  if (active_release_counter == nullptr) {
    expo::dotnet::api()->release_value(runtime, value);
    return;
  }
  if (value != nullptr) {
    active_release_counter->value_release_count++;
  }
  active_release_counter->inner_api->release_value(runtime, value);
}

void counted_release_string(void *release_context)
{
  auto *context = static_cast<CountedStringReleaseContext *>(release_context);
  if (active_release_counter != nullptr) {
    active_release_counter->string_release_count++;
  }
  if (context->release != nullptr) {
    context->release(context->release_context);
  }
  delete context;
}

expo_jsi_string_result counted_get_string(expo_jsi_runtime_handle runtime,
                                          expo_jsi_value_handle value)
{
  auto result = active_release_counter->inner_api->get_string(runtime, value);
  if (result.ok == 0 || result.release == nullptr) {
    return result;
  }

  auto *context = new CountedStringReleaseContext{result.release, result.release_context};
  result.release_context = context;
  result.release = counted_release_string;
  return result;
}

ReleaseCounter make_release_counter(const expo_jsi_api *inner_api)
{
  if (inner_api == nullptr || inner_api->release_value == nullptr) {
    throw std::runtime_error("Expo JSI API does not provide release_value.");
  }
  if (inner_api->get_string == nullptr) {
    throw std::runtime_error("Expo JSI API does not provide get_string.");
  }

  auto counter = ReleaseCounter{*inner_api, inner_api, 0};
  counter.api.release_value = counted_release_value;
  counter.api.get_string = counted_get_string;
  return counter;
}

struct CSharpAPI {
  proof::create_session_fn create_session;
  proof::teardown_session_fn teardown_session;
  const expo_jsi_api *api;
  expo_jsi_runtime_handle runtime_handle;
  void *runtime_context = nullptr;

  CSharpAPI(proof::create_session_fn create_session,
            proof::teardown_session_fn teardown_session,
            const expo_jsi_api *api,
            expo_jsi_runtime_handle runtime_handle)
    : create_session(create_session),
      teardown_session(teardown_session),
      api(api),
      runtime_handle(runtime_handle)
  {
  }

  ~CSharpAPI()
  {
    teardown();
  }

  CSharpAPI(const CSharpAPI &) = delete;
  CSharpAPI &operator=(const CSharpAPI &) = delete;

  void teardown()
  {
    if (runtime_context == nullptr) {
      return;
    }
    teardown_session(runtime_context);
    runtime_context = nullptr;
  }
};

void create_managed_session(jsi::Runtime &rt, CSharpAPI &cs)
{
  cs.runtime_context = cs.create_session(cs.api, cs.runtime_handle);
  if (cs.runtime_context == nullptr) {
    throw std::runtime_error("Managed module registration failed.");
  }
}

void teardown_modules(CSharpAPI &cs)
{
  cs.teardown();
}

void run_generated_module_checks(jsi::Runtime &rt)
{
  auto callback_result = rt.evaluateJavaScript(
    std::make_unique<jsi::StringBuffer>("global._expoDotnet.modules.Math.add(41.5, true);"),
    "generated-module-dispatch.js");
  if (!callback_result.isNumber() || callback_result.asNumber() != 42.5) {
    throw std::runtime_error("Generated module dispatch proof failed.");
  }
  std::cout << "JS called generated-looking C# module: " << callback_result.asNumber() << std::endl;

  auto text_result = rt.evaluateJavaScript(
    std::make_unique<jsi::StringBuffer>("global._expoDotnet.modules.Text.greet('Zoë\\u0000JS');"),
    "generated-module-string-dispatch.js");
  const auto expected_text = std::string("Hello, Zoë\0JS", sizeof("Hello, Zoë\0JS") - 1);
  if (!text_result.isString() || text_result.asString(rt).utf8(rt) != expected_text) {
    throw std::runtime_error("Generated string module dispatch proof failed.");
  }
  std::cout << "JS called generated-looking C# string module: " << text_result.asString(rt).utf8(rt)
            << std::endl;

  auto v2_result = rt.evaluateJavaScript(
    std::make_unique<jsi::StringBuffer>("global._expoDotnet.modules.V2Math.add(20.25, 22.25);"),
    "generated-v2-module-dispatch.js");
  if (!v2_result.isNumber() || v2_result.asNumber() != 42.5) {
    throw std::runtime_error("Generated v2 module dispatch proof failed.");
  }
  std::cout << "JS called generated v2 C# module: " << v2_result.asNumber() << std::endl;
}

// getMessageAsync, emitStatusAsync, and failWithCodeAsync.
constexpr int kShowcasePromiseCount = 3;

void start_showcase_checks(jsi::Runtime &rt)
{
  rt.evaluateJavaScript(std::make_unique<jsi::StringBuffer>(R"(
    global.__consoleShowcase = {
      asyncMessage: null,
      callbackResult: null,
      eventDone: false,
      eventPayload: null,
      recordSummary: null,
      samples: null,
      tupleRange: null,
      freeFormSettings: null,
      syncError: null,
      asyncError: 'pending',
      settled: 0,
      rejection: null
    };
    const outcome = global.__consoleShowcase;
    const settle = error => {
      outcome.settled++;
      if (error !== undefined && outcome.rejection === null) {
        outcome.rejection = String((error && error.message) || error);
      }
    };

    const showcase = global._expoDotnet.modules.Showcase;
    const subscription = showcase.addListener(
      'onStatus',
      value => { global.__consoleShowcase.eventPayload = value; }
    );

    const record = showcase.describeUser({ name: 'Ada', age: 37 });
    global.__consoleShowcase.recordSummary = `${record.name}:${record.age}:${record.summary}`;
    global.__consoleShowcase.callbackResult =
      showcase.transformWithCallback('Hermes', value => `callback(${value})`);
    const samples = new Float32Array([0.5, -2, 1]);
    showcase.normalizeSamples(samples);
    global.__consoleShowcase.samples = Array.from(samples).join(',');
    global.__consoleShowcase.tupleRange = JSON.stringify(showcase.rangeOf([1, 4], 'a'));
    global.__consoleShowcase.freeFormSettings = JSON.stringify(showcase.echoSettings({ a: 1 }));

    showcase.getMessageAsync().then(
      value => { outcome.asyncMessage = value; settle(); },
      error => { settle(error || 'rejected'); }
    );
    showcase.emitStatusAsync('ready').then(
      () => {
        outcome.eventDone = true;
        subscription.remove();
        settle();
      },
      error => { settle(error || 'rejected'); }
    );

    try {
      showcase.failWithCode('blank');
      global.__consoleShowcase.syncError = 'no error';
    } catch (error) {
      global.__consoleShowcase.syncError = `${error instanceof Error}:${error.code}:${error.message}`;
    }
    showcase.failWithCodeAsync('blank').then(
      () => { outcome.asyncError = 'no error'; settle(); },
      error => {
        outcome.asyncError = `${error instanceof Error}:${error.code}:${error.message}`;
        settle();
      }
    );
    true;
  )"),
                        "showcase-start.js");
}

// The async showcase calls finish on managed threads, which waitUntilIdle does not track. An
// exception thrown on a cold thread can take longer than the idle wait, so poll until every async
// promise has settled, fulfilled or rejected, instead of reading the outcome right after the idle
// wait. An unexpected rejection is reported with its reason. failWithCodeAsync rejects on purpose
// and records its error in asyncError, so it only counts as settled.
void wait_for_showcase_settlement(expo::dotnet::HermesConsoleRuntimeConnector &connector)
{
  const auto deadline = std::chrono::steady_clock::now() + std::chrono::seconds(30);
  for (;;) {
    bool settled = false;
    std::string rejection;
    connector.runtimeExecutor()->executeSync([&](jsi::Runtime &rt) {
      auto outcome = rt.global().getPropertyAsObject(rt, "__consoleShowcase");
      settled = outcome.getProperty(rt, "settled").asNumber() == kShowcasePromiseCount;
      auto reason = outcome.getProperty(rt, "rejection");
      if (reason.isString()) {
        rejection = reason.asString(rt).utf8(rt);
      }
    });
    if (!rejection.empty()) {
      throw std::runtime_error("Showcase promise rejected: " + rejection);
    }
    if (settled) {
      return;
    }
    if (std::chrono::steady_clock::now() > deadline) {
      throw std::runtime_error("Showcase promises did not settle.");
    }
    connector.waitUntilIdle();
    std::this_thread::sleep_for(std::chrono::milliseconds(10));
  }
}

void verify_showcase_checks(jsi::Runtime &rt)
{
  auto global = rt.global();
  auto outcome = global.getPropertyAsObject(rt, "__consoleShowcase");

  auto async_message = outcome.getProperty(rt, "asyncMessage").asString(rt).utf8(rt);
  if (async_message != "Hello from async C#") {
    throw std::runtime_error("Async showcase failed: " + async_message);
  }

  auto record_summary = outcome.getProperty(rt, "recordSummary").asString(rt).utf8(rt);
  if (record_summary != "Ada:37:Ada is 37") {
    throw std::runtime_error("Record showcase failed: " + record_summary);
  }

  auto callback_result = outcome.getProperty(rt, "callbackResult").asString(rt).utf8(rt);
  if (callback_result != "callback(C# sent Hermes)") {
    throw std::runtime_error("Callback showcase failed: " + callback_result);
  }

  auto samples = outcome.getProperty(rt, "samples").asString(rt).utf8(rt);
  if (samples != "0.25,-1,0.5") {
    throw std::runtime_error("Typed array showcase failed: " + samples);
  }

  auto tuple_range = outcome.getProperty(rt, "tupleRange").asString(rt).utf8(rt);
  if (tuple_range != "{\"name\":\"a\",\"range\":[1,4]}") {
    throw std::runtime_error("Tuple showcase failed: " + tuple_range);
  }

  auto free_form_settings = outcome.getProperty(rt, "freeFormSettings").asString(rt).utf8(rt);
  if (free_form_settings != "{\"a\":1}") {
    throw std::runtime_error("Free-form showcase failed: " + free_form_settings);
  }

  auto event_payload = outcome.getProperty(rt, "eventPayload").asString(rt).utf8(rt);
  if (event_payload != "C# event: ready") {
    throw std::runtime_error("Event showcase failed: " + event_payload);
  }

  if (!outcome.getProperty(rt, "eventDone").getBool()) {
    throw std::runtime_error("Event showcase promise did not complete.");
  }

  // The same code under HostFXR and NativeAOT proves the derivation needs no runtime metadata.
  const auto expected_error = std::string("true:ERR_INVALID_LABEL:Invalid label: blank");
  auto sync_error = outcome.getProperty(rt, "syncError").asString(rt).utf8(rt);
  if (sync_error != expected_error) {
    throw std::runtime_error("Sync coded error showcase failed: " + sync_error);
  }
  auto async_error = outcome.getProperty(rt, "asyncError").asString(rt).utf8(rt);
  if (async_error != expected_error) {
    throw std::runtime_error("Async coded error showcase failed: " + async_error);
  }

  std::cout << "Showcased async functions, records, callbacks, events, and coded errors"
            << std::endl;
}

// Managed code can hold the counter's API table and the runtime handle while an async continuation
// is in flight, so a failure must tear the managed session down before the connector and the
// counter go out of scope. Returns an empty string on success, otherwise the failure message.
std::string run_checks(expo::dotnet::HermesConsoleRuntimeConnector &connector,
                       const proof::ManagedEntryPoints &managed,
                       expo_jsi_runtime_handle runtime_handle)
{
  auto release_counter = make_release_counter(expo::dotnet::api());
  active_release_counter = &release_counter;
  auto cs = CSharpAPI{
    managed.create_session, managed.teardown_session, &release_counter.api, runtime_handle};

  std::string failure;
  try {
    int rc = 0;
    connector.runtimeExecutor()->executeSync([&](jsi::Runtime &rt) {
      create_managed_session(rt, cs);
      run_generated_module_checks(rt);
      start_showcase_checks(rt);
    });
    connector.waitUntilIdle();
    wait_for_showcase_settlement(connector);
    connector.runtimeExecutor()->executeSync([&](jsi::Runtime &rt) { verify_showcase_checks(rt); });

    connector.runtimeExecutor()->executeSync(
      [&](jsi::Runtime &) { rc = managed.run_proof(&release_counter.api, runtime_handle); });
    if (rc != 0) {
      throw std::runtime_error("Managed JSI proof failed with code " + std::to_string(rc));
    }
  } catch (const std::exception &error) {
    failure = error.what();
  }

  teardown_modules(cs);

  if (failure.empty()) {
    try {
      auto value_release_count = release_counter.value_release_count;
      std::cout << "Released owned value handles: " << value_release_count << std::endl;
      // The rest of the showcase releases 143. The run makes one typed array decode, in
      // normalizeSamples. The first decode fills the prototype cache of the context, which releases
      // 56 temporary handles (globalThis 1, 4 for each of the 12 prototype entries, 7 for
      // %TypedArray%). Context teardown releases the 25 cached handles. The decode itself releases
      // the handles of one cached probe (4) and the reads of the buffer fields (4), and installing
      // the function releases 2. That is 234 with the typed array decode.
      // The run also calls rangeOf once, which adds 9. Installing the function releases 2.
      // Decoding its (int, int) argument releases 3: the array and its two elements. Encoding its
      // (string Name, (int, int) Range) result releases 4: the result object, the range array and
      // its two numbers. The name has no handle, because one call writes both fields.
      // The clone of the result object goes back to native as the host function result, which
      // native frees with delete, so it is not counted. That is 243 with rangeOf.
      // The run also calls echoSettings once with { a: 1 }, which adds 37. Installing the function
      // releases 2. Decoding the argument releases 33: the retained argument object (1); the lookup
      // at the first object of Array.isArray, Array.prototype.slice, ArrayBuffer.isView,
      // Object.keys and Object.prototype.toString (21: globalThis, then a value and an object for
      // each of Array, Array.prototype, ArrayBuffer, Object and Object.prototype, and a value and
      // a function for each of the five functions); the isArray, isView and keys calls and the
      // toString call (8: one argument or receiver clone and one result each); the keys result as
      // an array and its one element (2); and the property a (1). The object has no array node,
      // so the slice function is looked up and not called. Encoding the result releases 2: the new
      // object and the number that SetProperty borrows. The clone of the result object goes back
      // to native, so it is not counted.
      if (value_release_count != 280) {
        throw std::runtime_error("Expected exactly 280 counted owned value handle releases.");
      }

      auto string_release_count = release_counter.string_release_count;
      std::cout << "Released string result buffers: " << string_release_count << std::endl;
      // Each string read through the ABI releases one result buffer. A string argument of a
      // generated function and a string field of a record argument arrive without one. The
      // echoSettings call reads two strings, the Object.prototype.toString tag and the key a, so it
      // adds 2 to the 7 of the rest of the showcase.
      if (string_release_count != 9) {
        throw std::runtime_error("Expected exactly 9 counted string result buffer releases.");
      }
    } catch (const std::exception &error) {
      failure = error.what();
    }
  }

  active_release_counter = nullptr;
  return failure;
}

} // namespace

int main()
{
  try {
    auto managed = proof::loadManagedEntryPoints();

    expo::dotnet::HermesConsoleRuntimeConnector connector;
    auto runtime_handle = expo::dotnet::createRuntimeHandle(connector);
    if (runtime_handle == nullptr) {
      throw std::runtime_error("Failed to create Expo JSI runtime handle.");
    }

    std::cout << "Created Hermes-backed JSI runtime" << std::endl;

    auto failure = run_checks(connector, managed, runtime_handle);

    expo::dotnet::releaseRuntimeHandle(runtime_handle);
    connector.invalidate();

    if (!failure.empty()) {
      std::cerr << "hermes_console_app failed: " << failure << std::endl;
      return 1;
    }

    std::cout << "hermes console app: ok" << std::endl;
    return 0;
  } catch (const std::exception &error) {
    std::cerr << "hermes_console_app failed: " << error.what() << std::endl;
    return 1;
  }
}
