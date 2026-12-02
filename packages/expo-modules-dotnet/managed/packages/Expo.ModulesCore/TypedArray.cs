using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Expo.ModulesCore;

/// <summary>A JavaScript typed array over an owned <see cref="ArrayBuffer" />, accepted by generated Expo module bindings.</summary>
/// <remarks>
/// Each instance owns one <see cref="ArrayBuffer" /> lease plus a byte offset and a byte length.
/// <see cref="Dispose" /> atomically releases that lease and is idempotent, but does not
/// synchronize disposal with active use. Call <see cref="Retain" /> to give a concurrent consumer
/// independent ownership. The backing wrappers have no finalizers; callers must dispose this view
/// promptly. A <c>TypedArray</c> parameter accepts each of the eleven kinds and receives the sealed
/// type of that kind. Only this assembly can add a kind.
/// </remarks>
public abstract class TypedArray : IDisposable
{
  private ArrayBuffer? buffer;
  private readonly int byteOffset;
  private readonly int byteLength;

  /// <summary>Creates a view over <paramref name="buffer" />; the view owns the buffer only when this constructor succeeds.</summary>
  /// <exception cref="ArgumentNullException">Thrown when <paramref name="buffer" /> is <see langword="null" />.</exception>
  /// <exception cref="ArgumentOutOfRangeException">
  /// Thrown when an argument is negative, the view extends past the end of the buffer, or the
  /// offset or the length is not a multiple of <paramref name="bytesPerElement" />.
  /// </exception>
  private protected TypedArray(ArrayBuffer buffer, int byteOffset, int byteLength, int bytesPerElement)
  {
    ArrayBufferViews.CheckRange(buffer, byteOffset, byteLength, bytesPerElement);
    this.buffer = buffer;
    this.byteOffset = byteOffset;
    this.byteLength = byteLength;
    BytesPerElement = bytesPerElement;
  }

  /// <summary>Gets the kind of this view.</summary>
  public abstract TypedArrayKind Kind { get; }

  /// <summary>Gets the buffer that holds this view's bytes.</summary>
  /// <remarks>The view owns the returned buffer. Do not dispose it; dispose the view instead.</remarks>
  /// <exception cref="ObjectDisposedException">Thrown after this view has been disposed.</exception>
  public ArrayBuffer Buffer
  {
    get
    {
      ThrowIfDisposed();
      return buffer!;
    }
  }

  /// <summary>Gets the offset in bytes from the start of <see cref="Buffer" /> to the first byte of this view.</summary>
  /// <exception cref="ObjectDisposedException">Thrown after this view has been disposed.</exception>
  public int ByteOffset
  {
    get
    {
      ThrowIfDisposed();
      return byteOffset;
    }
  }

  /// <summary>Gets the number of bytes in this view, <see cref="Length" /> times <see cref="BytesPerElement" />.</summary>
  /// <exception cref="ObjectDisposedException">Thrown after this view has been disposed.</exception>
  public int ByteLength
  {
    get
    {
      ThrowIfDisposed();
      return byteLength;
    }
  }

  /// <summary>Gets the number of elements in this view.</summary>
  /// <exception cref="ObjectDisposedException">Thrown after this view has been disposed.</exception>
  public int Length
  {
    get
    {
      ThrowIfDisposed();
      return byteLength / BytesPerElement;
    }
  }

  /// <summary>Gets the size of one element in bytes.</summary>
  public int BytesPerElement { get; }

  /// <summary>Creates an independently owned view of the same kind over the same backing storage.</summary>
  /// <remarks>
  /// The returned view owns a retained lease and must be disposed independently. Changes to the
  /// shared storage remain visible through both views.
  /// </remarks>
  /// <exception cref="ObjectDisposedException">Thrown after this view has been disposed.</exception>
  public abstract TypedArray Retain();

  /// <summary>Invokes an action with this view's writable bytes borrowed for the synchronous callback.</summary>
  /// <remarks>The supplied span is valid only until the callback returns.</remarks>
  /// <exception cref="ArgumentNullException">Thrown when <paramref name="action" /> is <see langword="null" />.</exception>
  /// <exception cref="ObjectDisposedException">Thrown after this view has been disposed.</exception>
  public void WithBytes(ArrayBufferBytesAction action)
  {
    ArgumentNullException.ThrowIfNull(action);
    WithBytes(bytes =>
    {
      action(bytes);
      return 0;
    });
  }

