using Expo.ModulesCore;

namespace ExampleModule;

[ExpoModule("ExampleModule", Classes = new[] { typeof(ExampleCounter) })]
public sealed partial class ExampleMathModule : Module
{
  public ExampleMathModule(DotnetRuntimeContext context)
      : base(context)
  {
  }

  [OnCreate]
  public void OnCreate()
  {
    Console.WriteLine("ExampleModule created");
  }

  [OnDestroy]
  public void OnDestroy()
  {
    Console.WriteLine("ExampleModule destroyed");
  }

  [JS]
  public double Add(double a, double b)
  {
    return a + b;
  }

  [JS]
  [Constant]
  public bool Ready => true;

  [JS]
  public async Task<string> GetMessageAsync()
  {
    await Task.Yield();
    return "Hello from async C#";
  }

  [JS]
  public ExampleUserSummary DescribeUser(ExampleUser user)
  {
    return new ExampleUserSummary(user.Name, user.Age, $"{user.Name} is {user.Age}");
  }

  [JS]
  public string TransformWithCallback(string value, Func<string, string> callback)
  {
    return callback($"C# sent {value}");
  }

  [JS]
  public Task EmitStatusAsync(string label) => OnStatus($"C# event: {label}");

  [Event]
  public partial Func<string, Task> OnStatus { get; }

  // Writes through the view, so JavaScript sees the change in its own array.
  [JS]
  public void InvertBytes(Uint8Array target) =>
      target.WithBytes(bytes =>
      {
        for (var index = 0; index < bytes.Length; index++)
        {
          bytes[index] = (byte)~bytes[index];
        }
      });

  // Copies one input at a time, so two borrows of JavaScript bytes never overlap. Both arguments
  // can be views of the same bytes.
  [JS]
  public ArrayBuffer JoinBytes(Uint8Array first, Uint8Array second)
  {
    var head = first.ToArray();
    var tail = second.ToArray();
    var joined = ArrayBuffer.Allocate(head.Length + tail.Length);
    joined.WithBytes(bytes =>
    {
      head.CopyTo(bytes);
      tail.CopyTo(bytes[head.Length..]);
    });
    return joined;
  }

  // C# gives Infinity or NaN for a double divided by zero, so the module checks the divisor.
  [JS]
  public double Divide(double dividend, double divisor)
  {
    if (divisor == 0)
    {
      throw new DivisionByZeroException();
    }
    return dividend / divisor;
  }

  [JS]
  public async Task<double> DivideAsync(double dividend, double divisor)
  {
    await Task.Yield();
    return Divide(dividend, divisor);
  }

  [JS]
  public ExampleCounter MakeCounter(double start) => new(start);

  [JS]
  public ExampleCounter EchoCounter(ExampleCounter counter) => counter;
}

public readonly record struct ExampleUser(string Name, int Age);

public readonly record struct ExampleUserSummary(string Name, int Age, string Summary);

// JavaScript reads error.code === 'ERR_DIVISION_BY_ZERO', derived from the class name.
public sealed class DivisionByZeroException() : CodedException("Cannot divide by zero.");
