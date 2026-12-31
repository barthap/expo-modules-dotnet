using Expo.JSI;
using Expo.ModulesCore.Tests.Fixtures;
using Xunit;

namespace Expo.ModulesCore.Tests.Modules;

// The testhost counts every value handle that an entry of the counted API table hands back, and the
// handle that evaluate_script returns. These tests pin what one generated record decode creates.
public sealed class HandleCountTests
{
  // Derivation for one `m.take12(r12)` call, from the generated record decoder and the bridge. The
  // counters are reset after the script that builds r12 and before the call, and the call script
  // ends in `undefined`.
  //   Borrowed: the bridge makes the borrowed handle of the argument itself, without an entry of the
  //     table, so it is not counted. That is 0.
  //   Linked owned: the read entry returns the strings "s1".."s6" as text, without a handle. That is
  //     0. With the all-value slots test switch, it returns an owned handle for each of them, 6. With
  //     the no-batch entries test switch, AsObject() on the argument calls value_retain_as and
  //     returns an owned object, 1, and GetProperty("s1".."s6") calls object_get_property and
  //     returns an owned string each, 6. That is 7.
  //   Unlinked owned: the read entry returns the numbers "n1".."n6" without a handle. With each
  //     switch, each of them has an owned handle, 6. The Run call evaluates a script whose completion
  //     value is `undefined`, and evaluate_script counts that owned handle, 1. The result of the call
  //     adds ReturnHandles.
  //   Return handles: an undefined result has no handle. That is 0. With the all-value slots test
  //     switch, the binding returns CreateUndefined(), which calls create_primitive_value, and native
  //     frees the handle with delete, not release_value. That is 1. Every other owned handle is
  //     released through release_value, including the script result, which Run disposes.
  private static readonly uint ExpectedLinked12 =
      BoundaryMode.PlainFieldsHaveNoHandle ? 0u : BoundaryMode.BatchEntries ? 6u : 7u;
  private static readonly uint ExpectedUnlinked12 = 6 * HandlesOfNumberField + 1 + ReturnHandles;
  private const uint ExpectedBorrowed12 = 0;
  private const uint ReturnHandles = BoundaryMode.PlainSlots ? 0 : 1;
  private static uint HandlesOfNumberField => BoundaryMode.PlainFieldsHaveNoHandle ? 0u : 1u;

  private const string Record12Script =
      "globalThis.r12 = { n1: 1, n2: 2, n3: 3, n4: 4, n5: 5, n6: 6, " +
      "s1: 'a', s2: 'b', s3: 'c', s4: 'd', s5: 'e', s6: 'f' }; " +
      "globalThis.r13 = { ...r12, n7: 7 }; undefined";

  [Fact]
  public void Record12DecodeCreatesExactHandleCounts()
  {
    using var fixture = HandleCountFixture.Create();
    fixture.Run(Record12Script);

    fixture.Fixture.ResetCounters();
    fixture.Run("m.take12(r12); undefined");
    fixture.Fixture.WaitUntilIdle();

    var c = fixture.Fixture.Counters;
    Assert.Equal(ExpectedLinked12, c.OwnedValuesCreatedLinked);
    Assert.Equal(ExpectedUnlinked12, c.OwnedValuesCreatedUnlinked);
    Assert.Equal(ExpectedBorrowed12, c.BorrowedValuesCreated);
  }

  [Fact]
  public void OneMoreNumberFieldCreatesOneMoreHandleOnlyWithoutPlainFields()
  {
    using var fixture = HandleCountFixture.Create();
    fixture.Run(Record12Script);

    fixture.Fixture.ResetCounters();
    fixture.Run("m.take12(r12); undefined");
    fixture.Fixture.WaitUntilIdle();
    var c12 = fixture.Fixture.Counters;

    fixture.Fixture.ResetCounters();
    fixture.Run("m.take13(r13); undefined");
    fixture.Fixture.WaitUntilIdle();
    var c13 = fixture.Fixture.Counters;

    Assert.Equal(c12.OwnedValuesCreatedLinked, c13.OwnedValuesCreatedLinked);
    Assert.Equal(c12.OwnedValuesCreatedUnlinked + HandlesOfNumberField, c13.OwnedValuesCreatedUnlinked);
    Assert.Equal(c12.BorrowedValuesCreated, c13.BorrowedValuesCreated);
  }

