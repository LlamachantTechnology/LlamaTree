using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace LlamaTree.Tests;

/// <summary>Only numeric loopback. The second listener makes a forbidden request observable
/// without contacting another machine, including when following a redirect.</summary>
internal sealed class BrowserFixturePages : IAsyncDisposable
{
    private readonly CancellationTokenSource stop = new();
    private readonly ConcurrentBag<Task> clients = [];
    private readonly TcpListener main = new(IPAddress.Loopback, 0), second = new(IPAddress.Loopback, 0);
    private readonly Task listeners;
    private int renders, otherHits;

    public Uri Origin { get; }
    public Uri Other { get; }
    public int OtherHits => Volatile.Read(ref otherHits);

    public BrowserFixturePages()
    {
        main.Start();
        second.Start();
        Origin = new($"http://{main.LocalEndpoint}/");
        Other = new($"http://{second.LocalEndpoint}/");
        listeners = Task.WhenAll(Listen(main), Listen(second));
    }

    private async Task Listen(TcpListener server)
    {
        try
        {
            while (!stop.IsCancellationRequested) clients.Add(Answer(await server.AcceptTcpClientAsync(stop.Token), server == second));
        }
        catch (Exception e) when (stop.IsCancellationRequested && e is OperationCanceledException or SocketException or ObjectDisposedException) { }
    }

    private async Task Answer(TcpClient client, bool other)
    {
        using var owned = client;
        try
        {
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            var request = await reader.ReadLineAsync(stop.Token);
            if (request == null) return;
            while (await reader.ReadLineAsync(stop.Token) is { Length: > 0 }) { }
            var path = request.Split(' ')[1];
            if (other) Interlocked.Increment(ref otherHits);
            var status = "200 OK";
            var headers = "Cache-Control: no-store";
            string html;
            if (other) html = "<p>unexpected</p>";
            else switch (path)
            {
                case "/stale":
                    headers = "Cache-Control: public, max-age=86400, immutable";
                    html = Interlocked.Increment(ref renders) == 1 ? "<p>first render</p>" : "<p>fresh render</p>";
                    break;
                case "/storage":
                    html = """
                        <p role="status"></p><script>
                        document.querySelector('p').textContent = localStorage.getItem('mark') || document.cookie ? 'used' : 'fresh';
                        localStorage.setItem('mark','1'); document.cookie = 'mark=1';
                        </script>
                        """;
                    break;
                case "/detached": html = "<button onpointerdown='this.remove()'>Book</button>"; break;
                case "/duplicate": html = "<label>Name<input></label><label>Name<input></label>"; break;
                case "/banner":
                    html = """
                        <button onclick="document.querySelector('p').textContent='Success'">Book</button>
                        <p role="status"></p><ul><li>one</li><li>duplicate</li></ul>
                        <input type="password" value="PRIVATE-FIXTURE"><span data-private>PRIVATE-FIXTURE</span>
                        """;
                    break;
                case "/blocked": html = $"<img src='{Other}'><p>ready</p>"; break;
                case "/redirect": status = "302 Found"; headers += $"\r\nLocation: {Other}"; html = ""; break;
                case "/popup": html = "<button onclick=\"window.open('/storage')\">Open</button>"; break;
                case "/websocket": html = $"<script>new WebSocket('ws://{Other.Authority}/socket')</script><p>ready</p>"; break;
                case "/ordinary": html = "<a href='#here' onclick=\"this.textContent='ready'\">Save</a>"; break;
                case "/download": html = "<a href='/storage' download='fixture.txt'>Save</a>"; break;
                default: status = "404 Not Found"; html = ""; break;
            }
            var bytes = Encoding.UTF8.GetBytes("<!doctype html><meta charset=utf-8><body>" + html);
            var head = $"HTTP/1.1 {status}\r\nConnection: close\r\nContent-Type: text/html; charset=utf-8\r\n{headers}\r\nContent-Length: {bytes.Length}\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head), stop.Token);
            await stream.WriteAsync(bytes, stop.Token);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (IOException) { } // Chromium may abandon a speculative connection.
    }

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync();
        // Let both cancellable accept loops finish before Stop makes another accept invalid.
        try { await listeners; }
        finally { main.Stop(); second.Stop(); }
        await Task.WhenAll(clients);
        stop.Dispose();
    }
}
