using System.Text.Json;

namespace SlideBridge.Core;

public enum CommandKind { Show, Next, Prev, Black, Start, Stop, Refresh }

public sealed record Command(CommandKind Kind, int Slide = 0)
{
    /// <summary>Parses {"cmd":"show","slide":5} etc. Returns null for anything invalid.</summary>
    public static Command? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("cmd", out var cmd) || cmd.ValueKind != JsonValueKind.String) return null;
            var kind = cmd.GetString() switch
            {
                "show" => CommandKind.Show,
                "next" => CommandKind.Next,
                "prev" => CommandKind.Prev,
                "black" => CommandKind.Black,
                "start" => CommandKind.Start,
                "stop" => CommandKind.Stop,
                "refresh" => CommandKind.Refresh,
                _ => (CommandKind?)null,
            };
            if (kind is null) return null;
            if (kind != CommandKind.Show) return new Command(kind.Value);
            if (!root.TryGetProperty("slide", out var s) || s.ValueKind != JsonValueKind.Number || !s.TryGetInt32(out var n))
                return null;
            return new Command(CommandKind.Show, n);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
