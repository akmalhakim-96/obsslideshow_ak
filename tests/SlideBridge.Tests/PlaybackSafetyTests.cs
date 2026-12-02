using SlideBridge.Core;
using Xunit;

/// Exporting a slide makes PowerPoint render it; doing that to the slide that is playing a video
/// makes the video stutter. These tests pin the rules that keep exports away from live playback.
public class PlaybackSafetyTests : IDisposable
{
    readonly string _cache = Path.Combine(Path.GetTempPath(), "sbplay-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_cache, true); } catch { } }

    (SlideHub hub, DemoController demo) Make(int n = 6)
    {
        var demo = new DemoController(n);
        var hub = new SlideHub(demo, _cache);
        hub.Poll();
        return (hub, demo);
    }

    [Fact]
    public void Live_slide_is_not_exported_while_the_show_runs()
    {
        var (hub, demo) = Make();
        hub.Handle(new Command(CommandKind.Show, 3));
        var before = demo.ExportCount;
        Assert.Throws<ExportDeferredException>(() => hub.GetImagePath(3, large: false));
        Assert.Equal(before, demo.ExportCount);
    }

    [Fact]
    public void Live_slide_already_cached_is_served()
    {
        var (hub, _) = Make();
        var path = hub.GetImagePath(3, false);
        hub.Handle(new Command(CommandKind.Show, 3));
        Assert.Equal(path, hub.GetImagePath(3, false));
    }

    [Fact]
    public void Other_slides_can_still_be_exported_during_the_show()
    {
        var (hub, _) = Make();
        hub.Handle(new Command(CommandKind.Show, 3));
        Assert.True(File.Exists(hub.GetImagePath(4, false)));
    }

    [Fact]
    public void Prewarm_exports_every_thumbnail_one_per_step_when_no_show_runs()
    {
        var (hub, demo) = Make(4);
        int steps = 0;
        while (hub.PrewarmStep()) steps++;
        Assert.Equal(4, steps);
        Assert.Equal(4, demo.ExportCount);
        Assert.False(hub.PrewarmStep());
    }

    [Fact]
    public void Prewarm_pauses_while_the_show_runs()
    {
        var (hub, demo) = Make(4);
        hub.Handle(new Command(CommandKind.Start));
        Assert.False(hub.PrewarmStep());
        Assert.Equal(0, demo.ExportCount);
    }
}
