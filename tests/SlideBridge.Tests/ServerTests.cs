using System.Net;
using System.Net.WebSockets;
using System.Text;
using Microsoft.AspNetCore.Builder;
using SlideBridge.Core;
using Xunit;

public class ServerTests : IAsyncLifetime
{
    static int _nextPort = 18765;
    readonly int _port = Interlocked.Increment(ref _nextPort);
    readonly string _cache = Path.Combine(Path.GetTempPath(), "sbsrv-" + Guid.NewGuid().ToString("N"));
    SlideHub _hub = null!;
    WebApplication _app = null!;
    readonly HttpClient _http = new();

    string Url(string p) => $"http://127.0.0.1:{_port}{p}";

    public async Task InitializeAsync()
    {
        _hub = new SlideHub(new DemoController(8), _cache);
        _hub.Poll();
        _app = await BridgeServer.StartAsync(_hub, _port);
    }

    public async Task DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        try { Directory.Delete(_cache, true); } catch { }
    }

    [Fact]
    public async Task State_endpoint_returns_json()
    {
        var s = await _http.GetStringAsync(Url("/state"));
        Assert.Contains("\"slideCount\":8", s);
    }

    [Fact]
    public async Task Dock_is_html()
    {
        var r = await _http.GetAsync(Url("/dock"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("text/html", r.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task Thumb_is_png_and_out_of_range_404()
    {
        var r = await _http.GetAsync(Url("/thumb/1"));
        Assert.Equal("image/png", r.Content.Headers.ContentType!.MediaType);
        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync(Url("/thumb/99"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _http.GetAsync(Url("/preview/2"))).StatusCode);
    }

    [Fact]
    public async Task On_air_slide_not_cached_returns_204_instead_of_exporting()
    {
        _hub.Handle(new Command(CommandKind.Show, 2));
        Assert.Equal(HttpStatusCode.NoContent, (await _http.GetAsync(Url("/thumb/2"))).StatusCode);
    }

    [Fact]
    public async Task Notes_returns_text()
    {
        Assert.Equal("Nota demo slide 3", await _http.GetStringAsync(Url("/notes/3")));
    }

    [Fact]
    public async Task WebSocket_sends_state_and_accepts_commands()
    {
        using var ws = new ClientWebSocket();
        await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{_port}/ws"), default);
        var first = await Receive(ws);
        Assert.Contains("\"type\":\"state\"", first);
        await ws.SendAsync(Encoding.UTF8.GetBytes("{\"cmd\":\"show\",\"slide\":4}"), WebSocketMessageType.Text, true, default);
        await ws.SendAsync(Encoding.UTF8.GetBytes("garbage"), WebSocketMessageType.Text, true, default);
        string next;
        do next = await Receive(ws); while (!next.Contains("\"liveSlide\":4"));
        Assert.Contains("\"type\":\"state\"", next);
    }

    [Fact]
    public async Task Second_server_on_same_port_throws_IOException()
    {
        var hub2 = new SlideHub(new DemoController(), _cache);
        await Assert.ThrowsAsync<IOException>(() => BridgeServer.StartAsync(hub2, _port));
    }

    [Fact]
    public async Task WebSocket_from_foreign_website_is_rejected()
    {
        using var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("Origin", "https://evil.example");
        await Assert.ThrowsAsync<WebSocketException>(() => ws.ConnectAsync(new Uri($"ws://127.0.0.1:{_port}/ws"), default));
    }

    [Fact]
    public async Task WebSocket_from_dock_origin_is_accepted()
    {
        using var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("Origin", $"http://127.0.0.1:{_port}");
        await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{_port}/ws"), default);
        Assert.Contains("\"type\":\"state\"", await Receive(ws));
    }

    static async Task<string> Receive(ClientWebSocket ws)
    {
        var buf = new byte[8192];
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var r = await ws.ReceiveAsync(buf, cts.Token);
        return Encoding.UTF8.GetString(buf, 0, r.Count);
    }
}
