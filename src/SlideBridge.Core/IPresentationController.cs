namespace SlideBridge.Core;

/// <summary>Something that can run a slideshow: PowerPoint on Windows, or the demo controller.</summary>
public interface IPresentationController
{
    SlideState ReadState();
    void Execute(Command c);
    void ExportThumb(int slide, string path, int width, int height);
    string? Notes(int slide);
}
