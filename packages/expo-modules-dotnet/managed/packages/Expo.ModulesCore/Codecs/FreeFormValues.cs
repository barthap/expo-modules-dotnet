using System.Globalization;
using System.Numerics;
using System.Text;
using Expo.JSI;

namespace Expo.ModulesCore.Codecs;

// @ref docs/specs/modules-core-codecs.md "Free-Form Values Decode To Plain Managed Values"
// One traversal for the three free-form codecs, so one rule set covers the whole value, at the
// root and at every depth.
//
// Decode classifies each object with Array.isArray, ArrayBuffer.isView, Object.prototype.toString
// and Object.keys. Those four functions and Array.prototype.slice are read at the first object of a
// decode call and disposed when the call ends, so a value with no object costs no lookup. An array
// node is copied with one call of Array.prototype.slice, with the value as this, and the copy is
// read with AsArray and indexed reads. The copy is always a real array, so the same path works on
// every engine, also for a Proxy over an array: JSI isArray is false for it in some Hermes builds
// that React Native ships, and a JSI read by decimal name returns undefined for it in the test host.
// The value itself is never passed to AsArray and its elements are never read by name.
//
// Every wrapper is owned and disposed at once, so a large value never fills the handle scope of the
// call. An exception from a JavaScript call or property read is wrapped where the call is made, with
// the path of the value being read; the recursive descent is never wrapped, so a rejection thrown
// deeper reaches the caller unchanged.
internal sealed class FreeFormValues : IDisposable
{
  internal const int MaxDepth = 64;

  private const string PlainObjectTag = "[object Object]";
  private const string NullAtRoot =
      "Cannot convert null or undefined to a free-form value that is not nullable. Declare the type as object? to accept it.";
  private const string FunctionOrSymbol =
      "Cannot convert a JavaScript function or symbol to a free-form value. Remove it, or declare the type as JavaScriptValue.";
  private const string BigIntValue =
      "Cannot convert a JavaScript bigint to a free-form value. Pass a number or a string, or declare the type as JavaScriptValue.";
  private const string BinaryValue =
      "Cannot convert a typed array, ArrayBuffer or DataView to a free-form value. Convert it to an array first, or declare the type as ArrayBuffer, Uint8Array or JavaScriptValue.";
  private const string ReadFailed =
      "Cannot read a JavaScript value as a free-form value, because JavaScript threw an error.";
  private const string TooDeep =
      "Cannot convert a value nested more than 64 levels deep, most likely because it contains itself. Remove the cycle, or declare the type as JavaScriptValue.";

  private readonly JavaScriptRuntime runtime;
  private readonly List<PathSegment> path = new();
  private JavaScriptFunction? isArray;
  private JavaScriptFunction? slice;
  private JavaScriptFunction? isView;
  private JavaScriptFunction? keys;
  private JavaScriptFunction? toStringFunction;

  private FreeFormValues(JavaScriptRuntime runtime)
  {
    this.runtime = runtime;
  }

  internal enum Root
  {
    Value,
    List,
    Dictionary,
  }

  internal static object Decode(JavaScriptValueRef value, JavaScriptRuntime runtime, Root root)
  {
    ArgumentNullException.ThrowIfNull(runtime);
    var kind = value.Kind;
    if (kind == JavaScriptValueKind.Object)
    {
      using var target = value.RetainAsObject();
      using var walker = new FreeFormValues(runtime);
      return walker.DecodeObject(target, root);
    }

    if (root == Root.List)
    {
      throw new InvalidOperationException(NotAList(ReceivedName(kind)));
    }

    if (root == Root.Dictionary)
    {
      throw new InvalidOperationException(NotADictionary(ReceivedName(kind)));
    }

    switch (kind)
    {
      case JavaScriptValueKind.Undefined:
      case JavaScriptValueKind.Null:
        throw new InvalidOperationException(NullAtRoot);
      case JavaScriptValueKind.Bool:
        return value.AsBool();
      case JavaScriptValueKind.Number:
        return value.AsDouble();
      case JavaScriptValueKind.String:
        return value.AsString();
      default:
        throw new InvalidOperationException(Unconvertible(kind));
    }
  }

