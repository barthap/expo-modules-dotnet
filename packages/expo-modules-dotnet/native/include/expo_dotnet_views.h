#pragma once

// The C ABI of native views. A host adapter asks the generated managed host for one table before
// the first runtime starts, registers the listed components, and then drives each view through the
// table.
//
// Every value here is host-owned state that .NET cannot reach by itself: the props and views that
// the React Native renderer keeps, the compositor of its surface, and the native content that it
// mounts. The managed mirror is Expo.ModulesCore.Views/Interop/ViewAbi.cs.

#include <stdint.h>

#include "expo_jsi.h"

#define EXPO_DOTNET_VIEW_ABI_VERSION 1

namespace expo::modules::dotnet {

// UTF-8, not NUL-terminated.
struct expo_dotnet_utf8 {
  const char *data;
  int32_t length;
};

// Managed memory that stays valid for the life of the process.
struct expo_dotnet_view_component {
  expo_dotnet_utf8 name;
  const expo_dotnet_utf8 *prop_names;
  int32_t prop_count;
  // 1 when create_content returns a content island, 0 when it returns a composition visual.
  int32_t is_content_island;
  // 1 when the view sends its own size through set_content_size.
  int32_t sizes_to_content;
};

typedef struct expo_dotnet_view_props *expo_dotnet_view_props_handle;
typedef struct expo_dotnet_view *expo_dotnet_view_handle;

// The host callbacks of one view. Any thread can call them. Managed code calls release once, and
// none of the others after it.
struct expo_dotnet_view_host {
  void *context;
  // encode runs on the JavaScript thread and returns an owned value handle, or null on failure.
  // The host always calls release_payload. A null payload means an event without one.
  void (*dispatch_event)(void *context,
                         const char *name,
                         int32_t name_length,
                         void *payload,
                         expo_jsi_value_handle (*encode)(void *payload),
                         void (*release_payload)(void *payload));
  void (*set_content_size)(void *context, float width, float height);
  void (*release)(void *context);
};

struct expo_dotnet_view_api {
  uint32_t size;    // set by the caller
  uint32_t version; // set by the caller, EXPO_DOTNET_VIEW_ABI_VERSION
  int32_t component_count;
  const expo_dotnet_view_component *components;

  // Props. A handle is one immutable snapshot after the host stops calling set_prop on it.
  expo_dotnet_view_props_handle (*create_props)(int32_t component);
  expo_dotnet_view_props_handle (*clone_props)(expo_dotnet_view_props_handle props);
  // JavaScript thread only. Takes ownership of value.
  void (*set_prop)(expo_dotnet_view_props_handle props,
                   int32_t prop,
                   void *runtime_context,
                   expo_jsi_value_handle value);
  void (*release_props)(expo_dotnet_view_props_handle props);

  // Views. UI thread only.
  expo_dotnet_view_handle (*create_view)(int32_t component,
                                         void *runtime_context,
                                         int32_t tag,
                                         const expo_dotnet_view_host *host);
  // Borrows compositor, an IInspectable. Returns one owned IInspectable reference, or null.
  void *(*create_content)(expo_dotnet_view_handle view, void *compositor);
  void (*update_props)(expo_dotnet_view_handle view, expo_dotnet_view_props_handle props);
  void (*update_layout)(expo_dotnet_view_handle view, float width, float height, float scale);
  void (*destroy_view)(expo_dotnet_view_handle view);
};

// Returns 1 when it filled the table. An app without native views does not export it.
using GetViewApiV1Fn = int32_t (*)(expo_dotnet_view_api *);

} // namespace expo::modules::dotnet