  /// <summary>Invokes a function with this view's writable bytes borrowed for the synchronous callback.</summary>
  /// <remarks>The supplied span is valid only until the callback returns.</remarks>
  /// <exception cref="ArgumentNullException">Thrown when <paramref name="action" /> is <see langword="null" />.</exception>
  /// <exception cref="ObjectDisposedException">Thrown after this view has been disposed.</exception>
  public TResult WithBytes<TResult>(ArrayBufferBytesFunc<TResult> action)
  {
    ArgumentNullException.ThrowIfNull(action);
    ThrowIfDisposed();
    return ArrayBufferViews.WithBytes(buffer!, byteOffset, byteLength, action);
  }

  /// <summary>Invokes an action with this view's readable bytes borrowed for the synchronous callback.</summary>
  /// <remarks>The supplied span is valid only until the callback returns.</remarks>
  /// <exception cref="ArgumentNullException">Thrown when <paramref name="action" /> is <see langword="null" />.</exception>
  /// <exception cref="ObjectDisposedException">Thrown after this view has been disposed.</exception>
  public void WithReadOnlyBytes(ArrayBufferReadOnlyBytesAction action)
  {
    ArgumentNullException.ThrowIfNull(action);
    WithReadOnlyBytes(bytes =>
    {
      action(bytes);
      return 0;
    });
  }

  /// <summary>Invokes a function with this view's readable bytes borrowed for the synchronous callback.</summary>
  /// <remarks>The supplied span is valid only until the callback returns.</remarks>
  /// <exception cref="ArgumentNullException">Thrown when <paramref name="action" /> is <see langword="null" />.</exception>
  /// <exception cref="ObjectDisposedException">Thrown after this view has been disposed.</exception>
  public TResult WithReadOnlyBytes<TResult>(ArrayBufferReadOnlyBytesFunc<TResult> action)
  {
    ArgumentNullException.ThrowIfNull(action);
    ThrowIfDisposed();
    return ArrayBufferViews.WithReadOnlyBytes(buffer!, byteOffset, byteLength, action);
  }

  /// <summary>Asynchronously invokes an action with this view's writable bytes.</summary>
  /// <remarks>
  /// JavaScript-backed views schedule the callback on their owning JavaScript runtime. The
  /// cancellation token can cancel the returned task before the callback starts.
  /// </remarks>
  /// <exception cref="ArgumentNullException">Thrown when <paramref name="action" /> is <see langword="null" />.</exception>
  /// <exception cref="ObjectDisposedException">Thrown after this view has been disposed.</exception>
  public Task WithBytesAsync(ArrayBufferBytesAction action, CancellationToken cancellationToken = default)
  {
    ArgumentNullException.ThrowIfNull(action);
    return WithBytesAsync<object?>(bytes =>
    {
      action(bytes);
      return null;
    }, cancellationToken);
  }

  /// <summary>Asynchronously invokes a function with this view's writable bytes.</summary>
  /// <remarks>
  /// JavaScript-backed views schedule the callback on their owning JavaScript runtime. The
  /// cancellation token can cancel the returned task before the callback starts.
  /// </remarks>
  /// <exception cref="ArgumentNullException">Thrown when <paramref name="action" /> is <see langword="null" />.</exception>
  /// <exception cref="ObjectDisposedException">Thrown after this view has been disposed.</exception>
  public Task<TResult> WithBytesAsync<TResult>(
      ArrayBufferBytesFunc<TResult> action,
      CancellationToken cancellationToken = default)
  {
    ArgumentNullException.ThrowIfNull(action);
    ThrowIfDisposed();
    return ArrayBufferViews.WithBytesAsync(buffer!, byteOffset, byteLength, action, cancellationToken);
  }

  /// <summary>Asynchronously invokes an action with this view's readable bytes.</summary>
  /// <remarks>
  /// JavaScript-backed views schedule the callback on their owning JavaScript runtime. The
  /// cancellation token can cancel the returned task before the callback starts.
  /// </remarks>
  /// <exception cref="ArgumentNullException">Thrown when <paramref name="action" /> is <see langword="null" />.</exception>
  /// <exception cref="ObjectDisposedException">Thrown after this view has been disposed.</exception>
  public Task WithReadOnlyBytesAsync(
      ArrayBufferReadOnlyBytesAction action,
      CancellationToken cancellationToken = default)
  {
    ArgumentNullException.ThrowIfNull(action);
    return WithReadOnlyBytesAsync<object?>(bytes =>
    {
      action(bytes);
      return null;
    }, cancellationToken);
  }

