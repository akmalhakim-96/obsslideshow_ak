using System.Text.Json;

namespace SlideBridge.Core;

/// <param name="Live">Heard in the program output now: global audio (Desktop/Mic) or a source in the program scene.</param>
public sealed record AudioInput(string Name, double Db, bool Muted, bool Live = false);

/// <summary>OBS audio sources as the phone remote shows them.</summary>
public sealed record AudioState(bool Connected, string? Error, IReadOnlyList<AudioInput> Inputs)
{
    public static readonly AudioState Off = new(false, "OBS belum disambungkan", Array.Empty<AudioInput>());

    public string ToJson() => JsonSerializer.Serialize(new
    {
        type = "audio",
        connected = Connected,
        error = Error,
        inputs = Inputs.Select(i => new { name = i.Name, db = Math.Round(i.Db, 1), muted = i.Muted, live = i.Live }),
    });

    public bool Equals(AudioState? o) =>
        o is not null && Connected == o.Connected && Error == o.Error && Inputs.SequenceEqual(o.Inputs);

    public override int GetHashCode() => HashCode.Combine(Connected, Error, Inputs.Count);
}

public interface IAudioMixer
{
    AudioState Current { get; }
    event Action<AudioState>? Changed;
    Task SetVolumeAsync(string input, double db);
    Task SetMuteAsync(string input, bool muted);
}

/// <summary>{"cmd":"volume","input":"Mic","db":-10} or {"cmd":"mute","input":"Mic","muted":true}</summary>
public sealed record AudioCommand(string Input, double? Db, bool? Muted)
{
    public static AudioCommand? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("cmd", out var c) || c.ValueKind != JsonValueKind.String) return null;
            if (!r.TryGetProperty("input", out var i) || i.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(i.GetString())) return null;
            var input = i.GetString()!;
            switch (c.GetString())
            {
                case "volume":
                    if (!r.TryGetProperty("db", out var d) || d.ValueKind != JsonValueKind.Number) return null;
                    return new AudioCommand(input, Math.Clamp(d.GetDouble(), -100, 26), null);
                case "mute":
                    if (!r.TryGetProperty("muted", out var m) || m.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return null;
                    return new AudioCommand(input, null, m.GetBoolean());
                default:
                    return null;
            }
        }
        catch (JsonException) { return null; }
    }
}