  internal static JavaScriptValue Encode(object? value, JavaScriptRuntime runtime)
  {
    ArgumentNullException.ThrowIfNull(runtime);
    using var walker = new FreeFormValues(runtime);
    return walker.EncodeValue(value);
  }

  public void Dispose()
  {
    isArray?.Dispose();
    slice?.Dispose();
    isView?.Dispose();
    keys?.Dispose();
    toStringFunction?.Dispose();
  }

  private object DecodeObject(JavaScriptObject target, Root root)
  {
    if (path.Count >= MaxDepth)
    {
      throw Fail(TooDeep);
    }

    LoadFunctions();
    if (IsTrue(Call(isArray!, target)))
    {
      if (root == Root.Dictionary)
      {
        throw Fail(NotADictionary("array"));
      }
      return DecodeArray(target);
    }

    if (root == Root.List)
    {
      throw Fail(NotAList("object"));
    }

    if (IsTrue(Call(isView!, target)))
    {
      throw Fail(BinaryValue);
    }

    var tag = ReadTag(target);
    if (tag != PlainObjectTag)
    {
      throw Fail(NotPlainObject(tag));
    }

    return DecodeDictionary(target);
  }

  private List<object?> DecodeArray(JavaScriptObject target)
  {
    using var copy = Slice(target);
    var length = copy.Length;
    var result = new List<object?>(checked((int)length));
    for (uint index = 0; index < length; index++)
    {
      path.Add(PathSegment.At((int)index));
      using (var element = copy.GetValue(index))
      {
        result.Add(DecodeNested(element, element.Kind));
      }
      path.RemoveAt(path.Count - 1);
    }
    return result;
  }

  private Dictionary<string, object?> DecodeDictionary(JavaScriptObject target)
  {
    var names = ReadKeys(target);
    var result = new Dictionary<string, object?>(names.Count, StringComparer.Ordinal);
    foreach (var name in names)
    {
      path.Add(PathSegment.Named(name));
      using (var property = ReadProperty(target, name))
      {
        var kind = property.Kind;
        if (kind != JavaScriptValueKind.Undefined)
        {
          result[name] = DecodeNested(property, kind);
        }
      }
      path.RemoveAt(path.Count - 1);
    }
    return result;
  }

  private object? DecodeNested(JavaScriptValue value, JavaScriptValueKind kind)
  {
    switch (kind)
    {
      case JavaScriptValueKind.Undefined:
      case JavaScriptValueKind.Null:
        return null;
      case JavaScriptValueKind.Bool:
        return value.AsBool();
      case JavaScriptValueKind.Number:
        return value.AsDouble();
      case JavaScriptValueKind.String:
        return value.AsString();
      case JavaScriptValueKind.Object:
        using (var target = value.AsObject())
        {
          return DecodeObject(target, Root.Value);
        }
      default:
        throw Fail(Unconvertible(kind));
    }
  }

  // Object.keys returns a fresh array, which is read by index like the copy of an array node.
  private List<string> ReadKeys(JavaScriptObject target)
  {
    using var keysValue = Call(keys!, target);
    using var keyList = keysValue.AsArray();
    var count = keyList.Length;
    var names = new List<string>((int)count);
    for (uint index = 0; index < count; index++)
    {
      using var name = keyList.GetValue(index);
      names.Add(name.AsString());
    }
    return names;
  }

  // One call of Array.prototype.slice with the value as this. The result is a real array.
  private JavaScriptArray Slice(JavaScriptObject target)
  {
    try
    {
      using var copy = slice!.CallWithThis(target);
      return copy.AsArray();
    }
    // A JavaScript throw reaches managed code as JavaScriptException; a native failure keeps
    // InvalidOperationException. Both end the traversal with the read error and the path.
    catch (Exception error) when (error is JavaScriptException or InvalidOperationException)
    {
      throw Fail(ReadFailed, error);
    }
  }

