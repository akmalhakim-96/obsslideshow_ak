namespace SlideBridge.Core;

/// <summary>In-memory fake PowerPoint with one or more open files, used for tests, the demo host and --selftest.
/// Like PowerPoint, only one slideshow runs at a time; selecting a file only changes what the panel shows.</summary>
public sealed class DemoController : IPresentationController
{
    sealed class File { public required string Name; public int Count; }

    readonly object _gate = new();
    readonly List<File> _files = new();
    string? _selected, _showing;
    int _live, _refresh;
    bool _black;
    string? _error;

    public DemoController(int slideCount = 8) : this(new[] { ("Demo.pptx", slideCount) }) { }

    DemoController((string Name, int Count)[] files)
    {
        foreach (var (n, c) in files) _files.Add(new File { Name = n, Count = c });
        _selected = _files.FirstOrDefault()?.Name;
    }

    public static DemoController WithFiles(params (string Name, int Count)[] files) => new(files);

    public int ExportCount { get; private set; }

    public void SimulateError(string? message) { lock (_gate) _error = message; }

    /// <summary>Changes the slide count of the selected file.</summary>
    public void SetSlideCount(int count)
    {
        lock (_gate)
        {
            var f = Selected();
            if (f == null) return;
            f.Count = count;
            if (_showing == f.Name && _live > count) _live = count;
        }
    }

    /// <summary>Simulates the user closing a file in PowerPoint.</summary>
    public void Close(string name)
    {
        lock (_gate)
        {
            _files.RemoveAll(f => f.Name == name);
            if (_showing == name) { _showing = null; _black = false; }
            if (_selected == name) _selected = _files.FirstOrDefault()?.Name;
        }
    }

    File? Selected() => _files.FirstOrDefault(f => f.Name == _selected) ?? _files.FirstOrDefault();
    File? Showing() => _files.FirstOrDefault(f => f.Name == _showing);

    public SlideState ReadState()
    {
        lock (_gate)
        {
            if (_error != null) throw new InvalidOperationException(_error);
            var sel = Selected();
            var show = Showing();
            bool running = show != null;
            return new SlideState(sel?.Name, sel?.Count ?? 0, running ? _live : 0, running, running && _black,
                sel == null ? "" : $"demo-{_files.IndexOf(sel)}-{sel.Count}-{_refresh}", null)
            {
                Presentations = _files.Select(f => f.Name).ToArray(),
                Selected = sel == null ? -1 : _files.IndexOf(sel),
                LivePresentation = show?.Name,
            };
        }
    }

    public void Execute(Command c)
    {
        lock (_gate)
        {
            if (_error != null) throw new InvalidOperationException(_error);
            var sel = Selected();
            var show = Showing();
            switch (c.Kind)
            {
                case CommandKind.Select:
                    if (c.Slide >= 0 && c.Slide < _files.Count) _selected = _files[c.Slide].Name;
                    break;
                case CommandKind.Show:
                    if (sel == null) break;
                    _showing = sel.Name; // ends any other file's show
                    _live = Math.Clamp(c.Slide, 1, sel.Count); _black = false;
                    break;
                case CommandKind.Next:
                    if (show == null) { if (sel != null) { _showing = sel.Name; _live = 1; } }
                    else if (_live < show.Count) _live++;
                    _black = false; break;
                case CommandKind.Prev:
                    if (show != null && _live > 1) _live--;
                    _black = false; break;
                case CommandKind.Black:
                    if (show != null) _black = !_black; break;
                case CommandKind.Start:
                    if (sel != null && _showing != sel.Name) { _showing = sel.Name; _live = 1; _black = false; }
                    break;
                case CommandKind.Stop:
                    _showing = null; _black = false; break;
                case CommandKind.Refresh:
                    _refresh++; break;
            }
        }
    }

    public void ExportThumb(int slide, string path, int width, int height)
    {
        int offset;
        lock (_gate) { ExportCount++; offset = Math.Max(0, _files.IndexOf(Selected()!)) * 3; }
        System.IO.File.WriteAllBytes(path, DemoPng.Slide(slide + offset, width, height, slide));
    }

    public string? Notes(int slide) => $"Nota demo slide {slide}";
}
