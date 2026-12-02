using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SlideBridge.Core;

/// <summary>
/// Volume and mute of OBS audio sources through OBS's built-in WebSocket server (protocol v5, OBS 28+).
/// Keeps reconnecting in the background; problems are reported in <see cref="AudioState.Error"/>.
/// </summary>
public sealed class ObsAudio : IAudioMixer, IDisposable
{
    const int EventSubInputs = 1 << 3, EventSubInputActiveStateChanged = 1 << 17;
    const int AuthFailedClose = 4009;

    readonly Func<ObsSettings?> _settings;
    readonly CancellationTokenSource _cts = new();
    readonly ConcurrentDictionary<string, TaskCompletionSource<JsonNode?>> _pending = new();
    readonly object _gate = new();
    readonly SemaphoreSlim _sendLock = new(1, 1);
    List<AudioInput> _inputs = new();
    AudioState _state = AudioState.Off;
    ClientWebSocket? _ws;
    CancellationTokenSource? _session;
    int _nextId;

    public ObsAudio(Func<ObsSettings?> settings) { _settings = settings; }

    public AudioState Current { get { lock (_gate) return _state; } }

    /// <summary>Optional diagnostics sink (the tray app writes it to log.txt).</summary>
    public Action<string>? Log { get; set; }
    public event Action<AudioState>? Changed;

    public void Start() => _ = Task.Run(() => LoopAsync(_cts.Token));

    /// <summary>Drop the connection so new settings are used straight away.</summary>
    public void Reconnect() { try { _session?.Cancel(); } catch { } }

    public Task SetVolumeAsync(string input, double db) =>
        RequestAsync("SetInputVolume", new JsonObject { ["inputName"] = input, ["inputVolumeDb"] = Math.Clamp(db, -100, 26) });

    public Task SetMuteAsync(string input, bool muted) =>
        RequestAsync("SetInputMute", new JsonObject { ["inputName"] = input, ["inputMuted"] = muted });

    async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var s = _settings();
            if (s == null) { Publish(false, AudioState.Off.Error); await Delay(2000, ct); continue; }
            using var session = CancellationTokenSource.CreateLinkedTokenSource(ct);
            _session = session;
            using var ws = new ClientWebSocket();
            ws.Options.AddSubProtocol("obswebsocket.json");
            try
            {
                await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{s.Port}"), session.Token);
                _ws = ws;
                await RunSessionAsync(ws, s, session.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { /* reconnect with new settings */ }
            catch (Exception ex)
            {
                Log?.Invoke($"OBS session ended: {ex.GetType().Name} {ex.Message} (close {ws.CloseStatus})");
                if (ws.CloseStatus == (WebSocketCloseStatus)AuthFailedClose)
                    Publish(false, "Kata laluan OBS salah. Semak di OBS: Tools → WebSocket Server Settings → Show Connect Info.");
                else
                    Publish(false, $"OBS tidak dapat disambung di port {s.Port}. Buka OBS dan hidupkan Tools → WebSocket Server Settings → Enable.");
            }
            finally
            {
                _ws = null;
                foreach (var p in _pending.Values) p.TrySetCanceled();
                _pending.Clear();
            }
            await Delay(3000, ct);
        }
    }

