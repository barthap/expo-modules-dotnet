using Expo.JSI;
using Expo.ModulesCore.Codecs;

namespace Expo.ModulesCore;

/// <summary>
/// Owns managed module state for one JavaScript runtime.
///
/// This type is the C# bridge's narrow equivalent of the ownership role that
/// Expo's native <c>AppContext</c> plays upstream. Expo's <c>AppContext</c>
/// ties together a module registry, runtime access, lifecycle hooks, event
/// dispatch, scheduler integration, shared objects, and other app services for
/// a React runtime. <c>DotnetRuntimeContext</c> intentionally starts smaller: it owns
/// the generated module instances and generated host-function registrations
/// that are scoped to a single runtime.
///
/// The context exists so React Native host adapters can tear managed state down
/// deterministically when a runtime reloads or is destroyed. Without a
/// runtime-scoped owner, registration would install JSI host functions and then
/// rely on native host-function finalizers or ordinary GC timing to release
/// managed callback pins and module instances. A host adapter can instead call
/// <see cref="Dispose" /> for the context that belongs to the invalidated
/// runtime, releasing managed state promptly and making future use fail loudly.
///
/// Future module-facing APIs may expose a fuller <c>AppContext</c>-style object
/// for authored modules. This type should remain the low-level ownership
/// primitive for the generated binding layer unless that broader context takes
/// over the same lifetime responsibilities.
/// </summary>
public sealed class DotnetRuntimeContext : IDisposable
{
  private enum LifecycleState
  {
    Active,
    Disposing,
    Disposed,
  }

  private readonly object gate = new();
  private readonly List<GeneratedHostFunctionRegistration> hostFunctionRegistrations = [];
  // Reference equality: an entry is one registration, whatever Equals its type has.
  private HashSet<IDisposable> retainedCallbacks = new(ReferenceEqualityComparer.Instance);
  private readonly JavaScriptRuntime runtime;
  private readonly ModuleRegistry moduleRegistry;
  private readonly JavaScriptObjectFactory objects;
  private readonly ModuleEventEmitter events;
  private readonly SharedObjectRegistry sharedObjects;
  private readonly AppDirectories appDirectories;
  private readonly HostAppMetadata appMetadata;
  private readonly TypedArrayPrototypes typedArrayPrototypes = new();
  private readonly ArrayProbe arrayProbe = new();
  private LifecycleState state = LifecycleState.Active;
  private int disposingThreadId;

  /// <summary>
  /// Creates a context whose host supplied no app-scoped directories.
  /// </summary>
  /// <param name="runtimeArgument">The JavaScript runtime this context owns state for.</param>
  public DotnetRuntimeContext(JavaScriptRuntime runtimeArgument)
      : this(runtimeArgument, AppDirectories.Unconfigured)
  {
  }

  /// <summary>
  /// Creates a context with the app-scoped directories a platform host supplied.
  /// </summary>
  /// <remarks>
  /// The directories arrive at construction because module registration runs
  /// inside context creation, so a module constructor can observe the context
  /// before any post-creation setter would have run.
  /// </remarks>
  /// <param name="runtimeArgument">The JavaScript runtime this context owns state for.</param>
  /// <param name="directories">
  /// Host-supplied app-scoped directories. Pass
  /// <see cref="AppDirectories.Unconfigured" /> when the host has none.
  /// </param>
  public DotnetRuntimeContext(JavaScriptRuntime runtimeArgument, AppDirectories directories)
      : this(runtimeArgument, directories, HostAppMetadata.Unconfigured)
  {
  }

  /// <summary>
  /// Creates a context with host-supplied directories and native app versions.
  /// Both are available before module registration runs.
  /// </summary>
  public DotnetRuntimeContext(
      JavaScriptRuntime runtimeArgument,
      AppDirectories directories,
      HostAppMetadata metadata
  )
  {
    runtime = runtimeArgument ?? throw new ArgumentNullException(nameof(runtimeArgument));
    appDirectories = directories ?? throw new ArgumentNullException(nameof(directories));
    appMetadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
    objects = new JavaScriptObjectFactory(runtime);
    events = new ModuleEventEmitter(this);
    moduleRegistry = new ModuleRegistry(this, objects);
    sharedObjects = new SharedObjectRegistry(runtime);
  }