  [Fact]
  public void OwnedHandlesCreatedEqualReleasedValuesAfterVoidCall()
  {
    using var fixture = HandleCountFixture.Create();
    fixture.Run(Record12Script);

    fixture.Fixture.ResetCounters();
    fixture.Run("m.take12(r12); undefined");
    fixture.Fixture.WaitUntilIdle();

    var c = fixture.Fixture.Counters;
    Assert.Equal(
        c.OwnedValuesCreatedLinked + c.OwnedValuesCreatedUnlinked - ReturnHandles,
        c.ReleasedValues);
  }

  [Fact]
  public void LinkedCountMatchesTrackedOwnedValuesWhileHeld()
  {
    using var fixture = HandleCountFixture.Create();
    var before = fixture.Fixture.Counters.OwnedValuesTracked;

    // One object, one string, and one number. The bridge links the object and the string into its
    // owned-value list and leaves the number out, so a change to that rule changes these counts.
    fixture.Fixture.ResetCounters();
    var held = fixture.Fixture.Runtime.Execute(_ => new[]
    {
      fixture.Fixture.Evaluate("({ held: true })", "handle-count-held-object.js"),
      fixture.Fixture.Evaluate("'held'", "handle-count-held-string.js"),
      fixture.Fixture.Evaluate("42", "handle-count-held-number.js"),
    });
    try
    {
      var c = fixture.Fixture.Counters;
      Assert.Equal(2u, c.OwnedValuesCreatedLinked);
      Assert.Equal(1u, c.OwnedValuesCreatedUnlinked);
      Assert.Equal(2u, c.OwnedValuesTracked - before);
      Assert.Equal(c.OwnedValuesCreatedLinked, c.OwnedValuesTracked - before);
    }
    finally
    {
      fixture.Fixture.Runtime.Execute(_ =>
      {
        foreach (var value in held)
        {
          value.Dispose();
        }
        return true;
      });
    }
  }

  [Fact]
  public void WeakObjectLockCountsTheValueHandleItReturns()
  {
    using var fixture = HandleCountFixture.Create();
    var before = fixture.Fixture.Counters.OwnedValuesTracked;

    // The lock result carries its owned value handle in a result struct of its own, so the counted
    // API table needs a wrapper for it. A locked object is linked into the owned-value list.
    var (target, weak) = fixture.Fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Fixture.Evaluate("({ weak: true })", "handle-count-weak.js");
      var targetObject = value.AsObject();
      return (targetObject, targetObject.CreateWeak());
    });
    JavaScriptObject? locked = null;
    try
    {
      fixture.Fixture.ResetCounters();
      locked = fixture.Fixture.Runtime.Execute(_ => weak.Lock());
      Assert.NotNull(locked);

      var c = fixture.Fixture.Counters;
      Assert.Equal(1u, c.OwnedValuesCreatedLinked);
      Assert.Equal(0u, c.OwnedValuesCreatedUnlinked);
      Assert.Equal(c.OwnedValuesCreatedLinked, c.OwnedValuesTracked - before - 1u);
    }
    finally
    {
      fixture.Fixture.Runtime.Execute(_ =>
      {
        locked?.Dispose();
        weak.Dispose();
        target.Dispose();
        return true;
      });
    }
  }

  // A tuple callback result decodes through the owned overload: the array and each element wrapper
  // it creates are released, so the tuple call leaves exactly as many unreleased handles as a
  // leaf-free int twin (the retained callback itself is the same in both).
  [Fact]
  public void TupleCallbackResultLeavesNoExtraHandle()
  {
    using var fixture = HandleCountFixture.Create();

    long Unreleased(string script)
    {
      fixture.Fixture.ResetCounters();
      fixture.Run(script);
      fixture.Fixture.WaitUntilIdle();
      var c = fixture.Fixture.Counters;
      return (long)c.OwnedValuesCreatedLinked + c.OwnedValuesCreatedUnlinked - c.ReleasedValues;
    }

    Assert.Equal(
        Unreleased("m.takeIntResult(() => 1); undefined"),
        Unreleased("m.takeTupleResult(() => [1, 'a']); undefined"));
  }
}
