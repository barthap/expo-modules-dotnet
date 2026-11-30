using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Expo.ModulesCore;

namespace Expo.ModulesCore.Tests.SharedObjects;

// Only SharedObjectMemoryPressureTests may use these types. Their static fields are shared, and
// one test class runs its tests one at a time.
[ExpoModule("MemoryPressureThings", Classes = new[]
{
  typeof(PressureEntry),
  typeof(PlainPressureEntry),
  typeof(EventPressureEntry),
  typeof(PressureRef),
  typeof(PlainPressureRef),
})]
public sealed partial class MemoryPressureThingsModule
{
  public static PressureEntry? Kept;

  public static EventPressureEntry? KeptWithEvent;

  [JS]
  public PressureEntry Make(double amount) => new(amount, 0);

  [JS]
  public PressureEntry ReturnKept() =>
      Kept ?? throw new InvalidOperationException("No kept pressure entry.");

  [JS]
  public PlainPressureEntry MakePlain() => new();

  [JS]
  public EventPressureEntry ReturnKeptWithEvent() =>
      KeptWithEvent ?? throw new InvalidOperationException("No kept event pressure entry.");

  [JS]
  public PressureRef WrapWithPressure(double amount) => new(new PressureResource(), (long)amount);

  [JS]
  public PlainPressureRef WrapPlain() => new(new PressureResource());
}

[ExpoSharedObject]
public sealed partial class PressureEntry : SharedObject
{
  public static PressureEntry? LastConstructed;

  private readonly long amount;
  private int remainingHookFailures;

  [JS]
  public PressureEntry(double amount, double hookFailures)
  {
    this.amount = (long)amount;
    remainingHookFailures = (int)hookFailures;
    LastConstructed = this;
  }

  public int HookCalls { get; private set; }

  public int ReleaseCount { get; private set; }

  [JS]
  public double Amount => amount;

  protected override long GetAdditionalMemoryPressure()
  {
    HookCalls++;
    if (remainingHookFailures > 0)
    {
      remainingHookFailures--;
      throw new CodedException("ERR_PRESSURE_HOOK", "pressure hook failed");
    }
    return amount;
  }

  protected override void OnRelease() => ReleaseCount++;
}

// Declares an event so that the pressure hook can observe whether event state exists yet.
[ExpoSharedObject]
public sealed partial class EventPressureEntry : SharedObject
{
  private int remainingHookFailures;

  public EventPressureEntry(int hookFailures)
  {
    remainingHookFailures = hookFailures;
  }

  [Event]
  public partial Func<Task> OnTick { get; }

  // One entry per hook call: whether the event member was usable while the hook ran.
  public List<bool> EventUsableInHook { get; } = new();

  public bool EventUsable()
  {
    try
    {
      _ = OnTick;
      return true;
    }
    catch (InvalidOperationException)
    {
      return false;
    }
  }

  protected override long GetAdditionalMemoryPressure()
  {
    EventUsableInHook.Add(EventUsable());
    if (remainingHookFailures > 0)
    {
      remainingHookFailures--;
      throw new CodedException("ERR_PRESSURE_HOOK", "pressure hook failed");
    }
    return 0;
  }
}

[ExpoSharedObject]
public sealed partial class PlainPressureEntry : SharedObject
{
  [JS]
  public double Kind => 1;
}

public sealed class PressureResource
{
}

[ExpoSharedObject]
public sealed partial class PressureRef : SharedRef<PressureResource>
{
  private readonly long amount;

  public PressureRef(PressureResource reference, long amount)
      : base(reference)
  {
    this.amount = amount;
  }

  [JS]
  public double Amount => amount;

  protected override long GetAdditionalMemoryPressure() => amount;
}

[ExpoSharedObject]
public sealed partial class PlainPressureRef : SharedRef<PressureResource>
{
  public PlainPressureRef(PressureResource reference)
      : base(reference)
  {
  }

  [JS]
  public double Amount => 0;
}
