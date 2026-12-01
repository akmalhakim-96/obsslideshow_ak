using System.Text.Json;

namespace SlideBridge.Core;

public enum CommandKind { Show, Next, Prev, Black, Start, Stop, Refresh, Select }

/// <summary>Slide is the 1-based slide for Show, or the 0-based file index for Select.</summary>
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
                "select" => CommandKind.Select,
                _ => (CommandKind?)null,
            };
            if (kind is null) return null;
            // show carries "slide" (1-based), select carries "index" (0-based into presentations).
            var numberField = kind switch { CommandKind.Show => "slide", CommandKind.Select => "index", _ => null };
            if (numberField == null) return new Command(kind.Value);
            if (!root.TryGetProperty(numberField, out var s) || s.ValueKind != JsonValueKind.Number || !s.TryGetInt32(out var n))
                return null;
            return new Command(kind.Value, n);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
