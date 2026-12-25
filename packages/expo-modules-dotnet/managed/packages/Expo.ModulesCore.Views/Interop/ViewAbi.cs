using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Expo.JSI;
using Expo.JSI.Internal;

namespace Expo.ModulesCore.Views.Interop;

// Mirrors expo_dotnet_views.h in expo-modules-dotnet/native/include. The field order and types must
// match that header.
[StructLayout(LayoutKind.Sequential)]
public unsafe struct NativeUtf8
{
  public byte* Data;
  public int Length;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct NativeViewComponent
{
  public NativeUtf8 Name;
  public NativeUtf8* PropNames;
  public int PropCount;
  public int IsContentIsland;
  public int SizesToContent;
}

// The host callbacks of one view. Managed code calls Release once, and none of the others after it.
[StructLayout(LayoutKind.Sequential)]
public unsafe struct NativeViewHost
{
  public nint Context;
  public delegate* unmanaged[Cdecl]<nint, byte*, int, nint, delegate* unmanaged[Cdecl]<nint, nint>,
      delegate* unmanaged[Cdecl]<nint, void>, void> DispatchEvent;
  public delegate* unmanaged[Cdecl]<nint, float, float, void> SetContentSize;
  public delegate* unmanaged[Cdecl]<nint, void> Release;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct NativeViewApi
{
  public uint Size;
  public uint Version;
  public int ComponentCount;
  public NativeViewComponent* Components;
  public delegate* unmanaged[Cdecl]<int, nint> CreateProps;
  public delegate* unmanaged[Cdecl]<nint, nint> CloneProps;
  public delegate* unmanaged[Cdecl]<nint, int, nint, nint, void> SetProp;
  public delegate* unmanaged[Cdecl]<nint, void> ReleaseProps;
  public delegate* unmanaged[Cdecl]<int, nint, int, NativeViewHost*, nint> CreateView;
  public delegate* unmanaged[Cdecl]<nint, nint, nint> CreateContent;
  public delegate* unmanaged[Cdecl]<nint, nint, void> UpdateProps;
  public delegate* unmanaged[Cdecl]<nint, float, float, float, void> UpdateLayout;
  public delegate* unmanaged[Cdecl]<nint, void> DestroyView;
}

/// <summary>The C ABI of native views. The generated host exports <see cref="TryFill"/>.</summary>
/// <remarks>
/// It carries only host-owned handles: the props and views that Fabric keeps, the compositor, and
/// the native content. Every entry contains its exceptions.
/// </remarks>
public static unsafe class ViewAbi
{
  public const uint Version = 1;

  private static readonly object Gate = new();
  private static ViewDefinition[] definitions = [];
  private static NativeViewComponent* components;

  private sealed class PropsBox(ViewDefinition definition, object current)
  {
    public ViewDefinition Definition { get; } = definition;

    public object Current { get; set; } = current;
  }

  /// <summary>Writes the ABI table. Returns 1 for success and 0 for a version or size mismatch.</summary>
  public static int TryFill(NativeViewApi* api, Action<ViewComponentRegistry> register)
  {
    if (api is null || api->Size != sizeof(NativeViewApi) || api->Version != Version)
    {
      return 0;
    }

    // A reload asks again. The definitions are static, so the first registration stays.
    lock (Gate)
    {
      if (components is null)
      {
        var registry = new ViewComponentRegistry();
        register(registry);
        definitions = [.. registry.Definitions];
        components = DescribeComponents(definitions);
      }
    }

    api->ComponentCount = definitions.Length;
    api->Components = components;
    api->CreateProps = &CreateProps;
    api->CloneProps = &CloneProps;
    api->SetProp = &SetProp;
    api->ReleaseProps = &ReleaseProps;
    api->CreateView = &CreateView;
    api->CreateContent = &CreateContent;
    api->UpdateProps = &UpdateProps;
    api->UpdateLayout = &UpdateLayout;
    api->DestroyView = &DestroyView;
    return 1;
  }

  // This memory lives as long as the process, like the definitions that it describes.
  private static NativeViewComponent* DescribeComponents(ViewDefinition[] views)
  {
    var result = (NativeViewComponent*)NativeMemory.AllocZeroed(
        (nuint)Math.Max(views.Length, 1), (nuint)sizeof(NativeViewComponent));
    for (var index = 0; index < views.Length; index++)
    {
      var view = views[index];
      var names = (NativeUtf8*)NativeMemory.AllocZeroed(
          (nuint)Math.Max(view.PropNames.Count, 1), (nuint)sizeof(NativeUtf8));
      for (var prop = 0; prop < view.PropNames.Count; prop++)
      {
        names[prop] = AllocateUtf8(view.PropNames[prop]);
      }
      result[index] = new NativeViewComponent
      {
        Name = AllocateUtf8(view.ComponentName),
        PropNames = names,
        PropCount = view.PropNames.Count,
        IsContentIsland = view.IsContentIsland ? 1 : 0,
        SizesToContent = view.SizesToContent ? 1 : 0,
      };
    }
    return result;
  }

  private static NativeUtf8 AllocateUtf8(string value)
  {
    var bytes = Encoding.UTF8.GetBytes(value);
    var data = (byte*)NativeMemory.Alloc((nuint)Math.Max(bytes.Length, 1));
    bytes.CopyTo(new Span<byte>(data, bytes.Length));
    return new NativeUtf8 { Data = data, Length = bytes.Length };
  }