  /// <summary>Asynchronously invokes a function with this view's readable bytes.</summary>
  /// <remarks>
  /// JavaScript-backed views schedule the callback on their owning JavaScript runtime. The
  /// cancellation token can cancel the returned task before the callback starts.
  /// </remarks>
  /// <exception cref="ArgumentNullException">Thrown when <paramref name="action" /> is <see langword="null" />.</exception>
  /// <exception cref="ObjectDisposedException">Thrown after this view has been disposed.</exception>
  public Task<TResult> WithReadOnlyBytesAsync<TResult>(
      ArrayBufferReadOnlyBytesFunc<TResult> action,
      CancellationToken cancellationToken = default)
  {
    ArgumentNullException.ThrowIfNull(action);
    ThrowIfDisposed();
    return ArrayBufferViews.WithReadOnlyBytesAsync(buffer!, byteOffset, byteLength, action, cancellationToken);
  }

  /// <summary>Releases this view's buffer lease.</summary>
  /// <remarks>Calling this method more than once is safe and has no further effect.</remarks>
  public void Dispose() => Interlocked.Exchange(ref buffer, null)?.Dispose();

  // Retains the buffer and builds a view of the same range; the retained lease is released when
  // the constructor throws.
  private protected TView RetainAs<TView>(Func<ArrayBuffer, int, int, TView> create)
      where TView : TypedArray
  {
    ThrowIfDisposed();
    var retained = buffer!.Retain();
    try
    {
      return create(retained, byteOffset, byteLength);
    }
    catch
    {
      retained.Dispose();
      throw;
    }
  }

  // Builds a view over the whole of a new buffer; the buffer is released when the constructor throws.
  private protected static TView Own<TView>(
      ArrayBuffer buffer,
      int byteLength,
      Func<ArrayBuffer, int, int, TView> create)
      where TView : TypedArray
  {
    try
    {
      return create(buffer, 0, byteLength);
    }
    catch
    {
      buffer.Dispose();
      throw;
    }
  }

  private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(buffer is null, this);
}

