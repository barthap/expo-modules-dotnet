#include "pch.h"

#include "ManagedViews.h"

#include <JSValueReader.h>
#include <ReactPropertyBag.h>
#include <winrt/Microsoft.ReactNative.Composition.h>
#include <winrt/Microsoft.UI.Composition.h>
#include <winrt/Microsoft.UI.Content.h>
#include <winrt/Windows.Foundation.h>

#include <algorithm>
#include <mutex>
#include <string>
#include <unordered_map>
#include <utility>
#include <vector>

#include "ExpoJsiBridge.h"
#include "ManagedLoader.h"
#include "expo_dotnet_views.h"

namespace expo::modules::dotnet {
namespace {

namespace jsi = facebook::jsi;
namespace rn = winrt::Microsoft::ReactNative;
namespace composition = winrt::Microsoft::ReactNative::Composition;
using winrt::Windows::Foundation::IInspectable;
using winrt::Windows::Foundation::Size;

void logMessage(const std::wstring &message)
{
  OutputDebugStringW((L"[ExpoModulesDotnet] " + message + L"\n").c_str());
}

using RuntimeReference = std::weak_ptr<ManagedViewRuntime>;

rn::ReactPropertyId<rn::ReactNonAbiValue<RuntimeReference>> runtimeProperty()
{
  static const rn::ReactPropertyId<rn::ReactNonAbiValue<RuntimeReference>> property{
    L"Expo.ModulesDotnet", L"ViewRuntime"};
  return property;
}

// Fabric clones props without a React context. The JavaScript thread belongs to one React instance,
// so the thread identifies the runtime, and a thread without one must not enter JSI.
thread_local RuntimeReference currentThreadRuntime;
thread_local jsi::Runtime *currentThreadJsi = nullptr;

// The managed table and the prop names of each component. It lives as long as the process.
struct ViewApi {
  expo_dotnet_view_api table{};
  std::vector<std::unordered_map<std::wstring, int32_t>> propIndexes;
};

std::shared_ptr<const ViewApi> loadViewApi()
{
  static std::mutex mutex;
  static std::shared_ptr<const ViewApi> loaded;
  std::lock_guard<std::mutex> lock(mutex);
  if (loaded != nullptr) {
    return loaded;
  }

  const auto getViewApi = resolveViewApiEntryPoint(loadManagedHostConfig());
  if (getViewApi == nullptr) {
    return nullptr;
  }
  auto api = std::make_shared<ViewApi>();
  api->table.size = sizeof(expo_dotnet_view_api);
  api->table.version = EXPO_DOTNET_VIEW_ABI_VERSION;
  if (getViewApi(&api->table) == 0) {
    logMessage(L"The managed host has no compatible view ABI. Rebuild the managed artifacts.");
    return nullptr;
  }
  for (int32_t index = 0; index < api->table.component_count; ++index) {
    const auto &component = api->table.components[index];
    auto &indexes = api->propIndexes.emplace_back();
    for (int32_t prop = 0; prop < component.prop_count; ++prop) {
      const auto &name = component.prop_names[prop];
      indexes.emplace(
        winrt::to_hstring(std::string_view(name.data, static_cast<size_t>(name.length))), prop);
    }
  }
  loaded = std::move(api);
  return loaded;
}

// Fabric gives custom components a reader over a JSON-like value.
jsi::Value readValue(jsi::Runtime &runtime, const rn::IJSValueReader &reader)
{
  switch (reader.ValueType()) {
  case rn::JSValueType::Boolean:
    return jsi::Value(reader.GetBoolean());
  case rn::JSValueType::Int64:
    return jsi::Value(static_cast<double>(reader.GetInt64()));
  case rn::JSValueType::Double:
    return jsi::Value(reader.GetDouble());
  case rn::JSValueType::String:
    return jsi::String::createFromUtf8(runtime, winrt::to_string(reader.GetString()));
  case rn::JSValueType::Array: {
    std::vector<jsi::Value> items;
    while (reader.GetNextArrayItem()) {
      items.push_back(readValue(runtime, reader));
    }
    jsi::Array array(runtime, items.size());
    for (size_t index = 0; index < items.size(); ++index) {
      array.setValueAtIndex(runtime, index, std::move(items[index]));
    }
    return array;
  }
  case rn::JSValueType::Object: {
    jsi::Object object(runtime);
    winrt::hstring name;
    while (reader.GetNextObjectProperty(name)) {
      object.setProperty(runtime,
                         jsi::PropNameID::forUtf8(runtime, winrt::to_string(name)),
                         readValue(runtime, reader));
    }
    return object;
  }
  default:
    return jsi::Value::null();
  }
}

void writeValue(jsi::Runtime &runtime, const rn::IJSValueWriter &writer, const jsi::Value &value)
{
  if (value.isBool()) {
    writer.WriteBoolean(value.getBool());
  } else if (value.isNumber()) {
    writer.WriteDouble(value.getNumber());
  } else if (value.isString()) {
    writer.WriteString(winrt::to_hstring(value.getString(runtime).utf8(runtime)));
  } else if (value.isObject()) {
    const auto object = value.getObject(runtime);
    if (object.isArray(runtime)) {
      const auto array = object.getArray(runtime);
      writer.WriteArrayBegin();
      for (size_t index = 0; index < array.size(runtime); ++index) {
        writeValue(runtime, writer, array.getValueAtIndex(runtime, index));
      }
      writer.WriteArrayEnd();
    } else {
      const auto names = object.getPropertyNames(runtime);
      writer.WriteObjectBegin();
      for (size_t index = 0; index < names.size(runtime); ++index) {
        const auto name = names.getValueAtIndex(runtime, index).getString(runtime);
        const auto property = object.getProperty(runtime, name);
        if (!property.isUndefined()) {
          writer.WritePropertyName(winrt::to_hstring(name.utf8(runtime)));
          writeValue(runtime, writer, property);
        }
      }
      writer.WriteObjectEnd();
    }
  } else {
    writer.WriteNull();
  }
}

struct ManagedProps : winrt::implements<ManagedProps, rn::IComponentProps> {
  ManagedProps(std::shared_ptr<const ViewApi> viewApi,
               int32_t component,
               const rn::IComponentProps &cloneFrom)
    : api(std::move(viewApi)),
      component(component)
  {
    const auto source =
      cloneFrom != nullptr ? winrt::get_self<ManagedProps>(cloneFrom)->handle : nullptr;
    handle =
      source != nullptr ? api->table.clone_props(source) : api->table.create_props(component);
  }

