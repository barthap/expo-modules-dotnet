using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ExpoAssetDotnet.Tests;

/// <summary>
/// Accepts one HTTP request on the loopback address, for tests of the module with its own HTTP
/// handler. With a body it answers; without one it holds the request until the client goes away.
/// </summary>
internal sealed class LoopbackHttpServer : IDisposable
{
  private readonly TcpListener listener = new(IPAddress.Loopback, 0);
  private readonly CancellationTokenSource stop = new();
  private readonly TaskCompletionSource requestReceived = new(
      TaskCreationOptions.RunContinuationsAsynchronously
  );

  internal LoopbackHttpServer(string? body)
  {
    listener.Start();
    Url = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/a.png";
    _ = ServeAsync(body);
  }

  internal string Url { get; }

  internal Task RequestReceived => requestReceived.Task;

  public void Dispose()
  {
    stop.Cancel();
    listener.Stop();
    stop.Dispose();
  }

  private async Task ServeAsync(string? body)
  {
    var token = stop.Token;
    using var client = await listener.AcceptTcpClientAsync(token);
    await using var stream = client.GetStream();
    using var reader = new StreamReader(stream, Encoding.ASCII);
    while (await reader.ReadLineAsync(token) is { Length: > 0 })
    {
    }

    requestReceived.TrySetResult();
    if (body is not null)
    {
      var response = $"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\n\r\n{body}";
      await stream.WriteAsync(Encoding.ASCII.GetBytes(response), token);
    }

    try
    {
      await reader.ReadLineAsync(token);
    }
    catch (IOException)
    {
      // A client that cancels can reset the connection instead of closing it.
    }
  }
}
