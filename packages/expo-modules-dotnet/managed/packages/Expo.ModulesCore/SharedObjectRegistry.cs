using Expo.JSI;

namespace Expo.ModulesCore;

internal interface ISharedObjectLifetime
{
  void ReleaseFromSharedObjectRegistry();
}

/// <summary>
/// Pairing steps of the registered-class route that must run outside the registry gate.
/// Tests observe them to inject failures and assert lock-free JSI work.
/// </summary>
internal enum SharedObjectPairingStep
{
  ExistingWeakObjectLocked,
  InstanceObjectCreated,
  NativeStateAttached,
  WeakObjectCreated,
}

internal enum SharedObjectEventDispatchStep
{
  WeakObjectLocked,
  EntryRevalidated,
}

internal sealed class SharedObjectEntry(
    long id,
    ISharedObjectLifetime instance,
    JavaScriptWeakObject weakObject,
    SharedObjectNativeState nativeState)
{
  internal long Id { get; } = id;

  internal ISharedObjectLifetime Instance { get; } = instance;

  internal JavaScriptWeakObject WeakObject { get; } = weakObject;

  internal SharedObjectNativeState NativeState { get; } = nativeState;

  internal bool IsReleased { get; set; }
}

internal sealed class SharedObjectRegistry : IDisposable
{
  private readonly object gate = new();
  private readonly Dictionary<long, SharedObjectEntry> entriesById = [];
  private readonly Dictionary<ISharedObjectLifetime, SharedObjectEntry> entriesByInstance =
      new(ReferenceEqualityComparer.Instance);
  private readonly Dictionary<long, SharedObject> pendingReservations = [];
  private readonly JavaScriptRuntime runtime;
  private long nextEntryId = 1;
  private bool disposed;

  internal SharedObjectRegistry(JavaScriptRuntime runtime)
  {
    this.runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
  }

  internal int Count
  {
    get
    {
      lock (gate)
      {
        return entriesById.Count;
      }
    }
  }

  internal JavaScriptRuntime Runtime => runtime;

  internal bool IsGateEnteredForTesting => Monitor.IsEntered(gate);

  internal Action<SharedObjectPairingStep>? PairingStepForTesting { get; set; }

  internal Action<SharedObjectEventDispatchStep, long>? EventDispatchStepForTesting { get; set; }

  /// <summary>
  /// Encodes a caller-owned public shared object through its registered class. A first-pairing
  /// failure rolls the instance back to an unpaired, retryable state; ownership stays with the
  /// module author.
  /// </summary>
  internal JavaScriptObject GetOrCreateJavaScriptObject(
      SharedObject instance,
      SharedObjectClassRegistration registration) =>
      PairRegisteredInstance(instance, registration, constructorOwned: false);

  /// <summary>
  /// Pairs an instance returned by an authored <c>[JS]</c> constructor. The construction path
  /// owns the instance, so any pairing failure marks it terminal and invokes its
  /// <see cref="SharedObject.OnRelease"/> exactly once outside registry and weak-wrapper locks.
  /// </summary>
  internal JavaScriptObject PairConstructorOwnedInstance(
      SharedObject instance,
      SharedObjectClassRegistration registration) =>
      PairRegisteredInstance(instance, registration, constructorOwned: true);

  private JavaScriptObject PairRegisteredInstance(
      SharedObject instance,
      SharedObjectClassRegistration registration,
      bool constructorOwned)
  {
    ArgumentNullException.ThrowIfNull(instance);
    ArgumentNullException.ThrowIfNull(registration);

    try
    {
      if (!ReferenceEquals(registration.Registry, this))
      {
        throw new InvalidOperationException(
            "The shared object class registration belongs to another runtime context."
        );
      }
      if (instance.GetType() != registration.SharedObjectType)
      {
        throw new InvalidOperationException(
            $"The shared object runtime type '{instance.GetType()}' does not exactly match the " +
                $"registered class '{registration.SharedObjectType}'."
        );
      }

      long reservationId = 0;
      SharedObjectEntry? existing = null;
      lock (gate)
      {
        ThrowIfDisposedLocked();
        if (instance.TryReserveForPairing(this))
        {
          reservationId = nextEntryId++;
          pendingReservations.Add(reservationId, instance);
        }
        else if (!entriesByInstance.TryGetValue(instance, out existing))
        {
          throw new InvalidOperationException("The shared object has already been released.");
        }
      }

      if (existing is not null)
      {
        return LockExistingEntry(existing);
      }

      long additionalMemoryPressure;
      try
      {
        // @ref docs/specs/modules-core-shared-objects.md "Shared Objects Report Additional Memory Pressure"
        // The hook runs before any event state or JavaScript object exists, so a throwing hook
        // needs no JSI cleanup and its own exception reaches JavaScript.
        additionalMemoryPressure = instance.ReadAdditionalMemoryPressure();
        registration.InitializeEvents(instance);
      }
      catch
      {
        lock (gate)
        {
          pendingReservations.Remove(reservationId);
        }
        if (!constructorOwned)
        {
          instance.RollBackReservation(this);
        }
        throw;
      }
      return BuildAndCommitReservation(
          instance,
          registration,
          reservationId,
          constructorOwned,
          additionalMemoryPressure
      );
    }
    catch (Exception pairingFailure) when (constructorOwned)
    {
      // The construction path owns the instance from the moment the authored constructor
      // returned, so even a pre-reservation rejection is terminal. For post-reservation
      // failures the transactional rollback already released the instance, and this release
      // deliberately re-fires for them too. The exchange guard inside the release keeps this
      // convergent with the transactional rollback's own release and with NativeState
      // rollback re-entry.
      List<Exception>? releaseFailures = null;
      TryCleanup(
          ((ISharedObjectLifetime)instance).ReleaseFromSharedObjectRegistry,
          ref releaseFailures
      );
      if (releaseFailures is not null)
      {
        throw new AggregateException([pairingFailure, .. releaseFailures]);
      }
      throw;
    }
  }

