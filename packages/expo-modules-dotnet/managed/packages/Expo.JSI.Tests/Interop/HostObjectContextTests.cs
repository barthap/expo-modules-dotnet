using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Expo.JSI.Internal;
using Expo.JSI.Interop;
using Expo.JSI.Tests.Fixtures;
using Xunit;

namespace Expo.JSI.Tests.Interop;

public sealed unsafe class HostObjectContextTests
{
  [Fact]
  public void AReleasedTokenIsUnknownAndASecondReleaseDoesNothing()
  {
    var first = new HostObjectContext(default, Descriptor()).ToIntPtr();
    HostObjectContext.Release(first);
    Assert.Throws<ObjectDisposedException>(() => HostObjectContext.FromIntPtr(first));

    var other = new HostObjectContext(default, Descriptor());
    var second = other.ToIntPtr();
    HostObjectContext.Release(first);

    Assert.Same(other, HostObjectContext.FromIntPtr(second));
    HostObjectContext.Release(second);
  }

  [Fact]
  public void AFailedCreationAfterANativeReleaseKeepsOtherHandles()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var baseline = HostObjectContext.ActiveCount;
    var targets = Enumerable.Range(0, 64).Select(_ => new object()).ToArray();
    using var native = new FakeNative(fixture.Runtime, &ReleaseAllocateAndFail, targets);

    var error = Assert.Throws<InvalidOperationException>(() => native.Runtime.CreateHostObject(Descriptor()));