  private string ReadTag(JavaScriptObject target)
  {
    JavaScriptValue tag;
    try
    {
      tag = toStringFunction!.CallWithThis(target);
    }
    catch (Exception error) when (error is JavaScriptException or InvalidOperationException)
    {
      throw Fail(ReadFailed, error);
    }

    using (tag)
    {
      return tag.IsString ? tag.AsString() : string.Empty;
    }
  }

  private JavaScriptValue Call(JavaScriptFunction function, JavaScriptObject argument)
  {
    try
    {
      return function.Call(argument);
    }
    catch (Exception error) when (error is JavaScriptException or InvalidOperationException)
    {
      throw Fail(ReadFailed, error);
    }
  }

  private JavaScriptValue ReadProperty(JavaScriptObject owner, string name)
  {
    try
    {
      return owner.GetProperty(name);
    }
    catch (Exception error) when (error is JavaScriptException or InvalidOperationException)
    {
      throw Fail(ReadFailed, error);
    }
  }

  private static bool IsTrue(JavaScriptValue verdict)
  {
    using (verdict)
    {
      return verdict.IsBool && verdict.AsBool();
    }
  }

  // The first object of a decode call reads the four functions. A global that is missing or of the
  // wrong type is an error, not a silent fallback.
  private void LoadFunctions()
  {
    if (toStringFunction is not null)
    {
      return;
    }

    using var global = runtime.Global();
    using var arrayConstructor = ReadObject(global, "Array");
    isArray = ReadFunction(arrayConstructor, "isArray", "Array.isArray");
    using var arrayPrototype = ReadObject(arrayConstructor, "prototype");
    slice = ReadFunction(arrayPrototype, "slice", "Array.prototype.slice");
    using var arrayBufferConstructor = ReadObject(global, "ArrayBuffer");
    isView = ReadFunction(arrayBufferConstructor, "isView", "ArrayBuffer.isView");
    using var objectConstructor = ReadObject(global, "Object");
    keys = ReadFunction(objectConstructor, "keys", "Object.keys");
    using var objectPrototype = ReadObject(objectConstructor, "prototype");
    toStringFunction = ReadFunction(objectPrototype, "toString", "Object.prototype.toString");
  }

  private JavaScriptObject ReadObject(JavaScriptObject owner, string name)
  {
    using var value = ReadProperty(owner, name);
    if (!value.IsObject && !value.IsFunction)
    {
      throw new InvalidOperationException($"The JavaScript runtime has no {name} object.");
    }
    return value.AsObject();
  }

  private JavaScriptFunction ReadFunction(JavaScriptObject owner, string name, string displayName)
  {
    using var value = ReadProperty(owner, name);
    if (!value.IsFunction)
    {
      throw new InvalidOperationException($"The JavaScript runtime has no {displayName} function.");
    }
    return value.AsFunction();
  }

  // @ref docs/specs/modules-core-codecs.md "Free-Form Values Encode From A Closed Pattern Set"
  private JavaScriptValue EncodeValue(object? value) => value switch
  {
    null => runtime.CreateNull(),
    bool boolean => runtime.CreateBool(boolean),
    string text => runtime.CreateString(text),
    sbyte number => EncodeNumber(number),
    byte number => EncodeNumber(number),
    short number => EncodeNumber(number),
    ushort number => EncodeNumber(number),
    int number => EncodeNumber(number),
    uint number => EncodeNumber(number),
    long number => EncodeNumber(number),
    ulong number => EncodeNumber(number),
    float number => EncodeNumber(number),
    double number => EncodeNumber(number),
    IReadOnlyDictionary<string, object?> dictionary => EncodeDictionary(dictionary),
    IReadOnlyList<object?> list => EncodeList(list),
    _ => throw Fail(Unsupported(value.GetType().FullName ?? value.GetType().Name)),
  };

  private JavaScriptValue EncodeNumber<T>(T value)
      where T : struct, INumber<T> =>
      runtime.CreateNumber(double.CreateChecked(value));

