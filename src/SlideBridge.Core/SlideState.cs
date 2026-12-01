using System.Text.Json;
using System.Text.Json.Serialization;

namespace SlideBridge.Core;

/// <summary>Snapshot of the presentation as the dock sees it. Slide numbers are 1-based; 0 = none.</summary>
public sealed record SlideState(
    string? Presentation,
    int SlideCount,
    int LiveSlide,
    bool Running,
    bool Black,
    string ThumbVersion,
    string? Error)
{
    public static readonly SlideState Empty = new(null, 0, 0, false, false, "", null);

    /// <summary>Names of the open presentation files, in PowerPoint's order.</summary>
    public string[] Presentations { get; init; } = Array.Empty<string>();

    /// <summary>0-based index into <see cref="Presentations"/> of the file shown in the panel; -1 when none.</summary>
    public int Selected { get; init; } = -1;

    /// <summary>File whose slideshow is running (may differ from the selected file); null when none.
    /// <see cref="LiveSlide"/>, <see cref="Running"/> and <see cref="Black"/> describe that show.</summary>
    public string? LivePresentation { get; init; }

    public bool Equals(SlideState? o) =>
        o is not null && Presentation == o.Presentation && SlideCount == o.SlideCount && LiveSlide == o.LiveSlide &&
        Running == o.Running && Black == o.Black && ThumbVersion == o.ThumbVersion && Error == o.Error &&
        Selected == o.Selected && LivePresentation == o.LivePresentation && Presentations.SequenceEqual(o.Presentations);

    public override int GetHashCode() =>
        HashCode.Combine(Presentation, SlideCount, LiveSlide, Running, ThumbVersion, Selected, LivePresentation, Presentations.Length);

    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public string ToJson()
    {
        var o = new
        {
            type = "state",
            presentation = Presentation,
            slideCount = SlideCount,
            liveSlide = LiveSlide,
            running = Running,
            black = Black,
            thumbVersion = ThumbVersion,
            error = Error,
            presentations = Presentations,
            selected = Selected,
            livePresentation = LivePresentation,
        };
        return JsonSerializer.Serialize(o, Json);
    }
}
