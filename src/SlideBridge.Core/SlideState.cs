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
        };
        return JsonSerializer.Serialize(o, Json);
    }
}
