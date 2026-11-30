using SlideBridge.Core;
using Xunit;

public class RemoteKeysTests
{
    [Fact]
    public void PageDown_is_next() => Assert.Equal(CommandKind.Next, RemoteKeys.Map(0x22));

    [Fact]
    public void PageUp_is_prev() => Assert.Equal(CommandKind.Prev, RemoteKeys.Map(0x21));

    [Theory]
    [InlineData(0x25)] // Left: never stolen globally, people type with it
    [InlineData(0x27)] // Right
    [InlineData(0x42)] // B
    [InlineData(0x20)] // Space
    public void Other_keys_are_left_alone(int vk) => Assert.Null(RemoteKeys.Map(vk));

    [Fact]
    public void Only_active_while_slideshow_runs_and_enabled()
    {
        var running = new SlideState("a.pptx", 5, 2, true, false, "v", null);
        var stopped = running with { Running = false };
        Assert.True(RemoteKeys.ShouldHandle(0x22, enabled: true, running));
        Assert.False(RemoteKeys.ShouldHandle(0x22, enabled: false, running));
        Assert.False(RemoteKeys.ShouldHandle(0x22, enabled: true, stopped));
        Assert.False(RemoteKeys.ShouldHandle(0x27, enabled: true, running));
    }
}
