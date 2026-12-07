using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace SlideBridge.Core;

/// <summary>Local HTTP + WebSocket server for the OBS dock and the phone remote.</summary>
public static class BridgeServer
{
    public const int DefaultPort = 8765;

    /// <summary>Version of the running program (from the .exe built by CI), e.g. "1.5.3".</summary>
    public static string AppVersion
    {
        get
        {
            var v = (System.Reflection.Assembly.GetEntryAssembly() ?? typeof(BridgeServer).Assembly).GetName().Version;
            return v == null ? "?" : $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    public static string DockUrl(int port = DefaultPort) => $"http://127.0.0.1:{port}/dock";

    /// <exception cref="IOException">The port is already in use.</exception>
    public static Task<WebApplication> StartAsync(SlideHub hub, int port = DefaultPort, CancellationToken ct = default) =>
        StartAsync(hub, new BridgeOptions { Port = port }, ct);

    /// <exception cref="IOException">The port is already in use.</exception>
    public static async Task<WebApplication> StartAsync(SlideHub hub, BridgeOptions opt, CancellationToken ct = default)
    {
        int port = opt.Port;
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        // 0.0.0.0 also covers 127.0.0.1; the Wi-Fi is only listened on when the phone remote is on.
        builder.WebHost.UseUrls(opt.AllowLan ? $"http://0.0.0.0:{port}" : $"http://127.0.0.1:{port}");
        var app = builder.Build();

        app.Use(async (ctx, next) =>
        {
            if (!RemoteAccess.HostAllowed(ctx.Request.Host.Value)) { ctx.Response.StatusCode = 400; return; }
            var remote = ctx.Connection.RemoteIpAddress;
            bool local = remote != null && System.Net.IPAddress.IsLoopback(remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote);
            string? queryKey = ctx.Request.Query["k"];
            string? key = queryKey ?? ctx.Request.Cookies[RemoteAccess.CookieName];
            if (!RemoteAccess.Allow(remote, key, opt.RemoteToken, opt.AllowLan))
            {
                ctx.Response.StatusCode = 401;
                ctx.Response.ContentType = "text/html; charset=utf-8";
                await ctx.Response.WriteAsync(DenyHtml);
                return;
            }
            if (!local)
            {
                var path = ctx.Request.Path.Value ?? "";
                // Pairing (shows the secret) and OBS settings are for this PC only.
                if (path.StartsWith("/pair") || path.StartsWith("/obs/settings")) { ctx.Response.StatusCode = 403; return; }
                if (queryKey != null)
                    ctx.Response.Cookies.Append(RemoteAccess.CookieName, queryKey, new CookieOptions
                    {
                        HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/", MaxAge = TimeSpan.FromDays(365),
                    });
            }
            await next();
        });
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(10) });

        var version = "v" + opt.Version;
        var dockHtml = LoadResource("dock.html").Replace("{{VERSION}}", version);
        var remoteHtml = LoadResource("remote.html").Replace("{{VERSION}}", version);
        // Pages must never come from a browser cache, or a phone keeps showing an old version.
        IResult Page(HttpContext ctx, string html)
        {
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Text(html, "text/html", Encoding.UTF8);
        }
        app.MapGet("/", () => Results.Redirect("/dock"));
        app.MapGet("/dock", (HttpContext ctx) => Page(ctx, dockHtml));
        app.MapGet("/remote", (HttpContext ctx) => Page(ctx, remoteHtml));
        app.MapGet("/version", () => Results.Text(opt.Version, "text/plain", Encoding.UTF8));
        app.MapGet("/remote.webmanifest", () => Results.Text(Manifest, "application/manifest+json", Encoding.UTF8));
        app.MapGet("/state", () => Results.Text(hub.Current.ToJson(), "application/json", Encoding.UTF8));
        app.MapGet("/thumb/{n:int}", (int n) => Image(hub, n, large: false));
        app.MapGet("/preview/{n:int}", (int n) => Image(hub, n, large: true));
        app.MapGet("/notes/{n:int}", (int n) => Results.Text(hub.Notes(n) ?? "", "text/plain", Encoding.UTF8));
        app.MapGet("/obs/status", () => Results.Text((opt.Audio?.Current ?? AudioState.Off).ToJson(), "application/json", Encoding.UTF8));
        app.MapGet("/pair", (HttpContext ctx) => Results.Text(PairPage.Render(opt, ctx.Request.Query.ContainsKey("saved")), "text/html", Encoding.UTF8));
        app.MapPost("/obs/settings", async (HttpContext ctx) =>
        {
            if (!SameOrigin(ctx)) return Results.StatusCode(403);
            var form = await ctx.Request.ReadFormAsync();
            int obsPort = int.TryParse(form["port"], out var p) && p is > 0 and < 65536 ? p : 4455;
            opt.SaveObsSettings?.Invoke(new ObsSettings(obsPort, form["password"].ToString()));
            return Results.Redirect("/pair?saved=1");
        });
        app.Map("/ws", async ctx =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
            if (!OriginAllowed(ctx, port)) { ctx.Response.StatusCode = 403; return; }
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            await RunClient(ws, hub, opt.Audio, ctx.RequestAborted);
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

    const string DenyHtml = "<!doctype html><meta charset=utf-8><meta name=viewport content='width=device-width'>" +
        "<body style='font-family:sans-serif;background:#272a33;color:#eee;padding:24px'>" +
        "<h2>SlideBridge</h2><p>Akses ditolak. Imbas semula QR code dari PC: klik kanan ikon SlideBridge &rarr; <b>Remote telefon</b>.</p>";

    const string Manifest = """
        {"name":"OBS Slideshow Remote","short_name":"Slides","start_url":"/remote","display":"standalone",
         "background_color":"#272a33","theme_color":"#272a33"}
        """;

    /// <summary>The dock and the phone page (same origin), or a non-browser client with no Origin, may
    /// control slides; a random website open in a browser can't.</summary>
    static bool OriginAllowed(HttpContext ctx, int port)
    {
        string origin = ctx.Request.Headers.Origin.ToString();
        return string.IsNullOrEmpty(origin) || SameOrigin(ctx) ||
               origin == $"http://127.0.0.1:{port}" || origin == $"http://localhost:{port}";
    }

    static bool SameOrigin(HttpContext ctx) =>
        ctx.Request.Headers.Origin.ToString() == $"http://{ctx.Request.Host.Value}";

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

    static async Task RunClient(WebSocket ws, SlideHub hub, IAudioMixer? audio, CancellationToken ct)
    {
        var outbox = Channel.CreateBounded<string>(new BoundedChannelOptions(32) { FullMode = BoundedChannelFullMode.DropOldest });
        void OnChanged(SlideState s) => outbox.Writer.TryWrite(s.ToJson());
        void OnAudio(AudioState a) => outbox.Writer.TryWrite(a.ToJson());
        hub.StateChanged += OnChanged;
        if (audio != null) audio.Changed += OnAudio;
        outbox.Writer.TryWrite(hub.Current.ToJson());
        outbox.Writer.TryWrite((audio?.Current ?? AudioState.Off).ToJson());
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
                var text = Encoding.UTF8.GetString(ms.ToArray());
                var cmd = Command.Parse(text);
                if (cmd != null) { await Task.Run(() => hub.Handle(cmd), cts.Token); continue; }
                var ac = audio == null ? null : AudioCommand.Parse(text);
                if (ac != null)
                {
                    try
                    {
                        if (ac.Db is { } db) await audio!.SetVolumeAsync(ac.Input, db);
                        if (ac.Muted is { } m) await audio!.SetMuteAsync(ac.Input, m);
                    }
                    catch (Exception) { /* reported through audio state */ }
                }
            }
        }
        catch (Exception) { /* disconnect */ }
        finally
        {
            hub.StateChanged -= OnChanged;
            if (audio != null) audio.Changed -= OnAudio;
            outbox.Writer.TryComplete();
            cts.Cancel();
            await sender;
        }
    }

    static string LoadResource(string name)
    {
        using var s = typeof(BridgeServer).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException(name + " resource missing");
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }
}
