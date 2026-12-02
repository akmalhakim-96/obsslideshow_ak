namespace SlideBridge.Core;

/// <summary>Owns the current state, applies commands and caches slide images. Thread-safe.</summary>
public sealed class SlideHub
{
    public const int ThumbWidth = 480, ThumbHeight = 270, PreviewWidth = 1280, PreviewHeight = 720;

    readonly IPresentationController _ctl;
    readonly string _cacheDir;
    readonly object _gate = new();
    readonly object _imgGate = new();
    SlideState _current = SlideState.Empty;
    SlideState _lastGood = SlideState.Empty;

    public SlideHub(IPresentationController ctl, string cacheDir)
    {
        _ctl = ctl;
        _cacheDir = cacheDir;
    }

    public SlideState Current { get { lock (_gate) return _current; } }

    /// <summary>Raised (outside the lock) only when the state actually changes.</summary>
    public event Action<SlideState>? StateChanged;

    public void Poll()
    {
        SlideState next;
        try
        {
            next = Clamp(_ctl.ReadState());
            lock (_gate) _lastGood = next;
        }
        catch (Exception ex)
        {
            SlideState good;
            lock (_gate) good = _lastGood;
            next = good with { Running = false, Black = false, Error = ex.Message };
        }
        Publish(next);
    }

    public void Handle(Command c)
    {
        var cur = Current;
        if (c.Kind == CommandKind.Show && (c.Slide < 1 || c.Slide > cur.SlideCount)) return;
        if (c.Kind == CommandKind.Select && (c.Slide < 0 || c.Slide >= cur.Presentations.Length)) return;
        try
        {
            _ctl.Execute(c);
        }
        catch (Exception ex)
        {
            Publish(cur with { Error = ex.Message });
            return;
        }
        Poll();
    }

    /// <summary>Returns the cached PNG for a slide, exporting it on a miss.</summary>
    /// <exception cref="ExportDeferredException">The slide is on air and not cached: exporting it now
    /// would make PowerPoint re-render the slide that is playing (videos stutter).</exception>
    public string GetImagePath(int slide, bool large)
    {
        var cur = Current;
        if (slide < 1 || slide > cur.SlideCount) throw new ArgumentOutOfRangeException(nameof(slide));
        var path = ImagePath(cur, slide, large);
        var dir = Path.GetDirectoryName(path)!;
        lock (_imgGate)
        {
            if (File.Exists(path)) return path;
            if (IsOnAir(cur, slide)) throw new ExportDeferredException();
            Directory.CreateDirectory(dir);
            var tmp = Path.Combine(dir, $"{slide}-{(large ? "l" : "s")}.tmp.png"); // PowerPoint export wants a .png name
            if (large) _ctl.ExportThumb(slide, tmp, PreviewWidth, PreviewHeight);
            else _ctl.ExportThumb(slide, tmp, ThumbWidth, ThumbHeight);
            File.Move(tmp, path, overwrite: true);
            return path;
        }
    }

    public string? Notes(int slide)
    {
        var cur = Current;
        if (slide < 1 || slide > cur.SlideCount) return null;
        try { return _ctl.Notes(slide); } catch { return null; }
    }

    /// <summary>
    /// Exports the next missing thumbnail, but only while no slideshow runs, so that during the show
    /// every thumbnail is already cached and PowerPoint is left alone. Returns true if it exported one.
    /// </summary>
    public bool PrewarmStep()
    {
        var cur = Current;
        if (cur.Running || cur.Error != null || cur.SlideCount < 1) return false;
        if (_prewarmed == cur.ThumbVersion) return false;
        for (int n = 1; n <= cur.SlideCount; n++)
        {
            if (File.Exists(ImagePath(cur, n, large: false))) continue;
            try { GetImagePath(n, large: false); return true; }
            catch { return false; }
        }
        _prewarmed = cur.ThumbVersion;
        return false;
    }

    string? _prewarmed;

    static bool IsOnAir(SlideState s, int slide) =>
        s.Running && slide == s.LiveSlide && (s.LivePresentation == null || s.LivePresentation == s.Presentation);

    string ImagePath(SlideState s, int slide, bool large) =>
        Path.Combine(_cacheDir, Safe(s.ThumbVersion), $"{slide}-{(large ? "l" : "s")}.png");

    public async Task RunAsync(TimeSpan interval, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            Poll();
            PrewarmStep();
            try { await Task.Delay(interval, ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    static SlideState Clamp(SlideState s) =>
        s.LiveSlide > s.SlideCount && (s.LivePresentation == null || s.LivePresentation == s.Presentation)
            ? s with { LiveSlide = s.SlideCount } : s;

    static string Safe(string v)
    {
        if (string.IsNullOrEmpty(v)) return "_";
        var chars = v.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_').ToArray();
        return new string(chars);
    }

    void Publish(SlideState next)
    {
        bool changed;
        lock (_gate)
        {
            changed = next != _current;
            _current = next;
        }
        if (changed) StateChanged?.Invoke(next);
    }
}

/// <summary>The image is not cached and the slide is on air; try again after it leaves the screen.</summary>
public sealed class ExportDeferredException : Exception
{
    public ExportDeferredException() : base("slide is on air; export deferred") { }
}