  /// <summary>
  /// Gets the low-level JavaScript runtime wrapper for advanced module code.
  /// </summary>
  /// <remarks>
  /// This accessor does not marshal work onto the JavaScript runtime thread and does not make JSI
  /// access thread-safe. Callers must already be running during valid runtime access or schedule work
  /// through the runtime scheduling APIs when needed. Values, objects, functions, and other owned
  /// wrappers created from this runtime must be disposed according to their ownership contracts and
  /// must not be used after this context is disposed or the host tears the runtime down.
  /// </remarks>
  public JavaScriptRuntime Runtime
  {
    get
    {
      lock (gate)
      {
        ThrowIfNotActiveLocked();
        return runtime;
      }
    }
  }

  public JavaScriptObjectFactory Objects
  {
    get
    {
      lock (gate)
      {
        ThrowIfNotActiveLocked();
        return objects;
      }
    }
  }

  public ModuleRegistry ModuleRegistry
  {
    get
    {
      lock (gate)
      {
        ThrowIfNotActiveLocked();
        return moduleRegistry;
      }
    }
  }

  public ModuleEventEmitter Events
  {
    get
    {
      lock (gate)
      {
        ThrowIfNotActiveLocked();
        return events;
      }
    }
  }

  /// <summary>
  /// A directory for temporary files the operating system may remove at any time.
  /// </summary>
  /// <exception cref="ObjectDisposedException">This context is disposed.</exception>
  /// <exception cref="AppDirectoryNotConfiguredException">The host supplied no cache directory.</exception>
  public string CacheDirectory
  {
    get
    {
      lock (gate)
      {
        ThrowIfNotActiveLocked();
        return appDirectories.CacheDirectory
            ?? throw new AppDirectoryNotConfiguredException(nameof(CacheDirectory));
      }
    }
  }

  /// <summary>
  /// A directory for app files that must survive cache eviction.
  /// </summary>
  /// <exception cref="ObjectDisposedException">This context is disposed.</exception>
  /// <exception cref="AppDirectoryNotConfiguredException">The host supplied no persistent files directory.</exception>
  public string PersistentFilesDirectory
  {
    get
    {
      lock (gate)
      {
        ThrowIfNotActiveLocked();
        return appDirectories.PersistentFilesDirectory
            ?? throw new AppDirectoryNotConfiguredException(nameof(PersistentFilesDirectory));
      }
    }
  }

  /// <summary>Gets the host-supplied native app versions for this context.</summary>
  /// <exception cref="ObjectDisposedException">This context is disposed.</exception>
  public HostAppMetadata AppMetadata
  {
    get
    {
      lock (gate)
      {
        ThrowIfNotActiveLocked();
        return appMetadata;
      }
    }
  }

  internal SharedObjectRegistry SharedObjects
  {
    get
    {
      lock (gate)
      {
        ThrowIfNotActiveLocked();
        return sharedObjects;
      }
    }
  }

  // @ref docs/specs/modules-core-codecs.md "Typed Array Codecs Prove The Kind By Prototype"
  // The prototype cache of the typed array and DataView codecs. A decode while the context is being
  // disposed, or after, fails like any other use of a disposed context.
  internal TypedArrayPrototypes TypedArrayPrototypes
  {
    get
    {
      lock (gate)
      {
        ThrowIfNotActiveLocked();
        return typedArrayPrototypes;
      }
    }
  }

  // The Array.isArray function of the list and tuple tests of generated unions. A test while the
  // context is being disposed, or after, fails like any other use of a disposed context.
  internal ArrayProbe ArrayProbe
  {
    get
    {
      lock (gate)
      {
        ThrowIfNotActiveLocked();
        return arrayProbe;
      }
    }
  }

  internal GeneratedHostFunctionRegistration RegisterHostFunction(
      JavaScriptTypedHostFunction callback,
      object callbackState
  )
  {
    var registration = new GeneratedHostFunctionRegistration(this, callback, callbackState);

    lock (gate)
    {
      try
      {
        ThrowIfNotActiveLocked();
        hostFunctionRegistrations.Add(registration);
      }
      catch
      {
        registration.Dispose();
        throw;
      }
    }

    return registration;
  }