  ~ManagedProps()
  {
    api->table.release_props(handle);
  }

  void SetProp(uint32_t /*hash*/, winrt::hstring name, rn::IJSValueReader value) noexcept
  {
    // Fabric also reports the props of the base view here.
    const auto &indexes = api->propIndexes[static_cast<size_t>(component)];
    const auto prop = indexes.find(std::wstring(name));
    if (prop == indexes.end() || handle == nullptr) {
      return;
    }

    const auto runtime = currentThreadRuntime.lock();
    if (runtime == nullptr || currentThreadJsi == nullptr) {
      logMessage(L"Ignored an update of view prop '" + std::wstring(name) +
                 L"' that did not come from the JavaScript thread.");
      return;
    }
    try {
      runtime->withManagedContext([&](void *context) {
        const auto valueHandle = expo::dotnet::createOwnedValueHandle(
          runtime->jsiRuntimeHandle(), readValue(*currentThreadJsi, value));
        api->table.set_prop(handle, prop->second, context, valueHandle);
      });
    } catch (const std::exception &error) {
      logMessage(L"Reading view prop '" + std::wstring(name) + L"' failed: " +
                 std::wstring(winrt::to_hstring(error.what())));
    }
  }

  const std::shared_ptr<const ViewApi> api;
  const int32_t component;
  expo_dotnet_view_props_handle handle = nullptr;
};

// The state of a self-sizing view. Yoga reads it on the thread that lays out.
struct ContentSize : winrt::implements<ContentSize, IInspectable> {
  explicit ContentSize(Size size)
    : size(size)
  {
  }

  const Size size;
};

struct EventPayload {
  void *payload;
  expo_jsi_value_handle (*encode)(void *);
  void (*release)(void *);

