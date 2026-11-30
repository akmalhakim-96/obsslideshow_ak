namespace SlideBridge.Core;

/// <summary>
/// Keys sent by USB presenter clickers. Most clickers send Page Down / Page Up for next / previous.
/// These are captured system-wide only while the slideshow runs, so normal typing elsewhere is untouched.
/// </summary>
public static class RemoteKeys
{
    public const int VK_PRIOR = 0x21; // Page Up
    public const int VK_NEXT = 0x22;  // Page Down

    public static CommandKind? Map(int virtualKey) => virtualKey switch
    {
        VK_NEXT => CommandKind.Next,
        VK_PRIOR => CommandKind.Prev,
        _ => null,
    };

    public static bool ShouldHandle(int virtualKey, bool enabled, SlideState state) =>
        enabled && state.Running && Map(virtualKey) != null;
}