  internal T RegisterRetainedCallback<T>(T callback)
      where T : IDisposable
  {
    ArgumentNullException.ThrowIfNull(callback);
    try
    {
      lock (gate)
      {
        ThrowIfNotActiveLocked();
        retainedCallbacks.Add(callback);
      }
    }
    catch
    {
      callback.Dispose();
      throw;
    }

    return callback;
  }

  // Does nothing for an absent entry: a registration that the context refused, or one that teardown
  // has already taken. It never throws because of the state of the context.
  internal void RemoveRetainedCallback(IDisposable callback)
  {
    lock (gate)
    {
      retainedCallbacks.Remove(callback);
    }
  }

  /// <summary>
  /// The number of entries in this context's retained set, for tests. The set holds callbacks and
  /// shared-object class installations. Disposing a callback removes its entry when no call of it runs
  /// and no await of it is pending. Context teardown empties the set.
  /// </summary>
  internal int RetainedCallbackCount
  {
    get
    {
      lock (gate)
      {
        return retainedCallbacks.Count;
      }
    }
  }

  public void Dispose()
  {
    List<GeneratedHostFunctionRegistration> registrations;
    HashSet<IDisposable> callbacks;

    lock (gate)
    {
      if (state == LifecycleState.Disposed)
      {
        return;
      }
      if (state == LifecycleState.Disposing)
      {
        if (disposingThreadId == Environment.CurrentManagedThreadId)
        {
          return;
        }
        while (state == LifecycleState.Disposing)
        {
          Monitor.Wait(gate);
        }
        return;
      }

      state = LifecycleState.Disposing;
      disposingThreadId = Environment.CurrentManagedThreadId;
      registrations = [.. hostFunctionRegistrations];
      hostFunctionRegistrations.Clear();
      // @ref docs/specs/modules-core-functions.md "Disposing A Callback Ends Its Retention"
      // A new set instead of Clear: a cleared set keeps its storage while authored code holds the
      // context.
      callbacks = retainedCallbacks;
      retainedCallbacks = new(ReferenceEqualityComparer.Instance);
    }

    List<Exception>? exceptions = null;
    try
    {
      DisposeAndCapture(sharedObjects, ref exceptions);
      foreach (var registration in registrations)
      {
        DisposeAndCapture(registration, ref exceptions);
      }
      foreach (var callback in callbacks)
      {
        if (callback is IRuntimeContextRetainedCallback retainedCallback)
        {
          DisposeAndCapture(retainedCallback.DisposeFromRuntimeContext, ref exceptions);
        }
        else
        {
          DisposeAndCapture(callback, ref exceptions);
        }
      }
      DisposeAndCapture(moduleRegistry.Dispose, ref exceptions);
      DisposeAndCapture(events, ref exceptions);
      DisposeAndCapture(objects, ref exceptions);
      DisposeAndCapture(typedArrayPrototypes, ref exceptions);
      DisposeAndCapture(arrayProbe, ref exceptions);
    }
    finally
    {
      lock (gate)
      {
        state = LifecycleState.Disposed;
        disposingThreadId = 0;
        Monitor.PulseAll(gate);
      }
    }

    if (exceptions is not null)
    {
      throw new AggregateException(exceptions);
    }
  }

  private static void DisposeAndCapture(IDisposable disposable, ref List<Exception>? exceptions) =>
      DisposeAndCapture(disposable.Dispose, ref exceptions);

  private static void DisposeAndCapture(Action dispose, ref List<Exception>? exceptions)
  {
    try
    {
      dispose();
    }
    catch (AggregateException exception)
    {
      (exceptions ??= []).AddRange(exception.InnerExceptions);
    }
    catch (Exception exception)
    {
      (exceptions ??= []).Add(exception);
    }
  }

  private void ThrowIfNotActiveLocked()
  {
    if (state != LifecycleState.Active)
    {
      throw new ObjectDisposedException(typeof(DotnetRuntimeContext).Name);
    }
  }
}
