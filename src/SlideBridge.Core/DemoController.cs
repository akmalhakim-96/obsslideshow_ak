namespace SlideBridge.Core;

/// <summary>In-memory fake slideshow, used for tests, the demo host and the --selftest of the Windows app.</summary>
public sealed class DemoController : IPresentationController
{
    readonly object _gate = new();
    int _count, _live;
    bool _running, _black;
    string? _error;

    public DemoController(int slideCount = 8) { _count = slideCount; }

    public int ExportCount { get; private set; }

    public void SimulateError(string? message) { lock (_gate) _error = message; }

    public void SetSlideCount(int count)
    {
        lock (_gate)
        {
            _count = count;
            if (_live > count) _live = count;
        }
    }

    public SlideState ReadState()
    {
        lock (_gate)
        {
            if (_error != null) throw new InvalidOperationException(_error);
            return new SlideState("Demo.pptx", _count, _running ? _live : 0, _running, _running && _black, "demo-" + _count, null);
        }
    }

    public void Execute(Command c)
    {
        lock (_gate)
        {
            if (_error != null) throw new InvalidOperationException(_error);
            switch (c.Kind)
            {
                case CommandKind.Show:
                    _live = Math.Clamp(c.Slide, 1, _count); _running = true; _black = false; break;
                case CommandKind.Next:
                    if (!_running) { _running = true; _live = 1; } else if (_live < _count) _live++;
                    _black = false; break;
                case CommandKind.Prev:
                    if (_running && _live > 1) _live--;
                    _black = false; break;
                case CommandKind.Black:
                    if (_running) _black = !_black; break;
                case CommandKind.Start:
                    if (!_running) { _running = true; _live = 1; _black = false; } break;
                case CommandKind.Stop:
                    _running = false; _black = false; break;
                case CommandKind.Refresh:
                    break;
            }
        }
    }

    public void ExportThumb(int slide, string path, int width, int height)
    {
        lock (_gate) ExportCount++;
        File.WriteAllBytes(path, DemoPng.Slide(slide, width, height));
    }

    public string? Notes(int slide) => $"Nota demo slide {slide}";
}
