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
}
