using SlideBridge.Core;
using Xunit;

public class SlideHubTests : IDisposable
{
    readonly string _cache = Path.Combine(Path.GetTempPath(), "sbtest-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_cache, true); } catch { } }

    (SlideHub hub, DemoController demo) Make(int n = 8)
    {
        var demo = new DemoController(n);
        var hub = new SlideHub(demo, _cache);
        hub.Poll();
        return (hub, demo);
    }

    [Fact]
    public void Show_moves_live_and_raises_event_once()
    {
        var (hub, _) = Make();
        int raised = 0;
        hub.StateChanged += _ => raised++;
        hub.Handle(new Command(CommandKind.Show, 5));
        Assert.Equal(5, hub.Current.LiveSlide);
        Assert.True(hub.Current.Running);
        Assert.Equal(1, raised);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(99)]
    public void Show_out_of_range_is_ignored(int slide)
    {
        var (hub, _) = Make();
        hub.Handle(new Command(CommandKind.Show, 3));
        hub.Handle(new Command(CommandKind.Show, slide));
        Assert.Equal(3, hub.Current.LiveSlide);
        Assert.Null(hub.Current.Error);
    }

    [Fact]
    public void Next_at_last_slide_stays()
    {
        var (hub, _) = Make(4);
        hub.Handle(new Command(CommandKind.Show, 4));
        hub.Handle(new Command(CommandKind.Next));
        Assert.Equal(4, hub.Current.LiveSlide);
    }

    [Fact]
    public void Black_toggles()
    {
        var (hub, _) = Make();
        hub.Handle(new Command(CommandKind.Start));
        hub.Handle(new Command(CommandKind.Black));
        Assert.True(hub.Current.Black);
        hub.Handle(new Command(CommandKind.Black));
        Assert.False(hub.Current.Black);
    }

    [Fact]
    public void Controller_error_becomes_state_error_not_exception()
    {
        var (hub, demo) = Make();
        hub.Handle(new Command(CommandKind.Show, 2));
        demo.SimulateError("PowerPoint sibuk");
        hub.Poll();
        hub.Handle(new Command(CommandKind.Next));
        Assert.Equal("PowerPoint sibuk", hub.Current.Error);
        Assert.False(hub.Current.Running);
        Assert.Equal(8, hub.Current.SlideCount);
        demo.SimulateError(null);
        hub.Poll();
        Assert.Null(hub.Current.Error);
    }

    [Fact]
    public void Slide_count_change_changes_thumb_version()
    {
        var (hub, demo) = Make();
        var v = hub.Current.ThumbVersion;
        demo.SetSlideCount(3);
        hub.Poll();
        Assert.NotEqual(v, hub.Current.ThumbVersion);
        Assert.Equal(3, hub.Current.SlideCount);
    }

    [Fact]
    public void Live_clamped_when_slides_removed()
    {
        var (hub, demo) = Make();
        hub.Handle(new Command(CommandKind.Show, 7));
        demo.SetSlideCount(3);
        hub.Poll();
        Assert.True(hub.Current.LiveSlide <= 3);
    }

    [Fact]
    public void Image_is_cached_png()
    {
        var (hub, demo) = Make();
        var p1 = hub.GetImagePath(2, large: false);
        var bytes = File.ReadAllBytes(p1);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, bytes[..4]);
        var exports = demo.ExportCount;
        var p2 = hub.GetImagePath(2, large: false);
        Assert.Equal(p1, p2);
        Assert.Equal(exports, demo.ExportCount);
        Assert.NotEqual(p1, hub.GetImagePath(2, large: true));
    }

    [Fact]
    public void Image_out_of_range_throws()
    {
        var (hub, _) = Make();
        Assert.Throws<ArgumentOutOfRangeException>(() => hub.GetImagePath(9, false));
        Assert.Throws<ArgumentOutOfRangeException>(() => hub.GetImagePath(0, false));
    }

    [Fact]
    public async Task RunAsync_polls_until_cancelled()
    {
        var (hub, demo) = Make();
        using var cts = new CancellationTokenSource();
        var t = hub.RunAsync(TimeSpan.FromMilliseconds(20), cts.Token);
        demo.SetSlideCount(5);
        await Task.Delay(200);
        Assert.Equal(5, hub.Current.SlideCount);
        cts.Cancel();
        await t;
    }
}