    async Task RunSessionAsync(ClientWebSocket ws, ObsSettings s, CancellationToken ct)
    {
        var hello = await ReceiveAsync(ws, ct) ?? throw new IOException("no hello");
        var identify = new JsonObject { ["rpcVersion"] = 1, ["eventSubscriptions"] = EventSubInputs | EventSubInputActiveStateChanged };
        if (hello["d"]?["authentication"] is JsonObject auth)
        {
            string salt = auth["salt"]!.GetValue<string>(), challenge = auth["challenge"]!.GetValue<string>();
            string secret = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(s.Password + salt)));
            identify["authentication"] = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(secret + challenge)));
        }
        _identified = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await SendAsync(ws, new JsonObject { ["op"] = 1, ["d"] = identify }, ct);

        var reader = Task.Run(() => ReadLoopAsync(ws, ct), ct);
        var identified = await ReceiveIdentifiedAsync(reader);
        if (!identified) { await reader; return; }
        await LoadInputsAsync();
        await reader;
    }

    TaskCompletionSource<bool>? _identified;

    async Task<bool> ReceiveIdentifiedAsync(Task reader)
    {
        var identified = _identified!;
        var done = await Task.WhenAny(identified.Task, reader, Task.Delay(5000));
        if (done == identified.Task) return true;
        if (done == reader) await reader; // surfaces the close (wrong password) as an exception
        throw new IOException("OBS did not identify");
    }

    async Task ReadLoopAsync(ClientWebSocket ws, CancellationToken ct)
    {
        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            var msg = await ReceiveAsync(ws, ct);
            if (msg == null)
            {
                if (ws.CloseStatus == (WebSocketCloseStatus)AuthFailedClose) throw new UnauthorizedAccessException();
                throw new IOException("closed");
            }
            int op = msg["op"]?.GetValue<int>() ?? -1;
            var d = msg["d"];
            switch (op)
            {
                case 2:
                    _identified?.TrySetResult(true);
                    break;
                case 7:
                    var id = d?["requestId"]?.GetValue<string>();
                    if (id != null && _pending.TryRemove(id, out var tcs))
                    {
                        bool ok = d?["requestStatus"]?["result"]?.GetValue<bool>() ?? false;
                        if (ok) tcs.TrySetResult(d?["responseData"]?.DeepClone());
                        else tcs.TrySetException(new InvalidOperationException(d?["requestStatus"]?["comment"]?.ToString() ?? "request failed"));
                    }
                    break;
                case 5:
                    OnEvent(d?["eventType"]?.GetValue<string>(), d?["eventData"]);
                    break;
            }
        }
    }

    /// <summary>OBS reports silence as -inf, which arrives as null.</summary>
    static double Db(JsonNode? n)
    {
        try { var v = n?.GetValue<double>() ?? -100; return double.IsFinite(v) ? Math.Max(-100, v) : -100; }
        catch { return -100; }
    }

    void OnEvent(string? type, JsonNode? data)
    {
        // A malformed event must never drop the connection.
        try { OnEventCore(type, data); } catch { }
    }

    void OnEventCore(string? type, JsonNode? data)
    {
        string? name = data?["inputName"]?.GetValue<string>();
        switch (type)
        {
            case "InputVolumeChanged" when name != null:
                Update(name, i => i with { Db = Db(data?["inputVolumeDb"]) });
                break;
            case "InputMuteStateChanged" when name != null:
                Update(name, i => i with { Muted = data!["inputMuted"]!.GetValue<bool>() });
                break;
            case "InputActiveStateChanged" when name != null:
                bool active = data?["videoActive"]?.GetValue<bool>() ?? false;
                Update(name, i => i with { Live = active || IsGlobal(name) });
                break;
            case "InputCreated" or "InputRemoved" or "InputNameChanged":
                _ = Task.Run(LoadInputsAsync);
                break;
        }
    }

    async Task LoadInputsAsync()
    {
        try
        {
            var list = await RequestAsync("GetInputList", new JsonObject());
            await LoadGlobalAsync();
            var result = new List<AudioInput>();
            foreach (var item in list?["inputs"]?.AsArray() ?? new JsonArray())
            {
                var name = item?["inputName"]?.GetValue<string>();
                if (name == null) continue;
                try
                {
                    // Sources without audio (window capture, images...) answer this request with an error.
                    var vol = await RequestAsync("GetInputVolume", new JsonObject { ["inputName"] = name });
                    var mute = await RequestAsync("GetInputMute", new JsonObject { ["inputName"] = name });
                    bool live = IsGlobal(name);
                    if (!live)
                    {
                        try
                        {
                            var act = await RequestAsync("GetSourceActive", new JsonObject { ["sourceName"] = name });
                            live = act?["videoActive"]?.GetValue<bool>() ?? false;
                        }
                        catch (InvalidOperationException) { }
                    }
                    result.Add(new AudioInput(name, Db(vol?["inputVolumeDb"]), mute?["inputMuted"]?.GetValue<bool>() ?? false, live));
                }
                catch (InvalidOperationException) { }
            }
            lock (_gate) _inputs = result;
            Publish(true, null);
        }
        catch (Exception) { /* connection dropped; the loop reports it */ }
    }

    /// <summary>Desktop Audio / Mic set in OBS Settings → Audio play in every scene.</summary>
    HashSet<string> _global = new();

    bool IsGlobal(string name) { lock (_gate) return _global.Contains(name); }

    async Task LoadGlobalAsync()
    {
        try
        {
            var sp = await RequestAsync("GetSpecialInputs", new JsonObject());
            var set = new HashSet<string>();
            if (sp is JsonObject o)
                foreach (var kv in o)
                    if (kv.Value is JsonValue v && v.TryGetValue<string>(out var n) && !string.IsNullOrEmpty(n)) set.Add(n);
            lock (_gate) _global = set;
        }
        catch (InvalidOperationException) { }
    }

    async Task<JsonNode?> RequestAsync(string type, JsonObject data)
    {
        var ws = _ws ?? throw new InvalidOperationException("OBS belum disambungkan");
        string id = Interlocked.Increment(ref _nextId).ToString();
        var tcs = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        await SendAsync(ws, new JsonObject
        {
            ["op"] = 6,
            ["d"] = new JsonObject { ["requestType"] = type, ["requestId"] = id, ["requestData"] = data },
        }, _cts.Token);
        var done = await Task.WhenAny(tcs.Task, Task.Delay(5000));
        if (done != tcs.Task) { _pending.TryRemove(id, out _); throw new TimeoutException(type); }
        return await tcs.Task;
    }

    async Task SendAsync(ClientWebSocket ws, JsonObject msg, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(msg.ToJsonString());
        await _sendLock.WaitAsync(ct);
        try { await ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct); }
        finally { _sendLock.Release(); }
    }

    static async Task<JsonNode?> ReceiveAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var buf = new byte[16384];
        using var ms = new MemoryStream();
        WebSocketReceiveResult r;
        do
        {
            r = await ws.ReceiveAsync(buf, ct);
            if (r.MessageType == WebSocketMessageType.Close) return null;
            ms.Write(buf, 0, r.Count);
        } while (!r.EndOfMessage);
        return JsonNode.Parse(ms.ToArray());
    }

    void Update(string name, Func<AudioInput, AudioInput> change)
    {
        lock (_gate) _inputs = _inputs.Select(i => i.Name == name ? change(i) : i).ToList();
        Publish(true, null);
    }

    void Publish(bool connected, string? error)
    {
        AudioState next;
        bool changed;
        lock (_gate)
        {
            next = new AudioState(connected, error, connected ? _inputs.ToArray() : Array.Empty<AudioInput>());
            changed = !next.Equals(_state);
            _state = next;
        }
        if (changed)
        {
            Log?.Invoke(connected ? $"OBS connected, {next.Inputs.Count} audio sources" : "OBS: " + error);
            Changed?.Invoke(next);
        }
    }

    static async Task Delay(int ms, CancellationToken ct)
    {
        try { await Task.Delay(ms, ct); } catch (OperationCanceledException) { }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _ws?.Abort();
    }
}
