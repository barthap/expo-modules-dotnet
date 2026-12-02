using Xunit;

namespace Expo.ModulesCore.Tests.Errors;

// JavaScript callers match on error.code, so the codes must be the upstream iOS codes, and the
// message must name both what the binding expects and what it got.
public sealed class TypedArrayExceptionTests
{
  [Fact]
  public void NotTypedArrayNamesBothSidesAndHasTheIosCode()
  {
    var exception = new NotTypedArrayException("a Float32Array", "a number");

    Assert.IsAssignableFrom<CodedException>(exception);
    Assert.Equal("Expected a Float32Array, but got a number", exception.Message);
    Assert.Equal("ERR_NOT_TYPED_ARRAY", exception.Code);
    Assert.Equal("a Float32Array", exception.Expected);
    Assert.Null(exception.InnerException);
  }

  [Fact]
  public void KindMismatchNamesBothKindsAndHasTheIosCode()
  {
    var exception = new TypedArrayKindMismatchException("a Float32Array", "a Uint8Array");

    Assert.IsAssignableFrom<CodedException>(exception);
    Assert.Equal("Expected a Float32Array, but got a Uint8Array", exception.Message);
    Assert.Equal("ERR_TYPED_ARRAY_KIND_MISMATCH", exception.Code);
    Assert.Equal("a Float32Array", exception.Expected);
    Assert.Equal("a Uint8Array", exception.Received);
  }

  [Fact]
  public void NullTextsAreRejected()
  {
    Assert.Throws<ArgumentNullException>(() => new NotTypedArrayException(null!, "x"));
    Assert.Throws<ArgumentNullException>(() => new NotTypedArrayException("x", null!));
    Assert.Throws<ArgumentNullException>(() => new TypedArrayKindMismatchException(null!, "x"));
    Assert.Throws<ArgumentNullException>(() => new TypedArrayKindMismatchException("x", null!));
  }
}
