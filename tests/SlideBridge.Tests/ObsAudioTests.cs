using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using SlideBridge.Core;
using Xunit;

/// Minimal fake of OBS's built-in WebSocket server (protocol v5) for the audio tests.
sealed class FakeObs : IAsyncDisposable
{
    public const string Password = "obs-pass";
    public readonly Dictionary<string, (double db, bool muted)> Audio = new()
    {
        ["Mic/Aux"] = (-6, false), ["Desktop Audio"] = (0, false), ["Video A"] = (-3, false), ["Video B"] = (-10, false),
    };
    /// Media sources shown in the current program scene. Global audio (Desktop/Mic) is always heard.
    public readonly HashSet<string> Active = new() { "Video A" };
    WebSocket? _client;

    public Task SetActiveAsync(string input, bool active)
    {
        if (active) Active.Add(input); else Active.Remove(input);
        return Send(_client!, new { op = 5, d = new { eventType = "InputActiveStateChanged", eventIntent = 1 << 17, eventData = new { inputName = input, videoActive = active } } });
    }
    readonly WebApplication _app;
    public int Port { get; }

    FakeObs(WebApplication app, int port) { _app = app; Port = port; }

    public static async Task<FakeObs> StartAsync(int port)
    {
        var b = WebApplication.CreateSlimBuilder();
        b.Logging.ClearProviders();
        b.WebHost.UseUrls($"http://127.0.0.1:{port}");
        var app = b.Build();
        var obs = new FakeObs(app, port);
        app.UseWebSockets();
        app.Map("/", async ctx =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            await obs.Serve(ws);
        });
        await app.StartAsync();
        return obs;
    }

    async Task Serve(WebSocket ws)
    {
        const string salt = "c2FsdA==", challenge = "Y2hhbGxlbmdl";
        await Send(ws, new { op = 0, d = new { obsWebSocketVersion = "5.5.0", rpcVersion = 1, authentication = new { challenge, salt } } });
        var identify = await Receive(ws);
        if (identify == null) return;
        string secret = B64(SHA256.HashData(Encoding.UTF8.GetBytes(Password + salt)));
        string expected = B64(SHA256.HashData(Encoding.UTF8.GetBytes(secret + challenge)));
        if (identify["d"]?["authentication"]?.GetValue<string>() != expected)
        {
            await ws.CloseAsync((WebSocketCloseStatus)4009, "Authentication failed.", default);
            return;
        }
        await Send(ws, new { op = 2, d = new { negotiatedRpcVersion = 1 } });
        _client = ws;
        while (ws.State == WebSocketState.Open)
        {
            var msg = await Receive(ws);
            if (msg == null) return;
            if (msg["op"]?.GetValue<int>() != 6) continue;
            var d = msg["d"]!;
            string type = d["requestType"]!.GetValue<string>(), id = d["requestId"]!.GetValue<string>();
            var data = d["requestData"] as JsonObject;
            string? input = data?["inputName"]?.GetValue<string>();
            object? response = null; bool ok = true; object? evt = null;
            switch (type)
            {
                case "GetInputList":
                    response = new { inputs = Audio.Keys.Select(k => new { inputName = k, inputKind = "wasapi" })
                        .Append(new { inputName = "Slide", inputKind = "window_capture" }) };
                    break;
                case "GetInputVolume":
                    if (input != null && Audio.TryGetValue(input, out var a)) response = new { inputVolumeDb = a.db, inputVolumeMul = Math.Pow(10, a.db / 20) };
                    else ok = false;
                    break;
                case "GetSpecialInputs":
                    response = new { desktop1 = "Desktop Audio", desktop2 = (string?)null, mic1 = "Mic/Aux", mic2 = (string?)null, mic3 = (string?)null, mic4 = (string?)null };
                    break;
                case "GetSourceActive":
                    var src = data?["sourceName"]?.GetValue<string>();
                    response = new { videoActive = src != null && Active.Contains(src), videoShowing = src != null && Active.Contains(src) };
                    break;
                case "GetInputMute":
                    if (input != null && Audio.TryGetValue(input, out var m)) response = new { inputMuted = m.muted }; else ok = false;
                    break;
                case "SetInputVolume":
                    var db = data!["inputVolumeDb"]!.GetValue<double>();
                    Audio[input!] = (db, Audio[input!].muted);
                    // Real OBS reports silence as -inf, which its JSON writer emits as null.
                    evt = new { op = 5, d = new { eventType = "InputVolumeChanged", eventIntent = 8, eventData = new { inputName = input, inputVolumeDb = db <= -100 ? (double?)null : db, inputVolumeMul = db <= -100 ? 0 : Math.Pow(10, db / 20) } } };
                    break;
                case "SetInputMute":
                    var mu = data!["inputMuted"]!.GetValue<bool>();
                    Audio[input!] = (Audio[input!].db, mu);
                    evt = new { op = 5, d = new { eventType = "InputMuteStateChanged", eventIntent = 8, eventData = new { inputName = input, inputMuted = mu } } };
                    break;
            }
            await Send(ws, new { op = 7, d = new { requestType = type, requestId = id, requestStatus = new { result = ok, code = ok ? 100 : 600 }, responseData = response } });
            if (evt != null) await Send(ws, evt);
        }
    }

    static string B64(byte[] b) => Convert.ToBase64String(b);
    static Task Send(WebSocket ws, object o) => ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(o), WebSocketMessageType.Text, true, default);
    static async Task<JsonNode?> Receive(WebSocket ws)
    {
        var buf = new byte[65536];
        try
        {
            var r = await ws.ReceiveAsync(buf, default);
            if (r.MessageType == WebSocketMessageType.Close) return null;
            return JsonNode.Parse(Encoding.UTF8.GetString(buf, 0, r.Count));
        }
        catch { return null; }
    }

    public async ValueTask DisposeAsync() { await _app.StopAsync(); await _app.DisposeAsync(); }
}