  ~EventPayload()
  {
    if (payload != nullptr) {
      release(payload);
    }
  }
};

struct NamedEvent {
  winrt::hstring name;
  std::shared_ptr<EventPayload> payload;
};

// The host side of one view. Managed code holds one reference until it calls release.
struct ViewHost {
  std::mutex mutex;
  RuntimeReference runtime;
  rn::EventEmitter emitter{nullptr};
  rn::IComponentState state{nullptr};
  // React Native sets the first props before the emitter, so these events wait for it.
  std::vector<NamedEvent> earlyEvents;
  bool destroyed = false;
};

void writeEvent(const RuntimeReference &weakRuntime,
                const EventPayload &event,
                const rn::IJSValueWriter &writer)
{
  if (event.payload == nullptr) {
    writer.WriteObjectBegin();
    writer.WriteObjectEnd();
    return;
  }

  // React Native drops an event whose payload is null.
  const auto runtime = weakRuntime.lock();
  if (runtime == nullptr || currentThreadJsi == nullptr) {
    writer.WriteNull();
    return;
  }
  const auto handle = event.encode(event.payload);
  if (handle == nullptr) {
    writer.WriteNull();
    return;
  }
  auto &jsiRuntime = *currentThreadJsi;
  const auto value = expo::dotnet::takeOwnedValueHandle(jsiRuntime, handle);
  // nativeEvent must be an object, so any other payload is wrapped like in Expo Modules.
  if (value.isObject() && !value.getObject(jsiRuntime).isArray(jsiRuntime)) {
    writeValue(jsiRuntime, writer, value);
    return;
  }
  writer.WriteObjectBegin();
  writer.WritePropertyName(L"payload");
  writeValue(jsiRuntime, writer, value);
  writer.WriteObjectEnd();
}

void sendEvent(const rn::EventEmitter &emitter,
               const RuntimeReference &runtime,
               const NamedEvent &event) noexcept
{
  emitter.DispatchEvent(event.name,
                        [runtime, payload = event.payload](const rn::IJSValueWriter &writer) {
                          writeEvent(runtime, *payload, writer);
                        });
}

void dispatchEvent(void *context,
                   const char *name,
                   int32_t nameLength,
                   void *payload,
                   expo_jsi_value_handle (*encode)(void *),
                   void (*releasePayload)(void *)) noexcept
{
  const std::shared_ptr<EventPayload> event(new EventPayload{payload, encode, releasePayload});
  const auto eventName = winrt::to_hstring(std::string_view(name, static_cast<size_t>(nameLength)));
  const auto &host = *static_cast<std::shared_ptr<ViewHost> *>(context);
  rn::EventEmitter emitter{nullptr};
  RuntimeReference runtime;
  {
    std::lock_guard<std::mutex> lock(host->mutex);
    if (host->destroyed) {
      return;
    }
    if (host->emitter == nullptr) {
      host->earlyEvents.push_back({eventName, event});
      return;
    }
    emitter = host->emitter;
    runtime = host->runtime;
  }
  sendEvent(emitter, runtime, {eventName, event});
}

void setEmitter(ViewHost &host, const rn::EventEmitter &emitter) noexcept
{
  std::vector<NamedEvent> events;
  {
    std::lock_guard<std::mutex> lock(host.mutex);
    host.emitter = emitter;
    if (emitter != nullptr) {
      events.swap(host.earlyEvents);
    }
  }
  for (const auto &event : events) {
    sendEvent(emitter, host.runtime, event);
  }
}

void setContentSize(void *context, float width, float height) noexcept
{
  const auto &host = *static_cast<std::shared_ptr<ViewHost> *>(context);
  rn::IComponentState state{nullptr};
  {
    std::lock_guard<std::mutex> lock(host->mutex);
    state = host->state;
  }
  if (state == nullptr) {
    return;
  }
  const auto current = state.Data();
  if (current != nullptr) {
    const auto size = winrt::get_self<ContentSize>(current)->size;
    if (size.Width == width && size.Height == height) {
      return;
    }
  }
  state.UpdateState(winrt::make<ContentSize>(Size{width, height}));
}

void releaseHost(void *context) noexcept
{
  delete static_cast<std::shared_ptr<ViewHost> *>(context);
}

// The UserData of the component view.
struct ManagedView : winrt::implements<ManagedView, IInspectable> {
  ManagedView(std::shared_ptr<const ViewApi> viewApi,
              int32_t component,
              const rn::ComponentView &componentView)
    : api(std::move(viewApi)),
      host(std::make_shared<ViewHost>())
  {
    const rn::ReactPropertyBag properties{componentView.ReactContext().Properties()};
    if (const auto runtime = properties.Get(runtimeProperty())) {
      host->runtime = *runtime;
    }
    const auto runtime = host->runtime.lock();
    if (runtime == nullptr) {
      logMessage(L"A view was created without an installed runtime.");
      return;
    }
    runtime->withManagedContext([&](void *context) {
      const expo_dotnet_view_host callbacks{
        new std::shared_ptr<ViewHost>(host), dispatchEvent, setContentSize, releaseHost};
      handle = api->table.create_view(component, context, componentView.Tag(), &callbacks);
    });
  }