  private JavaScriptObject LockExistingEntry(SharedObjectEntry existing)
  {
    JavaScriptObject? locked = null;
    try
    {
      locked = existing.WeakObject.Lock();
      PairingStepForTesting?.Invoke(SharedObjectPairingStep.ExistingWeakObjectLocked);

      SharedObjectEntry? deadEntry = null;
      lock (gate)
      {
        ThrowIfDisposedLocked();
        var stillActive = entriesById.TryGetValue(existing.Id, out var current) &&
            ReferenceEquals(current, existing) &&
            !existing.IsReleased;
        if (stillActive && locked is not null)
        {
          var result = locked;
          locked = null;
          return result;
        }
        if (stillActive)
        {
          deadEntry = TakeTerminalEntryLocked(existing.Id);
        }
      }

      if (deadEntry is not null)
      {
        CompleteTerminalEntry(deadEntry);
        throw new InvalidOperationException(
            "The shared JavaScript object is no longer available."
        );
      }
      throw new InvalidOperationException("The shared object has already been released.");
    }
    finally
    {
      locked?.Dispose();
    }
  }

  private JavaScriptObject BuildAndCommitReservation(
      SharedObject instance,
      SharedObjectClassRegistration registration,
      long reservationId,
      bool constructorOwned,
      long additionalMemoryPressure)
  {
    JavaScriptObject? value = null;
    JavaScriptWeakObject? weak = null;
    var attached = false;

    try
    {
      value = registration.CreateInstanceObject();
      PairingStepForTesting?.Invoke(SharedObjectPairingStep.InstanceObjectCreated);
      // @ref docs/specs/modules-core-shared-objects.md "Shared Objects Report Additional Memory Pressure"
      if (additionalMemoryPressure > 0)
      {
        value.SetExternalMemoryPressure(additionalMemoryPressure);
      }
      var nativeState = new SharedObjectNativeState(this, reservationId);
      value.SetNativeState(nativeState);
      attached = true;
      PairingStepForTesting?.Invoke(SharedObjectPairingStep.NativeStateAttached);
      weak = value.CreateWeak();
      PairingStepForTesting?.Invoke(SharedObjectPairingStep.WeakObjectCreated);

      lock (gate)
      {
        if (disposed || !pendingReservations.Remove(reservationId))
        {
          throw new InvalidOperationException(
              "The runtime context was torn down before the shared object pairing committed."
          );
        }

        instance.CommitPairing(this);
        var entry = new SharedObjectEntry(reservationId, instance, weak, nativeState);
        entriesById.Add(reservationId, entry);
        entriesByInstance.Add(instance, entry);
      }

      return value;
    }
    catch (Exception pairingFailure)
    {
      lock (gate)
      {
        pendingReservations.Remove(reservationId);
      }

      List<Exception>? failures = [pairingFailure];
      if (attached)
      {
        TryCleanup(value!.ClearNativeState<SharedObjectNativeState>, ref failures);
      }
      if (weak is not null)
      {
        TryCleanup(weak.Dispose, ref failures);
      }
      if (value is not null)
      {
        TryCleanup(value.Dispose, ref failures);
      }

      if (constructorOwned)
      {
        TryCleanup(
            ((ISharedObjectLifetime)instance).ReleaseFromSharedObjectRegistry,
            ref failures
        );
      }
      else
      {
        instance.RollBackReservation(this);
      }

      throw new AggregateException(failures!);
    }
  }

  internal ISharedObjectLifetime ResolveManaged(JavaScriptObject value)
  {
    ArgumentNullException.ThrowIfNull(value);
    var state = value.GetNativeState<SharedObjectNativeState>();

    lock (gate)
    {
      ThrowIfDisposedLocked();
      if (!state.Registry.TryGetTarget(out var owner) ||
          !ReferenceEquals(owner, this) ||
          !entriesById.TryGetValue(state.EntryId, out var entry) ||
          entry.IsReleased)
      {
        throw new InvalidOperationException("The JavaScript object is not an active shared object.");
      }

      return entry.Instance;
    }
  }

