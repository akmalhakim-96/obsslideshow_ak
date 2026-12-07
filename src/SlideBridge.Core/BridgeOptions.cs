namespace SlideBridge.Core;

public sealed class BridgeOptions
{
    public int Port { get; init; } = BridgeServer.DefaultPort;

    /// <summary>Shown on the dock and the phone page so the user can see which version is running.</summary>
    public string Version { get; init; } = BridgeServer.AppVersion;

    /// <summary>Listen on the Wi-Fi as well, for the phone remote. Requests from the network need <see cref="RemoteToken"/>.</summary>
    public bool AllowLan { get; init; }

    public string? RemoteToken { get; init; }

    /// <summary>OBS audio control for the phone remote; null when not available.</summary>
    public IAudioMixer? Audio { get; init; }

    /// <summary>Called when the OBS WebSocket settings are saved on the pair page (this PC only).</summary>
    public Action<ObsSettings>? SaveObsSettings { get; init; }

    /// <summary>Current OBS WebSocket settings (shown on the pair page).</summary>
    public Func<ObsSettings?>? GetObsSettings { get; init; }
}

public sealed record ObsSettings(int Port, string Password);
