using System;
using System.Threading.Tasks;

namespace Expo.ModulesCore.Tests.Modules;

// The generated Release reads the property, so it fails. The decode only calls the constructor.
public sealed record FailingReleaseRecord(ArrayBuffer Buffer)
{
  private readonly ArrayBuffer decoded = Buffer;

  public ArrayBuffer Buffer => throw new InvalidOperationException("release failed");

  public void DisposeBuffer() => decoded.Dispose();
}

// Each async member counts its starts before anything else, so a test can see if authored code ran.
[ExpoModule("AsyncStart", Classes = new[] { typeof(AsyncStartEntry) })]
public sealed partial class AsyncStartModule : Module
{
  public AsyncStartModule(DotnetRuntimeContext context)
      : base(context)
  {
  }

  [JS]
  public int Starts { get; private set; }

  [JS]
  public async Task<int> MeasureAsync(ArrayBuffer value)
  {
    Starts++;
    await Task.Yield();
    return value.ByteLength;
  }

  [JS]
  public async Task TouchAsync(ArrayBuffer value)
  {
    Starts++;
    await Task.Yield();
  }

  [JS]
  public async Task<int> CountAsync()
  {
    Starts++;
    await Task.Yield();
    return Starts;
  }

  [JS]
  public async Task RunAsync()
  {
    Starts++;
    await Task.Yield();
  }

  [JS]
  public Task<int> FailResultAsync(ArrayBuffer value) => throw new CodedException("ERR_CUSTOM", "custom code");

  [JS]
  public Task FailVoidAsync(ArrayBuffer value) => throw new CodedException("ERR_CUSTOM", "custom code");

  [JS]
  public Task FailWithFailingReleaseAsync(FailingReleaseRecord value)
  {
    value.DisposeBuffer();
    throw new CodedException("ERR_CUSTOM", "custom code");
  }

  [JS]
  public async Task<int> CallThenWaitAsync(JavaScriptCallback<int> callback)
  {
    var value = callback.Invoke();
    await Task.Yield();
    return value;
  }
}

[ExpoSharedObject("AsyncStartEntry")]
public sealed partial class AsyncStartEntry : SharedObject
{
  [JS]
  public AsyncStartEntry()
  {
  }

  [JS]
  public int Starts { get; private set; }

  [JS]
  public async Task<int> CountAsync()
  {
    Starts++;
    await Task.Yield();
    return Starts;
  }
}
