using System.Net;
using System.Net.Sockets;

/// <summary>Serveur HTTP local dont chaque réponse est écrite par le test.</summary>
internal sealed class ScriptedServer : IAsyncDisposable
{
    private readonly HttpListener _listener;
    private readonly Task _loop;
    public string Origin { get; }
    public Func<HttpListenerContext, Task> Reply { get; set; }
    public int Requests;

    public ScriptedServer(Func<HttpListenerContext, Task> reply)
    {
        Reply = reply;
        for (var attempt = 0; ; attempt++)
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            Origin = $"http://localhost:{((IPEndPoint)probe.LocalEndpoint).Port}";
            probe.Stop();
            _listener = new HttpListener();
            _listener.Prefixes.Add(Origin + "/");
            try { _listener.Start(); break; }
            catch (HttpListenerException) when (attempt < 15) { _listener.Close(); }
        }
        _loop = Task.Run(async () =>
        {
            while (true)
            {
                HttpListenerContext context;
                try { context = await _listener.GetContextAsync(); } catch (Exception) { return; }
                Interlocked.Increment(ref Requests);
                _ = Task.Run(async () =>
                {
                    try { await Reply(context); context.Response.Close(); }
                    catch (Exception) { try { context.Response.Abort(); } catch (Exception) { } }
                });
            }
        });
    }

    /// <summary>Répond comme un vrai serveur de fichiers ; <paramref name="cutAfter"/> coupe la connexion après ce nombre d'octets.</summary>
    public static async Task SendFile(HttpListenerContext context, byte[] data, long cutAfter = long.MaxValue, string etag = "\"v1\"", int paceMs = 0)
    {
        var (response, range, ifRange) = (context.Response, context.Request.Headers["Range"], context.Request.Headers["If-Range"]);
        long from = 0, to = data.Length - 1;
        if (range is not null && (ifRange is null || ifRange == etag))
        {
            var spec = range["bytes=".Length..].Split('-');
            from = long.Parse(spec[0]);
            if (spec[1].Length > 0) to = Math.Min(to, long.Parse(spec[1]));
            response.StatusCode = 206;
            response.Headers["Content-Range"] = $"bytes {from}-{to}/{data.Length}";
        }
        response.Headers["ETag"] = etag;
        response.ContentType = "application/octet-stream";
        response.ContentLength64 = to - from + 1;
        for (var offset = from; offset <= to; offset += 64 << 10)
        {
            if (offset - from >= cutAfter) { await response.OutputStream.FlushAsync(); await Task.Delay(20); response.Abort(); return; }
            await response.OutputStream.WriteAsync(data.AsMemory((int)offset, (int)Math.Min(64 << 10, to - offset + 1)));
            if (paceMs > 0) await Task.Delay(paceMs);
        }
    }

    public static async Task SendText(HttpListenerContext context, string text, string mime = "text/html", int status = 200)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = mime;
        await context.Response.OutputStream.WriteAsync(System.Text.Encoding.UTF8.GetBytes(text));
    }

    public async ValueTask DisposeAsync() { _listener.Stop(); _listener.Close(); await _loop; }
}