    Assert.Equal("Native JSI error 137: Failed to create JavaScript host object.", error.Message);
    Assert.Equal(targets, native.Handles.Select(handle => handle.Target));
    Assert.Equal(baseline, HostObjectContext.ActiveCount);
  }

  [Fact]
  public void AFailedCreationBeforeOwnershipReleasesTheContext()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var native = new FakeNative(fixture.Runtime, &Fail, []);

    Assert.Throws<InvalidOperationException>(() => native.Runtime.CreateHostObject(Descriptor()));

    Assert.NotEqual(0, native.Token);
    Assert.Throws<ObjectDisposedException>(() => HostObjectContext.FromIntPtr(native.Token));
  }

  [Fact]
  public void CallbacksWithAReleasedTokenReportAnError()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var calls = 0;
    using var native = new FakeNative(fixture.Runtime, &Fail, []);
    var descriptor = new JavaScriptHostObjectDescriptor(
        Get: (runtime, _, _) => { calls++; return runtime.CreateUndefined(); },
        Set: (_, _, _, _) => calls++,
        GetPropertyNames: _ => { calls++; return []; });
    Assert.Throws<InvalidOperationException>(() => native.Runtime.CreateHostObject(descriptor));
    var name = (byte)'a';

    var read = native.Get(native.Token, default, &name, 1);
    var write = native.Set(native.Token, default, &name, 1, default);
    var names = native.GetPropertyNames(native.Token, default);

    Assert.False(read.IsOk);
    AssertDisposedError(read.Error);
    AssertDisposedError(write);
    Assert.Equal(0, names.Ok);
    AssertDisposedError(names.Error);
    Assert.Equal(0, calls);
  }

  [Fact]
  public void CollectedHostObjectsLeaveNoActiveContext()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var baseline = HostObjectContext.ActiveCount;

    fixture.Runtime.Execute(runtime =>
    {
      for (var index = 0; index < 8; index++)
      {
        using var hostObject = runtime.CreateHostObject(Descriptor());
      }
      return true;
    });
    Assert.Equal(baseline + 8, HostObjectContext.ActiveCount);

    fixture.CollectGarbageForTesting();
    fixture.WaitUntilIdle();
    Assert.Equal(baseline, HostObjectContext.ActiveCount);
  }

  [Fact]
  public void RuntimeTeardownLeavesNoActiveContext()
  {
    var baseline = HostObjectContext.ActiveCount;
    using (var fixture = HermesRuntimeFixture.Create())
    {
      fixture.Runtime.Execute(runtime =>
      {
        using var global = runtime.Global();
        using var hostObject = runtime.CreateHostObject(Descriptor());
        using var value = hostObject.AsValue();
        global.SetProperty("liveHostObject", value);
        return true;
      });
      Assert.Equal(baseline + 1, HostObjectContext.ActiveCount);
    }

    Assert.Equal(baseline, HostObjectContext.ActiveCount);
  }

  private static JavaScriptHostObjectDescriptor Descriptor() =>
      new(Get: (runtime, _, _) => runtime.CreateUndefined());

  private static void AssertDisposedError(ExpoJsiError error)
  {
    Assert.NotEqual(0, error.Code);
    Assert.Contains(nameof(ObjectDisposedException), error.GetMessageAndRelease());
  }

  // The failure comes after native took ownership: native releases the context, and other code gets
  // handles before managed code sees the error.
  [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
  private static ExpoJsiValueResult ReleaseAllocateAndFail(
      nint runtime,
      delegate* unmanaged[Cdecl]<nint, nint, byte*, int, ExpoJsiValueResult> get,
      delegate* unmanaged[Cdecl]<nint, nint, byte*, int, nint, ExpoJsiError> set,
      delegate* unmanaged[Cdecl]<nint, nint, ExpoJsiPropertyNamesResult> getPropertyNames,
      nint token,
      delegate* unmanaged[Cdecl]<nint, void> release)
  {
    release(token);
    FakeNative.Current!.AllocateHandles();
    return new ExpoJsiValueResult(0, 0, new ExpoJsiError(137, null, 0, 0, null));
  }

  // The failure comes before native took ownership, so native does not release the context.
  [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
  private static ExpoJsiValueResult Fail(
      nint runtime,
      delegate* unmanaged[Cdecl]<nint, nint, byte*, int, ExpoJsiValueResult> get,
      delegate* unmanaged[Cdecl]<nint, nint, byte*, int, nint, ExpoJsiError> set,
      delegate* unmanaged[Cdecl]<nint, nint, ExpoJsiPropertyNamesResult> getPropertyNames,
      nint token,
      delegate* unmanaged[Cdecl]<nint, void> release)
  {
    var native = FakeNative.Current!;
    native.Get = get;
    native.Set = set;
    native.GetPropertyNames = getPropertyNames;
    native.Token = token;
    return new ExpoJsiValueResult(0, 0, new ExpoJsiError(136, null, 0, 0, null));
  }

  // A runtime over a copy of the API table in which only the host-object entry is replaced.
  private sealed class FakeNative : IDisposable
  {
    private readonly ExpoJsiApi* table;
    private readonly object[] targets;

    internal FakeNative(
        JavaScriptRuntime runtime,
        delegate* unmanaged[Cdecl]<
            nint,
            delegate* unmanaged[Cdecl]<nint, nint, byte*, int, ExpoJsiValueResult>,
            delegate* unmanaged[Cdecl]<nint, nint, byte*, int, nint, ExpoJsiError>,
            delegate* unmanaged[Cdecl]<nint, nint, ExpoJsiPropertyNamesResult>,
            nint,
            delegate* unmanaged[Cdecl]<nint, void>,
            ExpoJsiValueResult> createHostObject,
        object[] targets)
    {
      this.targets = targets;
      table = (ExpoJsiApi*)NativeMemory.Alloc((nuint)sizeof(ExpoJsiApi));
      *table = *runtime.Context.Api;
      *(nint*)((byte*)table + Marshal.OffsetOf<ExpoJsiApi>("CreateHostObject")) = (nint)createHostObject;
      Runtime = new JavaScriptRuntime(new JsiContext(table, runtime.Context.RuntimeHandle));
      Current = this;
    }

    internal static FakeNative? Current { get; private set; }

    internal JavaScriptRuntime Runtime { get; }
    internal List<GCHandle> Handles { get; } = [];
    internal nint Token { get; set; }
    internal delegate* unmanaged[Cdecl]<nint, nint, byte*, int, ExpoJsiValueResult> Get { get; set; }
    internal delegate* unmanaged[Cdecl]<nint, nint, byte*, int, nint, ExpoJsiError> Set { get; set; }
    internal delegate* unmanaged[Cdecl]<nint, nint, ExpoJsiPropertyNamesResult> GetPropertyNames { get; set; }

    internal void AllocateHandles()
    {
      foreach (var target in targets)
      {
        Handles.Add(GCHandle.Alloc(target));
      }
    }

    public void Dispose()
    {
      Current = null;
      Handles.ForEach(handle => handle.Free());
      NativeMemory.Free(table);
    }
  }
}
