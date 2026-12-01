using SlideBridge.Core;
using Xunit;

public class MultiPresentationTests : IDisposable
{
    readonly string _cache = Path.Combine(Path.GetTempPath(), "sbmulti-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_cache, true); } catch { } }

    (SlideHub hub, DemoController demo) Make()
    {
        var demo = DemoController.WithFiles(("A.pptx", 8), ("B.pptx", 5));
        var hub = new SlideHub(demo, _cache);
        hub.Poll();
        return (hub, demo);
    }

    [Fact]
    public void Parses_select_with_index()
    {
        Assert.Equal(new Command(CommandKind.Select, 1), Command.Parse("{\"cmd\":\"select\",\"index\":1}"));
        Assert.Null(Command.Parse("{\"cmd\":\"select\"}"));
    }

    [Fact]
    public void State_lists_open_files_and_selection()
    {
        var (hub, _) = Make();
        Assert.Equal(new[] { "A.pptx", "B.pptx" }, hub.Current.Presentations);
        Assert.Equal(0, hub.Current.Selected);
        Assert.Equal("A.pptx", hub.Current.Presentation);
        Assert.Equal(8, hub.Current.SlideCount);
        var json = hub.Current.ToJson();
        Assert.Contains("\"presentations\":[\"A.pptx\",\"B.pptx\"]", json);
        Assert.Contains("\"selected\":0", json);
    }

    [Fact]
    public void Equal_lists_do_not_raise_state_changed()
    {
        var (hub, _) = Make();
        int raised = 0;
        hub.StateChanged += _ => raised++;
        hub.Poll(); hub.Poll();
        Assert.Equal(0, raised);
    }

    [Fact]
    public void Selecting_another_file_previews_it_while_first_stays_live()
    {
        var (hub, _) = Make();
        hub.Handle(new Command(CommandKind.Show, 3));
        var v = hub.Current.ThumbVersion;
        hub.Handle(new Command(CommandKind.Select, 1));
        Assert.Equal("B.pptx", hub.Current.Presentation);
        Assert.Equal(5, hub.Current.SlideCount);
        Assert.NotEqual(v, hub.Current.ThumbVersion);
        Assert.Equal("A.pptx", hub.Current.LivePresentation);
        Assert.Equal(3, hub.Current.LiveSlide);
    }

    [Fact]
    public void Show_after_select_sends_the_selected_file_live()
    {
        var (hub, _) = Make();
        hub.Handle(new Command(CommandKind.Show, 3));
        hub.Handle(new Command(CommandKind.Select, 1));
        hub.Handle(new Command(CommandKind.Show, 2));
        Assert.Equal("B.pptx", hub.Current.LivePresentation);
        Assert.Equal(2, hub.Current.LiveSlide);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    public void Select_out_of_range_is_ignored(int index)
    {
        var (hub, _) = Make();
        hub.Handle(new Command(CommandKind.Select, index));
        Assert.Equal(0, hub.Current.Selected);
    }

    [Fact]
    public void Closing_selected_file_falls_back_to_an_open_one()
    {
        var (hub, demo) = Make();
        hub.Handle(new Command(CommandKind.Select, 1));
        demo.Close("B.pptx");
        hub.Poll();
        Assert.Equal(new[] { "A.pptx" }, hub.Current.Presentations);
        Assert.Equal("A.pptx", hub.Current.Presentation);
    }

    [Fact]
    public void Refresh_changes_thumb_version()
    {
        var (hub, _) = Make();
        var v = hub.Current.ThumbVersion;
        hub.Handle(new Command(CommandKind.Refresh));
        Assert.NotEqual(v, hub.Current.ThumbVersion);
    }
}
