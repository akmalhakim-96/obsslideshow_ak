using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace SlideBridge.Core;

/// <summary>Local HTTP + WebSocket server for the OBS dock. Binds 127.0.0.1 only.</summary>
public static class BridgeServer
{
    public const int DefaultPort = 8765;

    public static string DockUrl(int port = DefaultPort) => $"http://127.0.0.1:{port}/dock";

    /// <exception cref="IOException">The port is already in use.</exception>
    public static async Task<WebApplication> StartAsync(SlideHub hub, int port = DefaultPort, CancellationToken ct = default)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
        var app = builder.Build();
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(10) });

        var dockHtml = LoadDock();
        app.MapGet("/", () => Results.Redirect("/dock"));
        app.MapGet("/dock", () => Results.Text(dockHtml, "text/html", Encoding.UTF8));
        app.MapGet("/state", () => Results.Text(hub.Current.ToJson(), "application/json", Encoding.UTF8));
        app.MapGet("/thumb/{n:int}", (int n) => Image(hub, n, large: false));
        app.MapGet("/preview/{n:int}", (int n) => Image(hub, n, large: true));
        app.MapGet("/notes/{n:int}", (int n) => Results.Text(hub.Notes(n) ?? "", "text/plain", Encoding.UTF8));
        app.Map("/ws", async ctx =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
            if (!OriginAllowed(ctx.Request.Headers.Origin.ToString(), port)) { ctx.Response.StatusCode = 403; return; }
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            await RunClient(ws, hub, ctx.RequestAborted);
        });

        try
        {
            await app.StartAsync(ct);
        }
        catch (Exception ex) when (ex is not IOException && ex.InnerException is IOException io)
        {
            await app.DisposeAsync();
            throw io;
        }
        catch (IOException)
        {
            await app.DisposeAsync();
            throw;
        }
        return app;
    }

    /// <summary>Only the dock itself (or a non-browser client with no Origin) may control slides,
    /// so a random website open in a browser can't drive the presentation.</summary>
    static bool OriginAllowed(string origin, int port) =>
        string.IsNullOrEmpty(origin) ||
        origin == $"http://127.0.0.1:{port}" || origin == $"http://localhost:{port}";

    static IResult Image(SlideHub hub, int n, bool large)
    {
        try
        {
            var path = hub.GetImagePath(n, large);
            return Results.Bytes(File.ReadAllBytes(path), "image/png");
        }
        catch (ArgumentOutOfRangeException) { return Results.NotFound(); }
        catch (ExportDeferredException) { return Results.StatusCode(204); }
        catch (Exception ex) { return Results.Problem(ex.Message, statusCode: 503); }
    }

    static async Task RunClient(WebSocket ws, SlideHub hub, CancellationToken ct)
    {
        var outbox = Channel.CreateBounded<string>(new BoundedChannelOptions(16) { FullMode = BoundedChannelFullMode.DropOldest });
        void OnChanged(SlideState s) => outbox.Writer.TryWrite(s.ToJson());
        hub.StateChanged += OnChanged;
        outbox.Writer.TryWrite(hub.Current.ToJson());
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var sender = Task.Run(async () =>
        {
            try
            {
                await foreach (var msg in outbox.Reader.ReadAllAsync(cts.Token))
                    await ws.SendAsync(Encoding.UTF8.GetBytes(msg), WebSocketMessageType.Text, true, cts.Token);
            }
            catch (Exception) { /* client gone */ }
        });
        try
        {
            var buf = new byte[4096];
            while (ws.State == WebSocketState.Open && !cts.IsCancellationRequested)
            {
                using var ms = new MemoryStream();
                WebSocketReceiveResult r;
                do
                {
                    r = await ws.ReceiveAsync(buf, cts.Token);
                    if (r.MessageType == WebSocketMessageType.Close) return;
                    ms.Write(buf, 0, r.Count);
                } while (!r.EndOfMessage && ms.Length < 64 * 1024);
                var cmd = Command.Parse(Encoding.UTF8.GetString(ms.ToArray()));
                if (cmd != null) await Task.Run(() => hub.Handle(cmd), cts.Token);
            }
        }
        catch (Exception) { /* disconnect */ }
        finally
        {
            hub.StateChanged -= OnChanged;
            outbox.Writer.TryComplete();
            cts.Cancel();
            await sender;
        }
    }

    static string LoadDock()
    {
        using var s = typeof(BridgeServer).Assembly.GetManifestResourceStream("dock.html")
            ?? throw new InvalidOperationException("dock.html resource missing");
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }
}