  private static nint ToHandle(object value) => GCHandle.ToIntPtr(GCHandle.Alloc(value));

  private static T FromHandle<T>(nint handle) => (T)GCHandle.FromIntPtr(handle).Target!;

  [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
  private static nint CreateProps(int component)
  {
    try
    {
      var definition = definitions[component];
      return ToHandle(new PropsBox(definition, definition.CreateProps()));
    }
    catch (Exception exception)
    {
      ViewErrors.Report(null, "Creating view props failed", exception);
      return 0;
    }
  }

  [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
  private static nint CloneProps(nint props)
  {
    var source = FromHandle<PropsBox>(props);
    return ToHandle(new PropsBox(source.Definition, source.Current));
  }

  // The host calls this on the JavaScript thread, inside the commit that creates the props. It takes
  // ownership of the value handle.
  [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
  private static void SetProp(nint props, int index, nint runtimeContext, nint valueHandle)
  {
    DotnetRuntimeContext? context = null;
    PropsBox? box = null;
    try
    {
      context = FromHandle<DotnetRuntimeContext>(runtimeContext);
      box = FromHandle<PropsBox>(props);
      var runtime = context.Runtime;
      using var scope = JavaScriptHandleScope.Enter(runtime.Context);
      using var value = runtime.FromOwnedValueHandle(valueHandle);
      box.Current = box.Definition.SetProp(box.Current, index, value, runtime, context);
    }
    catch (Exception exception)
    {
      // One bad value keeps its old value, and the other props still apply.
      var name = box is null ? "?" : $"{box.Definition.ViewName}.{box.Definition.PropNames[index]}";
      ViewErrors.Report(context, $"The value of view prop '{name}' was ignored", exception);
    }
  }

  [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
  private static void ReleaseProps(nint props)
  {
    if (props != 0)
    {
      GCHandle.FromIntPtr(props).Free();
    }
  }

  [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
  private static nint CreateView(int component, nint runtimeContext, int tag, NativeViewHost* host)
  {
    var viewHost = new ViewHost(*host);
    DotnetRuntimeContext? context = null;
    try
    {
      context = FromHandle<DotnetRuntimeContext>(runtimeContext);
      var view = definitions[component].CreateView(context);
      view.Attach(context, viewHost, tag);
      return ToHandle(view);
    }
    catch (Exception exception)
    {
      ViewErrors.Report(context, $"Creating the view '{definitions[component].ViewName}' failed", exception);
      viewHost.Release();
      return 0;
    }
  }

  [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
  private static nint CreateContent(nint view, nint compositor)
  {
    var target = FromHandle<ExpoView>(view);
    return RunOnUI(target, "Creating the content", () => target.CreateNativeContent(compositor));
  }

  [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
  private static void UpdateProps(nint view, nint props)
  {
    var target = FromHandle<ExpoView>(view);
    var next = FromHandle<PropsBox>(props).Current;
    RunOnUI(target, "Updating the props", () =>
    {
      target.ApplyProps(next);
      return 0;
    });
  }

  [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
  private static void UpdateLayout(nint view, float width, float height, float pointScaleFactor)
  {
    var target = FromHandle<ExpoView>(view);
    RunOnUI(target, "Updating the layout", () =>
    {
      target.Layout(new ViewLayout(width, height, pointScaleFactor));
      return 0;
    });
  }

  [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
  private static void DestroyView(nint view)
  {
    var handle = GCHandle.FromIntPtr(view);
    var target = (ExpoView)handle.Target!;
    handle.Free();
    RunOnUI(target, "Disposing", () =>
    {
      target.DisposeFromHost();
      return 0;
    });
  }

  private static nint RunOnUI(ExpoView view, string action, Func<nint> body)
  {
    try
    {
      return view.RunOnUI(body);
    }
    catch (Exception exception)
    {
      ViewErrors.Report(
          view.AttachedContext, $"{action} of the view '{view.GetType().Name}' failed", exception);
      return 0;
    }
  }

  private sealed class EventPayload(
      DotnetRuntimeContext context, string eventName, Func<JavaScriptRuntime, JavaScriptValue> create)
  {
    public nint Encode()
    {
      try
      {
        var runtime = context.Runtime;
        using var scope = JavaScriptHandleScope.Enter(runtime.Context);
        using var value = create(runtime);
        return value.Detach();
      }
      catch (Exception exception)
      {
        ViewErrors.Report(context, $"Encoding the payload of view event '{eventName}' failed", exception);
        return 0;
      }
    }
  }

  [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
  private static nint EncodePayload(nint payload) => FromHandle<EventPayload>(payload).Encode();

  [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
  private static void ReleasePayload(nint payload) => GCHandle.FromIntPtr(payload).Free();

  // The view serializes these calls and makes none after Release.
  private sealed class ViewHost(NativeViewHost native) : IViewHost
  {
    public void DispatchEvent(
        DotnetRuntimeContext context,
        string eventName,
        Func<JavaScriptRuntime, JavaScriptValue>? createPayload)
    {
      var name = Encoding.UTF8.GetBytes(eventName);
      var payload = createPayload is null ? 0 : ToHandle(new EventPayload(context, eventName, createPayload));
      fixed (byte* data = name)
      {
        native.DispatchEvent(native.Context, data, name.Length, payload, &EncodePayload, &ReleasePayload);
      }
    }

    public void SetContentSize(float width, float height) =>
        native.SetContentSize(native.Context, width, height);

    public void Release() => native.Release(native.Context);
  }
}
