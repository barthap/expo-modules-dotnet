using Expo.JSI.Internal;
using Expo.JSI.Tests.Fixtures;
using Xunit;

namespace Expo.JSI.Tests.Runtime;

public sealed class JavaScriptScopedRefTests
{
  [Fact]
  public void OwnedValueRefReadsNestedPropertyWithoutDisposableIntermediates()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate(
          "({ user: { name: 'expo' } })",
          "scoped-ref-nested-property.js"
      );

      var property = value.Ref.AsObject()
          .GetProperty("user")
          .AsObject()
          .GetProperty("name");

      Assert.Equal(JavaScriptValueKind.String, property.Kind);
      Assert.Equal("expo", property.AsString());
      return true;
    });
  }

  [Fact]
  public void RefRetainReturnsOwnedValueThatSurvivesScope()
  {
    using var fixture = HermesRuntimeFixture.Create();

    using var retained = fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate(
          "({ message: 'retained' })",
          "scoped-ref-retain.js"
      );

      return value.Ref.AsObject().GetProperty("message").Retain();
    });

    fixture.Runtime.Execute(_ =>
    {
      Assert.Equal("retained", retained.AsString());
      return true;
    });
  }

  [Fact]
  public void RefTraversalReleasesTemporaryHandlesThroughExistingCounters()
  {
    using var fixture = HermesRuntimeFixture.Create();
    fixture.ResetCounters();

    fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate(
          "({ user: { name: 'expo' } })",
          "scoped-ref-release.js"
      );

      var name = value.Ref.AsObject()
          .GetProperty("user")
          .AsObject()
          .GetProperty("name");

      Assert.Equal("expo", name.AsString());
      return true;
    });

    Assert.True(fixture.Counters.ReleasedValues >= 3);
  }

  [Fact]
  public void RefOutsideRuntimeAccessThrows()
  {
    using var fixture = HermesRuntimeFixture.Create();
    using var value = fixture.Runtime.Execute(_ =>
      fixture.Evaluate("'outside'", "scoped-ref-outside.js"));

    var error = Assert.Throws<InvalidOperationException>(() => _ = value.Ref);
    Assert.Contains("Scoped JavaScript refs require active runtime access", error.Message);
  }

  [Fact]
  public void DefaultRefFailsBeforeTouchingNative()
  {
    var error = Assert.Throws<ObjectDisposedException>(ReadDefaultRefString);
    Assert.Equal("JavaScriptHandleScope", error.ObjectName);
  }

  private static void ReadDefaultRefString()
  {
    JavaScriptValueRef value = default;
    _ = value.AsString();
  }

  [Fact]
  public void RefFromDisposedOwnedValueThrows()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var value = runtime.CreateString("disposed");
      value.Dispose();

      Assert.Throws<ObjectDisposedException>(() => _ = value.Ref);
      return true;
    });
  }

  // RetainAsObject is one retain-as call with the object expectation. The result is owned and
  // outlives the frame, and every JavaScript object passes, functions and buffers included.
  [Fact]
  public void RetainAsObjectReturnsAnOwnedObjectForEveryObjectValue()
  {
    using var fixture = HermesRuntimeFixture.Create();
    var sources = new[]
    {
      "({ tag: 'object' })",
      "Object.assign([1], { tag: 'array' })",
      "Object.assign(function () {}, { tag: 'function' })",
      "Object.assign(new ArrayBuffer(1), { tag: 'buffer' })",
    };

    var retained = fixture.Runtime.Execute(_ => sources.Select(source =>
    {
      using var value = fixture.Evaluate(source, "retain-as-object.js");
      return value.Ref.RetainAsObject();
    }).ToArray());

    var tags = fixture.Runtime.Execute(_ =>
    {
      var read = retained.Select(target =>
      {
        using var tag = target.GetProperty("tag");
        return tag.AsString();
      }).ToArray();
      foreach (var target in retained)
      {
        target.Dispose();
      }
      return read;
    });

    Assert.Equal(new[] { "object", "array", "function", "buffer" }, tags);
  }

  [Theory]
  [InlineData("5")]
  [InlineData("'x'")]
  [InlineData("null")]
  [InlineData("undefined")]
  [InlineData("Symbol('s')")]
  public void RetainAsObjectRejectsEveryOtherValue(string source)
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate(source, "retain-as-object-reject.js");
      var error = Assert.Throws<InvalidOperationException>(() =>
      {
        using var target = value.Ref.RetainAsObject();
      });
      Assert.Contains("Value is not an object.", error.Message, StringComparison.Ordinal);
      return true;
    });
  }

  [Fact]
  public void RetainAsObjectCreatesOneOwnedHandle()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(_ =>
    {
      using var value = fixture.Evaluate("({})", "retain-as-object-count.js");
      fixture.ResetCounters();
      using var target = value.Ref.RetainAsObject();
      var counters = fixture.Counters;
      Assert.Equal(1u, counters.OwnedValuesCreatedLinked + counters.OwnedValuesCreatedUnlinked);
      return true;
    });
  }

  // A thread uses the same scope memory again, so a ref must see that its own scope ended.
  [Fact]
  public void EachRefThrowsAfterItsScopeEnded()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var array = fixture.Evaluate("[1]", "scoped-ref-ended-array.js");
      using var buffer = fixture.Evaluate("new ArrayBuffer(1)", "scoped-ref-ended-buffer.js");
      JavaScriptValueRef valueRef;
      JavaScriptObjectRef objectRef;
      JavaScriptArrayRef arrayRef;
      JavaScriptArrayBufferRef bufferRef;
      using (JavaScriptHandleScope.Enter(runtime.Context))
      {
        valueRef = array.Ref;
        objectRef = valueRef.AsObject();
        arrayRef = valueRef.AsArray();
        bufferRef = buffer.Ref.AsArrayBuffer();
        Assert.Equal("1", valueRef.CoerceToString());
        Assert.Equal(1u, arrayRef.Length);
      }

      AssertEnded(valueRef, objectRef, arrayRef, bufferRef);
      using (JavaScriptHandleScope.Enter(runtime.Context))
      {
        AssertEnded(valueRef, objectRef, arrayRef, bufferRef);
      }
      return true;
    });
  }

  private static void AssertEnded(
      JavaScriptValueRef valueRef,
      JavaScriptObjectRef objectRef,
      JavaScriptArrayRef arrayRef,
      JavaScriptArrayBufferRef bufferRef)
  {
    var ended = 0;
    try { _ = valueRef.Kind; } catch (ObjectDisposedException) { ended++; }
    try { valueRef.AsObject(); } catch (ObjectDisposedException) { ended++; }
    try { objectRef.GetProperty("0"); } catch (ObjectDisposedException) { ended++; }
    try { _ = arrayRef.Length; } catch (ObjectDisposedException) { ended++; }
    try { bufferRef.Retain(); } catch (ObjectDisposedException) { ended++; }
    Assert.Equal(5, ended);
  }

  [Fact]
  public void ARefOfAnOuterScopeStaysValidAfterInnerScopes()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var value = fixture.Evaluate("({ a: 'outer' })", "scoped-ref-outer.js");
      var outer = value.Ref.AsObject();
      for (var index = 0; index < 3; index++)
      {
        Assert.Equal(10, Nest(runtime, 10));
      }
      Assert.Equal("outer", outer.GetProperty("a").AsString());
      return true;
    });

    static int Nest(JavaScriptRuntime runtime, int depth) =>
        depth == 0 ? 0 : runtime.Execute(inner => Nest(inner, depth - 1) + 1);
  }

  // The scopes of one thread use one list of handles for each depth.
  [Fact]
  public void EachScopeReleasesItsOwnHandlesOnce()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      using var array = fixture.Evaluate("Array.from({ length: 2000 }, (_, i) => i)", "scoped-ref-many.js");
      foreach (var count in new uint[] { 2000, 3, 0, 5 })
      {
        fixture.ResetCounters();
        runtime.Execute(_ =>
        {
          var elements = array.Ref.AsArray();
          for (uint index = 0; index < count; index++)
          {
            Assert.Equal(index, elements.GetValue(index).AsDouble());
          }
          Assert.Equal(0u, fixture.Counters.ReleasedValues);
          return true;
        });
        // The elements and the array handle.
        Assert.Equal(count + 1, fixture.Counters.ReleasedValues);
      }
      return true;
    });
  }

  [Fact]
  public void AScopeEndsOnceAndInStackOrder()
  {
    using var fixture = HermesRuntimeFixture.Create();

    fixture.Runtime.Execute(runtime =>
    {
      var outer = JavaScriptHandleScope.Enter(runtime.Context);
      var inner = JavaScriptHandleScope.Enter(runtime.Context);
      Assert.True(DisposeThrows(outer));
      Assert.False(DisposeThrows(inner));

      var next = JavaScriptHandleScope.Enter(runtime.Context);
      Assert.True(DisposeThrows(inner));
      Assert.False(DisposeThrows(next));
      Assert.False(DisposeThrows(outer));
      Assert.True(runtime.HasExclusiveRuntimeAccess);
      return true;
    });
    Assert.False(fixture.Runtime.HasExclusiveRuntimeAccess);

    static bool DisposeThrows(JavaScriptHandleScope scope)
    {
      try
      {
        scope.Dispose();
        return false;
      }
      catch (InvalidOperationException)
      {
        return true;
      }
    }
  }
}