  internal JavaScriptObject GetLiveJavaScriptObject(SharedObject instance)
  {
    ArgumentNullException.ThrowIfNull(instance);
    SharedObjectEntry entry;
    lock (gate)
    {
      ThrowIfDisposedLocked();
      if (!entriesByInstance.TryGetValue(instance, out entry!) || entry.IsReleased)
      {
        throw new InvalidOperationException("The shared object event target has been released.");
      }
    }

    JavaScriptObject? target = null;
    try
    {
      target = entry.WeakObject.Lock();
      EventDispatchStepForTesting?.Invoke(SharedObjectEventDispatchStep.WeakObjectLocked, entry.Id);
      lock (gate)
      {
        ThrowIfDisposedLocked();
        if (target is null ||
            !entriesById.TryGetValue(entry.Id, out var current) ||
            !ReferenceEquals(current, entry) ||
            entry.IsReleased)
        {
          throw new InvalidOperationException("The shared object event target is no longer available.");
        }
      }
      EventDispatchStepForTesting?.Invoke(SharedObjectEventDispatchStep.EntryRevalidated, entry.Id);
      var result = target;
      target = null;
      return result;
    }
    finally
    {
      target?.Dispose();
    }
  }

  internal void ReleaseFromJavaScript(JavaScriptObject value)
  {
    ArgumentNullException.ThrowIfNull(value);
    var state = value.GetNativeState<SharedObjectNativeState>();
    SharedObjectEntry? entry;

    lock (gate)
    {
      ThrowIfDisposedLocked();
      if (!state.Registry.TryGetTarget(out var owner) || !ReferenceEquals(owner, this))
      {
        throw new InvalidOperationException("The JavaScript object belongs to another registry.");
      }

      entry = TakeTerminalEntryLocked(state.EntryId);
    }

    if (entry is not null)
    {
      CompleteTerminalEntry(entry);
    }
  }

  internal void Release(long entryId)
  {
    SharedObjectEntry? entry;
    lock (gate)
    {
      entry = TakeTerminalEntryLocked(entryId);
    }

    if (entry is not null)
    {
      CompleteTerminalEntry(entry);
    }
  }

  public void Dispose()
  {
    List<SharedObjectEntry> terminalEntries;
    lock (gate)
    {
      if (disposed)
      {
        return;
      }

      disposed = true;
      terminalEntries = entriesById.Values.Where(entry => !entry.IsReleased).ToList();
      foreach (var entry in terminalEntries)
      {
        entry.IsReleased = true;
      }
      entriesById.Clear();
      entriesByInstance.Clear();
      // Cancel in-flight reservations; the pairing thread observes the missing reservation at
      // commit time and rolls back outside the gate without creating a live pair.
      pendingReservations.Clear();
    }

    List<Exception>? failures = null;
    foreach (var entry in terminalEntries)
    {
      TryCleanup(entry.WeakObject.Dispose, ref failures);
      TryCleanup(entry.Instance.ReleaseFromSharedObjectRegistry, ref failures);
    }

    if (failures is not null)
    {
      throw new AggregateException(failures);
    }
  }

  private SharedObjectEntry? TakeTerminalEntryLocked(long entryId)
  {
    if (disposed || !entriesById.Remove(entryId, out var entry) || entry.IsReleased)
    {
      return null;
    }

    entry.IsReleased = true;
    entriesByInstance.Remove(entry.Instance);
    return entry;
  }

  private static void CompleteTerminalEntry(SharedObjectEntry entry)
  {
    List<Exception>? failures = null;
    TryCleanup(entry.WeakObject.Dispose, ref failures);
    TryCleanup(entry.Instance.ReleaseFromSharedObjectRegistry, ref failures);
    if (failures is not null)
    {
      throw new AggregateException(failures);
    }
  }

  private void ThrowIfDisposedLocked()
  {
    ObjectDisposedException.ThrowIf(disposed, this);
  }

  private static void TryCleanup(Action action, ref List<Exception>? failures)
  {
    try
    {
      action();
    }
    catch (Exception exception)
    {
      (failures ??= []).Add(exception);
    }
  }
}

internal sealed class SharedObjectNativeState : IJavaScriptNativeState<SharedObjectNativeState>, IDisposable
{
  public static JavaScriptNativeStateTypeId TypeId { get; } =
      JavaScriptNativeStateTypeId.FromName(nameof(SharedObjectNativeState));

  internal WeakReference<SharedObjectRegistry> Registry { get; }

  internal long EntryId { get; }

  internal SharedObjectNativeState(SharedObjectRegistry registry, long entryId)
  {
    Registry = new WeakReference<SharedObjectRegistry>(registry);
    EntryId = entryId;
  }

  public void Dispose()
  {
    if (Registry.TryGetTarget(out var registry))
    {
      registry.Release(EntryId);
    }
  }
}