/// <summary>A typed array whose elements are <typeparamref name="T" />.</summary>
/// <remarks>
/// Element access is a callback that borrows a <see cref="Span{T}" /> over exactly the view's bytes,
/// with no copy. There is no indexer: each borrow is one bridge call that must run on the JavaScript
/// thread for a JavaScript-backed view, so an indexer would hide one bridge call per element.
/// Before each element borrow of a non-empty view, the storage address is checked to be a multiple
/// of <see cref="TypedArray.BytesPerElement" />; misaligned storage throws
/// <see cref="InvalidOperationException" />, and <see cref="TypedArray.WithBytes(ArrayBufferBytesAction)" />
/// or <see cref="ToArray" /> still work on it.
/// </remarks>
public abstract class TypedArray<T> : TypedArray
    where T : unmanaged
{
  private protected TypedArray(ArrayBuffer buffer, int byteOffset, int byteLength)
      : base(buffer, byteOffset, byteLength, Unsafe.SizeOf<T>())
  {
  }

  /// <summary>Invokes an action with this view's writable elements borrowed for the synchronous callback.</summary>
  /// <remarks>The supplied span is valid only until the callback returns.</remarks>
  /// <exception cref="ArgumentNullException">Thrown when <paramref name="action" /> is <see langword="null" />.</exception>
  /// <exception cref="ObjectDisposedException">Thrown after this view has been disposed.</exception>
  /// <exception cref="InvalidOperationException">Thrown when the storage is not aligned to the element size.</exception>
  public void WithElements(TypedArrayElementsAction<T> action)
  {
    ArgumentNullException.ThrowIfNull(action);
    WithElements(elements =>
    {
      action(elements);
      return 0;
    });
  }

  /// <summary>Invokes a function with this view's writable elements borrowed for the synchronous callback.</summary>
  /// <remarks>The supplied span is valid only until the callback returns.</remarks>
  public TResult WithElements<TResult>(TypedArrayElementsFunc<T, TResult> action)
  {
    ArgumentNullException.ThrowIfNull(action);
    var kindName = TypedArrayKinds.NameOf(Kind);
    return WithBytes(bytes => action(TypedArrayElements.Cast<T>(bytes, kindName)));
  }

  /// <summary>Invokes an action with this view's readable elements borrowed for the synchronous callback.</summary>
  /// <remarks>The supplied span is valid only until the callback returns.</remarks>
  public void WithReadOnlyElements(TypedArrayReadOnlyElementsAction<T> action)
  {
    ArgumentNullException.ThrowIfNull(action);
    WithReadOnlyElements(elements =>
    {
      action(elements);
      return 0;
    });
  }

  /// <summary>Invokes a function with this view's readable elements borrowed for the synchronous callback.</summary>
  /// <remarks>The supplied span is valid only until the callback returns.</remarks>
  public TResult WithReadOnlyElements<TResult>(TypedArrayReadOnlyElementsFunc<T, TResult> action)
  {
    ArgumentNullException.ThrowIfNull(action);
    var kindName = TypedArrayKinds.NameOf(Kind);
    return WithReadOnlyBytes(bytes => action(TypedArrayElements.Cast<T>(bytes, kindName)));
  }

  /// <summary>Asynchronously invokes an action with this view's writable elements.</summary>
  /// <remarks>
  /// JavaScript-backed views schedule the callback on their owning JavaScript runtime. The
  /// cancellation token can cancel the returned task before the callback starts.
  /// </remarks>
  public Task WithElementsAsync(TypedArrayElementsAction<T> action, CancellationToken cancellationToken = default)
  {
    ArgumentNullException.ThrowIfNull(action);
    return WithElementsAsync<object?>(elements =>
    {
      action(elements);
      return null;
    }, cancellationToken);
  }

  /// <summary>Asynchronously invokes a function with this view's writable elements.</summary>
  public Task<TResult> WithElementsAsync<TResult>(
      TypedArrayElementsFunc<T, TResult> action,
      CancellationToken cancellationToken = default)
  {
    ArgumentNullException.ThrowIfNull(action);
    var kindName = TypedArrayKinds.NameOf(Kind);
    return WithBytesAsync(bytes => action(TypedArrayElements.Cast<T>(bytes, kindName)), cancellationToken);
  }

  /// <summary>Asynchronously invokes an action with this view's readable elements.</summary>
  public Task WithReadOnlyElementsAsync(
      TypedArrayReadOnlyElementsAction<T> action,
      CancellationToken cancellationToken = default)
  {
    ArgumentNullException.ThrowIfNull(action);
    return WithReadOnlyElementsAsync<object?>(elements =>
    {
      action(elements);
      return null;
    }, cancellationToken);
  }

  /// <summary>Asynchronously invokes a function with this view's readable elements.</summary>
  public Task<TResult> WithReadOnlyElementsAsync<TResult>(
      TypedArrayReadOnlyElementsFunc<T, TResult> action,
      CancellationToken cancellationToken = default)
  {
    ArgumentNullException.ThrowIfNull(action);
    var kindName = TypedArrayKinds.NameOf(Kind);
    return WithReadOnlyBytesAsync(
        bytes => action(TypedArrayElements.Cast<T>(bytes, kindName)), cancellationToken);
  }

  /// <summary>Copies this view's elements into an independent managed array.</summary>
  /// <remarks>Copies bytes, so it works on storage at any address.</remarks>
  /// <exception cref="ObjectDisposedException">Thrown after this view has been disposed.</exception>
  public T[] ToArray() => WithReadOnlyBytes<T[]>(CopyToArray);

  /// <summary>Asynchronously copies this view's elements into an independent managed array.</summary>
  /// <remarks>
  /// JavaScript-backed views schedule work on their owning JavaScript runtime. The cancellation
  /// token can cancel the returned task before its callback starts.
  /// </remarks>
  public async Task<T[]> ToArrayAsync(CancellationToken cancellationToken = default) =>
      await WithReadOnlyBytesAsync<T[]>(CopyToArray, cancellationToken).ConfigureAwait(false);

  // Allocates a zero-filled native-backed view; the byte length is checked before allocation.
  private protected static TView AllocateView<TView>(int length, Func<ArrayBuffer, int, int, TView> create)
      where TView : TypedArray
  {
    var byteLength = ArrayBufferViews.CheckedByteLength(length, Unsafe.SizeOf<T>(), nameof(length));
    return Own(ArrayBuffer.Allocate(byteLength), byteLength, create);
  }

  // Copies elements into a new native-backed view; the byte length is checked before allocation.
  private protected static TView CopyView<TView>(ReadOnlySpan<T> elements, Func<ArrayBuffer, int, int, TView> create)
      where TView : TypedArray
  {
    var byteLength = ArrayBufferViews.CheckedByteLength(elements.Length, Unsafe.SizeOf<T>(), nameof(elements));
    return Own(ArrayBuffer.CopyFrom(MemoryMarshal.AsBytes(elements)), byteLength, create);
  }

  // Copies bytes into the new array through its byte view, so no element is read from the borrowed
  // storage and no alignment check is needed.
  private static T[] CopyToArray(ReadOnlySpan<byte> bytes)
  {
    var result = new T[bytes.Length / Unsafe.SizeOf<T>()];
    bytes.CopyTo(MemoryMarshal.AsBytes(result.AsSpan()));
    return result;
  }
}
