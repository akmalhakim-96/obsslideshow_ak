using SlideBridge.Core;
using Xunit;

public class CommandTests
{
    [Fact]
    public void Parses_show_with_slide()
    {
        var c = Command.Parse("{\"cmd\":\"show\",\"slide\":5}");
        Assert.Equal(new Command(CommandKind.Show, 5), c);
    }

    [Theory]
    [InlineData("next", CommandKind.Next)]
    [InlineData("prev", CommandKind.Prev)]
    [InlineData("black", CommandKind.Black)]
    [InlineData("start", CommandKind.Start)]
    [InlineData("stop", CommandKind.Stop)]
    [InlineData("refresh", CommandKind.Refresh)]
    public void Parses_simple_commands(string name, CommandKind kind)
    {
        Assert.Equal(new Command(kind), Command.Parse("{\"cmd\":\"" + name + "\"}"));
    }

    [Theory]
    [InlineData("{\"cmd\":\"show\"}")]
    [InlineData("{\"cmd\":\"show\",\"slide\":\"x\"}")]
    [InlineData("nope")]
    [InlineData("{\"cmd\":\"fly\"}")]
    [InlineData("[]")]
    [InlineData("")]
    public void Rejects_bad_input(string json)
    {
        Assert.Null(Command.Parse(json));
    }

    [Fact]
    public void State_serializes_with_type_and_camel_case()
    {
        var json = new SlideState("a.pptx", 12, 3, true, false, "v1", null).ToJson();
        Assert.Contains("\"type\":\"state\"", json);
        Assert.Contains("\"slideCount\":12", json);
        Assert.Contains("\"liveSlide\":3", json);
        Assert.Contains("\"presentation\":\"a.pptx\"", json);
    }
}
