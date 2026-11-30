namespace Expo.ModulesCore;

/// <summary>Receives writable typed array elements for a synchronous callback.</summary>
/// <remarks>The span is valid only until the callback returns.</remarks>
public delegate void TypedArrayElementsAction<T>(Span<T> elements);

/// <summary>Receives writable typed array elements for a synchronous callback and returns a result.</summary>
/// <remarks>The span is valid only until the callback returns.</remarks>
public delegate TResult TypedArrayElementsFunc<T, TResult>(Span<T> elements);

/// <summary>Receives readable typed array elements for a synchronous callback.</summary>
/// <remarks>The span is valid only until the callback returns.</remarks>
public delegate void TypedArrayReadOnlyElementsAction<T>(ReadOnlySpan<T> elements);

/// <summary>Receives readable typed array elements for a synchronous callback and returns a result.</summary>
/// <remarks>The span is valid only until the callback returns.</remarks>
public delegate TResult TypedArrayReadOnlyElementsFunc<T, TResult>(ReadOnlySpan<T> elements);
