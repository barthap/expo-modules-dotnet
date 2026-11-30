namespace Expo.ModulesCore;

/// <summary>A JavaScript <c>DataView</c> over an owned <see cref="ArrayBuffer" />, accepted by generated Expo module bindings.</summary>
/// <remarks>
/// A byte view with no element type, so it is not a <see cref="TypedArray" /> and a
/// <see cref="TypedArray" /> parameter does not accept it. Read multi-byte values with
/// <see cref="System.Buffers.Binary.BinaryPrimitives" /> on the borrowed bytes and pick the byte order
/// there; JavaScript <c>DataView</c> getters default to big-endian. Each instance owns one
/// <see cref="ArrayBuffer" /> lease plus a byte offset and a byte length, with the ownership rules of
/// <see cref="TypedArray" />. The name is also used by <c>System.Data.DataView</c>; a file that imports
/// both namespaces writes <c>Expo.ModulesCore.DataView</c>.
/// </remarks>
public sealed class DataView : IDisposable
{
  private ArrayBuffer? buffer;
  private readonly int byteOffset;
  private readonly int byteLength;

  /// <summary>Creates a view over <paramref name="buffer" />; the view owns the buffer only when this constructor succeeds.</summary>
  /// <exception cref="ArgumentNullException">Thrown when <paramref name="buffer" /> is <see langword="null" />.</exception>
  /// <exception cref="ArgumentOutOfRangeException">
  /// Thrown when an argument is negative or the view extends past the end of the buffer.
  /// </exception>
  internal DataView(ArrayBuffer buffer, int byteOffset, int byteLength)
  {
    ArrayBufferViews.CheckRange(buffer, byteOffset, byteLength, 1);
    this.buffer = buffer;
    this.byteOffset = byteOffset;
    this.byteLength = byteLength;
  }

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

  /// <summary>Gets the number of bytes in this view.</summary>
  /// <exception cref="ObjectDisposedException">Thrown after this view has been disposed.</exception>
  public int ByteLength
  {
    get
    {
      ThrowIfDisposed();
      return byteLength;
    }
  }

  /// <summary>Allocates a zero-filled native-backed view with the requested byte length.</summary>
  /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="byteLength" /> is negative.</exception>
  public static DataView Allocate(int byteLength)
  {
    var allocated = ArrayBuffer.Allocate(byteLength);
    return Own(allocated, byteLength);
  }

  /// <summary>Copies the supplied bytes into a new native-backed view.</summary>
  /// <remarks>The new view has storage independent from the supplied span.</remarks>
  public static DataView CopyFrom(ReadOnlySpan<byte> bytes) => Own(ArrayBuffer.CopyFrom(bytes), bytes.Length);

  /// <summary>Creates an independently owned view over the same backing storage.</summary>
  /// <remarks>
  /// The returned view owns a retained lease and must be disposed independently. Changes to the
  /// shared storage remain visible through both views.
  /// </remarks>
  /// <exception cref="ObjectDisposedException">Thrown after this view has been disposed.</exception>
  public DataView Retain()
  {
    ThrowIfDisposed();
    var retained = buffer!.Retain();
    try
    {
      return new DataView(retained, byteOffset, byteLength);
    }
    catch
    {
      retained.Dispose();
      throw;
    }
  }

  /// <summary>Copies this view's bytes into an independent managed array.</summary>
  public byte[] ToArray() => WithReadOnlyBytes(bytes => bytes.ToArray());

  /// <summary>Asynchronously copies this view's bytes into an independent managed array.</summary>
  public async Task<byte[]> ToArrayAsync(CancellationToken cancellationToken = default) =>
      await WithReadOnlyBytesAsync(bytes => bytes.ToArray(), cancellationToken).ConfigureAwait(false);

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

  private static DataView Own(ArrayBuffer buffer, int byteLength)
  {
    try
    {
      return new DataView(buffer, 0, byteLength);
    }
    catch
    {
      buffer.Dispose();
      throw;
    }
  }

  private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(buffer is null, this);
}