  private JavaScriptValue EncodeDictionary(IReadOnlyDictionary<string, object?> dictionary)
  {
    if (path.Count >= MaxDepth)
    {
      throw Fail(TooDeep);
    }

    using var target = runtime.CreateObject();
    foreach (var pair in dictionary)
    {
      path.Add(PathSegment.Named(pair.Key));
      using (var encoded = EncodeValue(pair.Value))
      {
        target.SetProperty(pair.Key, encoded);
      }
      path.RemoveAt(path.Count - 1);
    }
    return target.AsValue();
  }

  private JavaScriptValue EncodeList(IReadOnlyList<object?> list)
  {
    if (path.Count >= MaxDepth)
    {
      throw Fail(TooDeep);
    }

    using var target = runtime.CreateArray((uint)list.Count);
    for (var index = 0; index < list.Count; index++)
    {
      path.Add(PathSegment.At(index));
      using (var encoded = EncodeValue(list[index]))
      {
        target.SetValue((uint)index, encoded);
      }
      path.RemoveAt(path.Count - 1);
    }
    return target.AsValue();
  }

  private InvalidOperationException Fail(string reason, Exception? inner = null) =>
      new(path.Count == 0 ? reason : $"{reason} (path: {FormatPath()})", inner);

  private string FormatPath()
  {
    var builder = new StringBuilder();
    foreach (var segment in path)
    {
      if (segment.Name is { } name)
      {
        if (builder.Length > 0)
        {
          builder.Append('.');
        }
        builder.Append(name);
      }
      else
      {
        builder.Append('[').Append(segment.Index.ToString(CultureInfo.InvariantCulture)).Append(']');
      }
    }
    return builder.ToString();
  }

  private static string NotAList(string kind) =>
      $"Cannot convert a JavaScript {kind} to a free-form list, because it is not an array.";

  private static string NotADictionary(string kind) =>
      $"Cannot convert a JavaScript {kind} to a free-form dictionary, because it is not a plain object.";

  private static string NotPlainObject(string tag)
  {
    var name = tag.StartsWith("[object ", StringComparison.Ordinal) && tag.EndsWith(']')
        ? tag["[object ".Length..^1]
        : "object";
    return $"Cannot convert a JavaScript {name} to a free-form value, because it is not a plain object. Convert it first (a Date with toISOString(), a Map with Object.fromEntries, a Set with Array.from), or declare the type as JavaScriptValue.";
  }

  private static string Unsupported(string typeName) =>
      $"Cannot convert a value of type '{typeName}' to a JavaScript free-form value. Free-form values hold null, bool, string, numbers, lists of a reference type (IReadOnlyList<T>) and IReadOnlyDictionary<string, object?>.";

  private static string Unconvertible(JavaScriptValueKind kind) => kind switch
  {
    JavaScriptValueKind.Function or JavaScriptValueKind.Symbol => FunctionOrSymbol,
    JavaScriptValueKind.BigInt => BigIntValue,
    JavaScriptValueKind.ArrayBuffer => BinaryValue,
    _ => "Cannot convert a JavaScript value of an unknown kind to a free-form value.",
  };

  private static string ReceivedName(JavaScriptValueKind kind) => kind switch
  {
    JavaScriptValueKind.Undefined => "undefined",
    JavaScriptValueKind.Null => "null",
    JavaScriptValueKind.Bool => "boolean",
    JavaScriptValueKind.Number => "number",
    JavaScriptValueKind.String => "string",
    JavaScriptValueKind.Object => "object",
    JavaScriptValueKind.Function => "function",
    JavaScriptValueKind.ArrayBuffer => "ArrayBuffer",
    JavaScriptValueKind.Symbol => "symbol",
    JavaScriptValueKind.BigInt => "bigint",
    _ => "value",
  };

  private readonly record struct PathSegment(string? Name, int Index)
  {
    public static PathSegment Named(string name) => new(name, -1);

    public static PathSegment At(int index) => new(null, index);
  }
}
