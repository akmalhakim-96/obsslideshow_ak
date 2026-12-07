using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using SlideBridge.Core;
using Xunit;

public class RemoteAccessTests
{
    const string Token = "s3cret-token";

    [Fact]
    public void Loopback_needs_no_token() => Assert.True(RemoteAccess.Allow(IPAddress.Loopback, null, Token, allowLan: false));

    [Fact]
    public void Lan_needs_lan_enabled_and_the_right_token()
    {
        var phone = IPAddress.Parse("192.168.1.23");
        Assert.False(RemoteAccess.Allow(phone, Token, Token, allowLan: false));
        Assert.False(RemoteAccess.Allow(phone, null, Token, allowLan: true));
        Assert.False(RemoteAccess.Allow(phone, "wrong", Token, allowLan: true));
        Assert.True(RemoteAccess.Allow(phone, Token, Token, allowLan: true));
    }

    [Theory]
    [InlineData("127.0.0.1:8765", true)]
    [InlineData("localhost:8765", true)]
    [InlineData("192.168.1.10:8765", true)]
    [InlineData("evil.example:8765", false)] // DNS rebinding: a website pointing its name at this PC
    public void Host_header_must_be_an_ip_or_localhost(string host, bool ok) => Assert.Equal(ok, RemoteAccess.HostAllowed(host));

    [Fact]
    public void New_tokens_are_long_and_url_safe()
    {
        var t = RemoteAccess.NewToken();
        Assert.True(t.Length >= 20);
        Assert.Matches("^[A-Za-z0-9_-]+$", t);
        Assert.NotEqual(t, RemoteAccess.NewToken());
    }

    [Fact]
    public void Lan_addresses_are_ipv4_and_not_loopback()
    {
        foreach (var ip in RemoteAccess.LanAddresses())
        {
            Assert.Equal(AddressFamily.InterNetwork, ip.AddressFamily);
            Assert.False(IPAddress.IsLoopback(ip));
        }
    }
}

public class RemoteServerTests : IAsyncLifetime
{
    static int _nextPort = 19765;
    readonly int _port = Interlocked.Increment(ref _nextPort);
    readonly string _cache = Path.Combine(Path.GetTempPath(), "sbremote-" + Guid.NewGuid().ToString("N"));
    const string Token = "tok_abcdefghijklmnopqrstu";
    WebApplication _app = null!;
    readonly HttpClient _http = new(new HttpClientHandler { UseCookies = false });

    public async Task InitializeAsync()
    {
        var hub = new SlideHub(new DemoController(6), _cache);
        hub.Poll();
        _app = await BridgeServer.StartAsync(hub, new BridgeOptions { Port = _port, AllowLan = true, RemoteToken = Token, Version = "9.8.7" });
    }

    public async Task DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        try { Directory.Delete(_cache, true); } catch { }
    }

    static IPAddress? Lan() => RemoteAccess.LanAddresses().FirstOrDefault();

    [Fact]
    public async Task Pair_page_on_this_pc_shows_a_qr_with_the_token_link()
    {
        var html = await _http.GetStringAsync($"http://127.0.0.1:{_port}/pair");
        Assert.Contains("data:image/png;base64,", html);
        Assert.Contains("/remote?k=" + Token, html);
    }

    [Fact]
    public async Task Remote_page_served_on_this_pc()
    {
        var r = await _http.GetAsync($"http://127.0.0.1:{_port}/remote");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Theory]
    [InlineData("/remote")]
    [InlineData("/dock")]
    public async Task Pages_show_the_version_and_are_never_cached(string page)
    {
        var r = await _http.GetAsync($"http://127.0.0.1:{_port}{page}");
        Assert.Contains("v9.8.7", await r.Content.ReadAsStringAsync());
        Assert.True(r.Headers.CacheControl?.NoStore, "phone browsers must not keep an old page");
    }

    [Fact]
    public async Task Bad_host_header_is_rejected()
    {
        var req = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{_port}/state");
        req.Headers.Host = "evil.example";
        Assert.Equal(HttpStatusCode.BadRequest, (await _http.SendAsync(req)).StatusCode);
    }

    [Fact]
    public async Task From_the_network_token_is_required_and_pair_is_never_served()
    {
        var ip = Lan();
        if (ip == null) return; // no network interface in this environment
        var b = $"http://{ip}:{_port}";
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.GetAsync(b + "/state")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.GetAsync(b + "/remote?k=wrong")).StatusCode);
        var ok = await _http.GetAsync(b + "/remote?k=" + Token);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var cookie = ok.Headers.GetValues("Set-Cookie").First().Split(';')[0];
        var withCookie = new HttpRequestMessage(HttpMethod.Get, b + "/thumb/1");
        withCookie.Headers.Add("Cookie", cookie);
        Assert.Equal(HttpStatusCode.OK, (await _http.SendAsync(withCookie)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _http.GetAsync(b + "/pair?k=" + Token)).StatusCode);
    }
}