  ~ManagedView()
  {
    destroy();
  }

  void destroy() noexcept
  {
    // A payload release enters managed code, so it runs outside the lock.
    std::vector<NamedEvent> events;
    {
      std::lock_guard<std::mutex> lock(host->mutex);
      host->emitter = nullptr;
      host->state = nullptr;
      host->destroyed = true;
      events.swap(host->earlyEvents);
    }
    events.clear();
    if (handle != nullptr) {
      api->table.destroy_view(std::exchange(handle, nullptr));
    }
  }

  template <typename T> T createContent(const IInspectable &compositor) noexcept
  {
    IInspectable content{nullptr};
    if (handle != nullptr) {
      winrt::attach_abi(content, api->table.create_content(handle, winrt::get_abi(compositor)));
    }
    return content != nullptr ? content.try_as<T>() : T{nullptr};
  }

  const std::shared_ptr<const ViewApi> api;
  const std::shared_ptr<ViewHost> host;
  expo_dotnet_view_handle handle = nullptr;
};

winrt::com_ptr<ManagedView> managedView(const rn::ComponentView &view) noexcept
{
  const auto data = view.UserData();
  return data != nullptr ? winrt::get_self<ManagedView>(data)->get_strong() : nullptr;
}

winrt::com_ptr<ManagedView> attachManagedView(const std::shared_ptr<const ViewApi> &api,
                                              int32_t component,
                                              const rn::ComponentView &view)
{
  auto managed = winrt::make_self<ManagedView>(api, component, view);
  view.UserData(managed.as<IInspectable>());
  view.Destroying([](const IInspectable &, const rn::ComponentView &destroyed) {
    if (const auto target = managedView(destroyed)) {
      target->destroy();
    }
  });
  return managed;
}

void configureComponent(const std::shared_ptr<const ViewApi> &api,
                        int32_t index,
                        const rn::IReactViewComponentBuilder &builder)
{
  const auto &component = api->table.components[index];
  const auto compositionBuilder = builder.as<composition::IReactCompositionViewComponentBuilder>();

  builder.SetCreateProps([api, index](const rn::ViewProps &, const rn::IComponentProps &cloneFrom) {
    return winrt::make<ManagedProps>(api, index, cloneFrom);
  });

  if (component.is_content_island != 0) {
    compositionBuilder.SetContentIslandComponentViewInitializer(
      [api, index](const composition::ContentIslandComponentView &view) {
        const auto managed = attachManagedView(api, index, view);
        const auto island =
          managed->createContent<winrt::Microsoft::UI::Content::ContentIsland>(view.Compositor());
        if (island != nullptr) {
          view.Connect(island);
        }
      });
  } else {
    compositionBuilder.SetViewComponentViewInitializer(
      [api, index](const composition::ViewComponentView &view) {
        attachManagedView(api, index, view);
      });
    compositionBuilder.SetCreateVisualHandler([](const rn::ComponentView &view) {
      const auto compositor = view.as<composition::ComponentView>().Compositor();
      winrt::Microsoft::UI::Composition::Visual visual{nullptr};
      if (const auto managed = managedView(view)) {
        visual = managed->createContent<winrt::Microsoft::UI::Composition::Visual>(compositor);
      }
      // React Native needs a visual, also when the view failed.
      return visual != nullptr ? visual : compositor.CreateSpriteVisual();
    });
  }

  builder.SetUpdatePropsHandler([api, index](const rn::ComponentView &view,
                                             const rn::IComponentProps &newProps,
                                             const rn::IComponentProps &) {
    const auto managed = managedView(view);
    if (managed == nullptr || managed->handle == nullptr) {
      return;
    }
    // A component without any prop has no user props.
    const auto props =
      newProps != nullptr ? newProps : winrt::make<ManagedProps>(api, index, nullptr);
    if (const auto handle = winrt::get_self<ManagedProps>(props)->handle) {
      api->table.update_props(managed->handle, handle);
    }
  });

  builder.SetUpdateEventEmitterHandler(
    [](const rn::ComponentView &view, const rn::EventEmitter &emitter) {
      if (const auto managed = managedView(view)) {
        setEmitter(*managed->host, emitter);
      }
    });

  compositionBuilder.SetUpdateLayoutMetricsHandler([api](const rn::ComponentView &view,
                                                         const rn::LayoutMetrics &metrics,
                                                         const rn::LayoutMetrics &) {
    const auto managed = managedView(view);
    if (managed != nullptr && managed->handle != nullptr) {
      api->table.update_layout(
        managed->handle, metrics.Frame.Width, metrics.Frame.Height, metrics.PointScaleFactor);
    }
  });

  if (component.sizes_to_content != 0) {
    builder.SetInitialStateDataFactory([](const rn::IComponentProps &) -> IInspectable {
      return winrt::make<ContentSize>(Size{0, 0});
    });
    builder.SetUpdateStateHandler(
      [](const rn::ComponentView &view, const rn::IComponentState &state) {
        if (const auto managed = managedView(view)) {
          std::lock_guard<std::mutex> lock(managed->host->mutex);
          managed->host->state = state;
        }
      });
    builder.SetMeasureContentHandler([](const rn::ShadowNode &node,
                                        const rn::LayoutContext &,
                                        const rn::LayoutConstraints &constraints) {
      const auto data = node.StateData();
      const auto size = data != nullptr ? winrt::get_self<ContentSize>(data)->size : Size{0, 0};
      const auto &minimum = constraints.MinimumSize;
      const auto &maximum = constraints.MaximumSize;
      return Size{std::max(minimum.Width, std::min(maximum.Width, size.Width)),
                  std::max(minimum.Height, std::min(maximum.Height, size.Height))};
    });
  }
}

} // namespace

void publishViewRuntime(const rn::ReactContext &reactContext,
                        const std::shared_ptr<ManagedViewRuntime> &runtime,
                        jsi::Runtime &jsiRuntime)
{
  currentThreadRuntime = runtime;
  currentThreadJsi = &jsiRuntime;
  reactContext.Properties().Set(runtimeProperty(), RuntimeReference(runtime));
}

void registerManagedViews(const rn::IReactPackageBuilder &packageBuilder) noexcept
{
  try {
    const auto fabricBuilder = packageBuilder.try_as<rn::IReactPackageBuilderFabric>();
    const auto api = fabricBuilder != nullptr ? loadViewApi() : nullptr;
    if (api == nullptr) {
      return;
    }
    for (int32_t index = 0; index < api->table.component_count; ++index) {
      const auto &name = api->table.components[index].name;
      fabricBuilder.AddViewComponent(
        winrt::to_hstring(std::string_view(name.data, static_cast<size_t>(name.length))),
        [api, index](const rn::IReactViewComponentBuilder &builder) {
          configureComponent(api, index, builder);
        });
    }
  } catch (const winrt::hresult_error &error) {
    logMessage(L"Native views were not registered: " + std::wstring(error.message()));
  } catch (const std::exception &error) {
    logMessage(L"Native views were not registered: " +
               std::wstring(winrt::to_hstring(error.what())));
  }
}

} // namespace expo::modules::dotnet