public class ObsAudioTests
{
    static int _port = 14455;

    static async Task<AudioState> WaitFor(ObsAudio a, Func<AudioState, bool> ok)
    {
        for (int i = 0; i < 100; i++) { if (ok(a.Current)) return a.Current; await Task.Delay(50); }
        return a.Current;
    }

    [Fact]
    public async Task Lists_only_audio_sources_with_volume_and_mute()
    {
        int port = Interlocked.Increment(ref _port);
        await using var obs = await FakeObs.StartAsync(port);
        using var audio = new ObsAudio(() => new ObsSettings(port, FakeObs.Password));
        audio.Start();
        var s = await WaitFor(audio, x => x.Connected);
        Assert.True(s.Connected, s.Error);
        Assert.Equal(new[] { "Mic/Aux", "Desktop Audio", "Video A", "Video B" }, s.Inputs.Select(i => i.Name));
        Assert.Equal(-6, s.Inputs[0].Db, 1);
    }

    [Fact]
    public async Task Volume_and_mute_changes_reach_obs_and_come_back_as_state()
    {
        int port = Interlocked.Increment(ref _port);
        await using var obs = await FakeObs.StartAsync(port);
        using var audio = new ObsAudio(() => new ObsSettings(port, FakeObs.Password));
        audio.Start();
        await WaitFor(audio, x => x.Connected);
        await audio.SetVolumeAsync("Mic/Aux", -20);
        await audio.SetMuteAsync("Desktop Audio", true);
        var s = await WaitFor(audio, x => x.Inputs.Any(i => i.Name == "Desktop Audio" && i.Muted) && x.Inputs.Any(i => i.Name == "Mic/Aux" && Math.Abs(i.Db + 20) < 0.1));
        Assert.Equal(-20, obs.Audio["Mic/Aux"].db, 1);
        Assert.True(s.Inputs.Single(i => i.Name == "Desktop Audio").Muted);
    }

    [Fact]
    public async Task Live_marks_global_audio_and_sources_in_the_program_scene()
    {
        int port = Interlocked.Increment(ref _port);
        await using var obs = await FakeObs.StartAsync(port);
        using var audio = new ObsAudio(() => new ObsSettings(port, FakeObs.Password));
        audio.Start();
        var s = await WaitFor(audio, x => x.Connected && x.Inputs.Count == 4);
        bool Live(AudioState st, string n) => st.Inputs.Single(i => i.Name == n).Live;
        Assert.True(Live(s, "Mic/Aux"));
        Assert.True(Live(s, "Desktop Audio"));
        Assert.True(Live(s, "Video A"));
        Assert.False(Live(s, "Video B"));
        Assert.Contains("\"live\":true", s.ToJson());

        // the operator switches scene in OBS: Video B goes on air, Video A off
        await obs.SetActiveAsync("Video B", true);
        await obs.SetActiveAsync("Video A", false);
        s = await WaitFor(audio, x => Live(x, "Video B") && !Live(x, "Video A"));
        Assert.True(Live(s, "Video B"));
        Assert.False(Live(s, "Video A"));
        Assert.True(Live(s, "Mic/Aux"));
    }

    [Fact]
    public async Task Volume_to_silence_keeps_the_connection()
    {
        int port = Interlocked.Increment(ref _port);
        await using var obs = await FakeObs.StartAsync(port);
        using var audio = new ObsAudio(() => new ObsSettings(port, FakeObs.Password));
        audio.Start();
        await WaitFor(audio, x => x.Connected);
        await audio.SetVolumeAsync("Mic/Aux", -100);
        await Task.Delay(300);
        await audio.SetMuteAsync("Mic/Aux", true);
        var s = await WaitFor(audio, x => x.Inputs.Any(i => i.Name == "Mic/Aux" && i.Muted));
        Assert.True(s.Connected, s.Error);
        Assert.Equal(-100, s.Inputs.Single(i => i.Name == "Mic/Aux").Db, 1);
    }

    [Fact]
    public async Task Wrong_password_is_reported_in_malay()
    {
        int port = Interlocked.Increment(ref _port);
        await using var obs = await FakeObs.StartAsync(port);
        using var audio = new ObsAudio(() => new ObsSettings(port, "salah"));
        audio.Start();
        var s = await WaitFor(audio, x => x.Error?.Contains("salah") == true);
        Assert.False(s.Connected);
        Assert.Contains("Kata laluan OBS salah", s.Error);
    }

    [Fact]
    public async Task Obs_not_running_is_reported()
    {
        int port = Interlocked.Increment(ref _port);
        using var audio = new ObsAudio(() => new ObsSettings(port, "x"));
        audio.Start();
        var s = await WaitFor(audio, x => x.Error != null && x.Error != AudioState.Off.Error);
        Assert.False(s.Connected);
        Assert.Contains("OBS", s.Error);
    }

    [Fact]
    public void Audio_commands_parse()
    {
        Assert.Equal(new AudioCommand("Mic", -10, null), AudioCommand.Parse("{\"cmd\":\"volume\",\"input\":\"Mic\",\"db\":-10}"));
        Assert.Equal(new AudioCommand("Mic", null, true), AudioCommand.Parse("{\"cmd\":\"mute\",\"input\":\"Mic\",\"muted\":true}"));
        Assert.Null(AudioCommand.Parse("{\"cmd\":\"volume\",\"input\":\"Mic\"}"));
        Assert.Null(AudioCommand.Parse("{\"cmd\":\"show\",\"slide\":1}"));
    }
}
