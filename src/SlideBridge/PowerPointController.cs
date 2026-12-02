using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using SlideBridge.Core;

namespace SlideBridge;

/// <summary>Drives the desktop PowerPoint that is already open, via COM late binding. Never launches PowerPoint.</summary>
public sealed class PowerPointController : IPresentationController, IDisposable
{
    const int ppShowTypeSpeaker = 1, ppShowTypeWindow = 2;
    const int ppSlideShowRunning = 1, ppSlideShowBlackScreen = 3;
    const int RPC_E_CALL_REJECTED = unchecked((int)0x80010001);
    const int RPC_E_SERVERCALL_RETRYLATER = unchecked((int)0x8001010A);
    const int MK_E_UNAVAILABLE = unchecked((int)0x800401E3);
    public const string NoPresentation = "Tiada presentation dibuka dalam PowerPoint";
    public const string NotRunning = "PowerPoint belum dibuka. Buka fail .pptx dalam PowerPoint.";
    public const string CannotAttach = "PowerPoint terbuka tetapi SlideBridge tidak dapat sambung. Pastikan PowerPoint dan SlideBridge TIDAK dibuka sebagai Administrator, kemudian tutup dan buka semula PowerPoint.";

    public const string MaybeElevated = "SlideBridge tidak dapat sambung ke PowerPoint. Biasanya kerana PowerPoint (atau SlideBridge) dibuka dengan \"Run as administrator\", atau ada tetingkap dialog terbuka dalam PowerPoint. Tutup PowerPoint, buka semula seperti biasa (bukan admin), kemudian tekan Refresh.";
    public const string Hung = "PowerPoint tidak menjawab. Tutup sebarang tetingkap dialog dalam PowerPoint; SlideBridge akan cuba semula sendiri.";

    StaDispatcher _sta = new();
    dynamic? _app;
    int _refresh;

    /// <summary>
    /// Runs a COM call on the STA thread. If PowerPoint never answers, that thread stays stuck inside
    /// the call, so it is abandoned and a fresh one takes over: one hung call must not block forever.
    /// </summary>
    T Run<T>(Func<T> fn, int timeoutMs)
    {
        var sta = _sta;
        try { return sta.Invoke(fn, timeoutMs); }
        catch (TimeoutException)
        {
            if (ReferenceEquals(_sta, sta))
            {
                Log.Write("PowerPoint call timed out; starting a new COM thread");
                _sta = new StaDispatcher();
                _app = null;
                _files = null;
                sta.Dispose();
            }
            throw new InvalidOperationException(Hung);
        }
    }

    public SlideState ReadState() => Run(() =>
    {
        try { return Retry(ReadStateCore); }
        catch { _files = null; throw; } // a file closed since the list was cached: re-read next poll
    }, 10000);

    public void Execute(Command c)
    {
        // Refresh also means "try to connect to PowerPoint again now".
        if (c.Kind == CommandKind.Refresh) { _nextAttach = DateTime.MinValue; _files = null; }
        Run(() => Retry(() => { ExecuteCore(c); return 0; }), 15000);
    }

    public void ExportThumb(int slide, string path, int width, int height) =>
        Run(() => Retry(() =>
        {
            var pres = Presentation() ?? throw new InvalidOperationException(NoPresentation);
            pres.Slides.Item(slide).Export(path, "PNG", width, height);
            return 0;
        }), 30000);

    public string? Notes(int slide) => Run(() =>
    {
        try
        {
            var pres = Presentation();
            if (pres == null) return null;
            string text = pres.Slides.Item(slide).NotesPage.Shapes.Placeholders.Item(2).TextFrame.TextRange.Text;
            return text;
        }
        catch { return null; }
    }, 10000);

    SlideState ReadStateCore()
    {
        var app = App();
        if (app == null)
            return new SlideState(null, 0, 0, false, false, "",
                !PowerPointProcessRunning() ? NotRunning : _attachTimedOut ? MaybeElevated : CannotAttach);
        var files = CachedFiles();
        var pres = Presentation(files);
        if (pres == null) return new SlideState(null, 0, 0, false, false, "", NoPresentation);

        string fullName = pres.FullName;
        string name = pres.Name;
        int count = pres.Slides.Count;

        // The running show may belong to another open file than the one selected in the panel.
        var (running, live, black, liveName) = (false, 0, false, (string?)null);
        var win = RunningShow();
        if (win != null)
        {
            running = true;
            var view = win.View;
            try { live = view.CurrentShowPosition; } catch { live = 0; }
            int state = view.State;
            black = state == ppSlideShowBlackScreen;
            try
            {
                string n = win.Presentation.Name;
                liveName = n;
                int liveCount = win.Presentation.Slides.Count;
                live = Math.Min(live, liveCount);
            }
            catch { }
        }
        string stamp = "";
        try { if (File.Exists(fullName)) stamp = File.GetLastWriteTimeUtc(fullName).Ticks.ToString(); } catch { }
        var version = Hash($"{fullName}|{count}|{stamp}|{_refresh}");
        return new SlideState(name, count, live, running, black, version, null)
        {
            Presentations = files.Select(f => f.Name).ToArray(),
            Selected = files.FindIndex(f => f.FullName == fullName),
            LivePresentation = liveName,
        };
    }

    void ExecuteCore(Command c)
    {
        var files = OpenFiles();
        _filesAt = DateTime.MinValue; // re-read the file list on the next poll
        var pres = Presentation(files) ?? throw new InvalidOperationException(NoPresentation);
        var running = RunningShow();
        switch (c.Kind)
        {
            case CommandKind.Select:
                if (c.Slide >= 0 && c.Slide < files.Count) _selectedFullName = files[c.Slide].FullName;
                break;
            case CommandKind.Refresh:
                _refresh++;
                break;
            case CommandKind.Start:
                if (ShowWindow(pres) == null) Focus(StartShowExclusive(pres));
                break;
            case CommandKind.Show:
            {
                // SHOW always sends the file selected in the panel live (ending another file's show).
                var win = ShowWindow(pres) ?? StartShowExclusive(pres);
                Unblack(win);
                Focus(win);
                win.View.GotoSlide(c.Slide);
                break;
            }
            // NEXT / PREV / BLACK / STOP act on whatever is live (the clicker drives the live show).
            case CommandKind.Next:
                if (running == null) Focus(StartShowExclusive(pres));
                else { Unblack(running); Focus(running); running.View.Next(); }
                break;
            case CommandKind.Prev:
                if (running != null) { Unblack(running); Focus(running); running.View.Previous(); }
                break;
            case CommandKind.Black:
                if (running != null)
                {
                    int state = running.View.State;
                    running.View.State = state == ppSlideShowBlackScreen ? ppSlideShowRunning : ppSlideShowBlackScreen;
                }
                break;
            case CommandKind.Stop:
                running?.View.Exit();
                break;
        }
    }

    /// <summary>Ends shows of other files first so only one slideshow window exists. OBS Window Capture
    /// then finds the new show window even though its title (file name) changed.</summary>
    dynamic StartShowExclusive(dynamic pres)
    {
        var app = App();
        string full = pres.FullName;
        if (app != null)
        {
            for (int i = app.SlideShowWindows.Count; i >= 1; i--)
            {
                var w = app.SlideShowWindows.Item(i);
                string wf = w.Presentation.FullName;
                if (wf != full) { try { w.View.Exit(); } catch { } }
            }
        }
        return StartShow(pres);
    }

    /// <summary>Moving to another slide always leaves black screen, like the demo controller.</summary>
    static void Unblack(dynamic win)
    {
        int state = win.View.State;
        if (state == ppSlideShowBlackScreen) win.View.State = ppSlideShowRunning;
    }

    /// <summary>
    /// true (default): normal full-screen show (no frame, no navigation bar), shrunk to a borderless
    /// window holding only the slide, so OBS Window Capture sees the slide and nothing else.
    /// false: PowerPoint's own "browsed by an individual" window (has a frame and a bottom bar).
    /// </summary>
    public bool Borderless { get; set; } = true;

    /// <summary>
    /// Make the slideshow window the active window before moving to a slide. PowerPoint plays videos
    /// smoothly only when its show window is active (navigating inside the show worked; NEXT from the
    /// OBS panel, with OBS active, made videos stutter). Keyboard focus moves to the show; panel buttons
    /// and the clicker keep working.
    /// </summary>
    public bool FocusShow { get; set; } = true;

    /// <summary>Put the slide-only window on a second monitor instead of the main one. Off by default:
    /// the second screen is often the audience screen (OBS projector), where the window must not appear.</summary>
    public bool OnSecondMonitor { get; set; }

    /// <summary>Top-left pixel for the slide-only window.</summary>
    (int X, int Y) ShowOrigin()
    {
        try
        {
            var other = OnSecondMonitor ? System.Windows.Forms.Screen.AllScreens.FirstOrDefault(sc => !sc.Primary) : null;
            var b = (other ?? System.Windows.Forms.Screen.PrimaryScreen)!.Bounds;
            return (b.Left, b.Top);
        }
        catch { return (0, 0); }
    }

    void Focus(dynamic win)
    {
        if (!FocusShow) return;
        try
        {
            IntPtr hwnd = new IntPtr((int)win.HWND);
            IntPtr fg = GetForegroundWindow();
            if (hwnd == IntPtr.Zero || fg == hwnd) return;
            // Windows only lets the foreground thread hand over focus: attach to it for the switch.
            uint fgThread = GetWindowThreadProcessId(fg, IntPtr.Zero), me = GetCurrentThreadId();
            bool attached = fgThread != 0 && fgThread != me && AttachThreadInput(me, fgThread, true);
            try { SetForegroundWindow(hwnd); }
            finally { if (attached) AttachThreadInput(me, fgThread, false); }
        }
        catch (Exception ex) { Log.Write("focus show failed: " + ex.Message); }
    }

    /// <summary>Slide-only window width in screen pixels; height follows the slide's aspect ratio.</summary>
    const int ShowWidthPx = 1280;

    /// <summary>Starts the slideshow without covering the operator's screen, then gives focus back (OBS).</summary>
    dynamic StartShow(dynamic pres)
    {
        var prevFocus = GetForegroundWindow();
        var settings = pres.SlideShowSettings;
        int oldType = settings.ShowType;
        int? oldScroll = null, oldPresenter = null;
        try { oldScroll = settings.ShowScrollbar; } catch { }
        try { oldPresenter = settings.ShowPresenterView; } catch { }

        settings.ShowType = Borderless ? ppShowTypeSpeaker : ppShowTypeWindow;
        try { settings.ShowScrollbar = 0; } catch { }
        // Presenter View would open a second window and may grab the main screen.
        try { settings.ShowPresenterView = 0; } catch { }
        dynamic win;
        try { win = settings.Run(); }
        finally
        {
            // Leave the user's file settings as they were.
            try { settings.ShowType = oldType; } catch { }
            if (oldScroll != null) try { settings.ShowScrollbar = oldScroll.Value; } catch { }
            if (oldPresenter != null) try { settings.ShowPresenterView = oldPresenter.Value; } catch { }
        }

        float slideW = 16, slideH = 9;
        try { slideW = pres.PageSetup.SlideWidth; slideH = pres.PageSetup.SlideHeight; } catch { }
        int wPx = ShowWidthPx, hPx = (int)Math.Round(ShowWidthPx * slideH / slideW);
        try
        {
            // COM sizes are in points (1/72 inch); convert from pixels with the screen DPI.
            float dpi = GetDpiForSystem();
            float k = 72f / (dpi > 0 ? dpi : 96f);
            var (x, y) = ShowOrigin();
            win.Left = x * k; win.Top = y * k;
            win.Width = wPx * k;
            win.Height = hPx * k;
        }
        catch (Exception ex) { Log.Write("resize via COM failed: " + ex.Message); }

        if (Borderless)
        {
            // PowerPoint opens the show full screen on its own choice of monitor (often the second
            // screen). Always pin the window to the chosen monitor and size in screen pixels.
            try
            {
                IntPtr hwnd = new IntPtr((int)win.HWND);
                var (x, y) = ShowOrigin();
                SetWindowPos(hwnd, IntPtr.Zero, x, y, wPx, hPx, SWP_NOZORDER | SWP_NOACTIVATE);
                if (GetWindowRect(hwnd, out var r))
                    Log.Write($"slideshow window at {r.Left},{r.Top} {r.Right - r.Left}x{r.Bottom - r.Top}");
            }
            catch (Exception ex) { Log.Write("resize via Win32 failed: " + ex.Message); }
        }

        if (!FocusShow && prevFocus != IntPtr.Zero) SetForegroundWindow(prevFocus);
        return win;
    }

    dynamic? ShowWindow(dynamic pres)
    {
        var app = App();
        if (app == null) return null;
        int n = app.SlideShowWindows.Count;
        string full = pres.FullName;
        for (int i = 1; i <= n; i++)
        {
            var w = app.SlideShowWindows.Item(i);
            string wf = w.Presentation.FullName;
            if (wf == full) return w;
        }
        return null;
    }

    sealed record OpenFile(string Name, string FullName, dynamic Pres);

    /// <summary>Presentations the user has open (hidden ones opened by add-ins are skipped).</summary>
    // Every COM call is served on PowerPoint's UI thread. Polling the whole file list several times a
    // second makes playing videos stutter, so the list is re-read at most every 2 s (or after a command).
    List<OpenFile>? _files;
    DateTime _filesAt = DateTime.MinValue;

    List<OpenFile> CachedFiles()
    {
        if (_files == null || DateTime.UtcNow - _filesAt > TimeSpan.FromSeconds(2))
        {
            _files = OpenFiles();
            _filesAt = DateTime.UtcNow;
        }
        return _files;
    }

    List<OpenFile> OpenFiles()
    {
        var list = new List<OpenFile>();
        var app = App();
        if (app == null) return list;
        int n = app.Presentations.Count;
        for (int i = 1; i <= n; i++)
        {
            try
            {
                var p = app.Presentations.Item(i);
                int windows = p.Windows.Count;
                if (windows == 0 && ShowWindow(p) == null) continue;
                list.Add(new OpenFile((string)p.Name, (string)p.FullName, p));
            }
            catch { }
        }
        return list;
    }

    dynamic? RunningShow()
    {
        var app = App();
        if (app == null) return null;
        return app.SlideShowWindows.Count > 0 ? app.SlideShowWindows.Item(1) : null;
    }

    string? _selectedFullName;

    /// <summary>The file selected in the panel; if none or it was closed: the one being shown,
    /// else the active one, else the first open one.</summary>
    dynamic? Presentation(List<OpenFile>? files = null)
    {
        files ??= OpenFiles();
        if (files.Count == 0) { _selectedFullName = null; return null; }
        var chosen = files.FirstOrDefault(f => f.FullName == _selectedFullName);
        if (chosen == null)
        {
            string? fallback = null;
            try { var w = RunningShow(); if (w != null) fallback = w.Presentation.FullName; } catch { }
            if (fallback == null) try { fallback = App()?.ActivePresentation.FullName; } catch { }
            chosen = files.FirstOrDefault(f => f.FullName == fallback) ?? files[0];
            _selectedFullName = chosen.FullName;
        }
        return chosen.Pres;
    }

    dynamic? App()
    {
        if (_app != null)
        {
            try { _ = _app.Presentations.Count; return _app; }
            catch { _app = null; }
        }
        if (CLSIDFromProgID("PowerPoint.Application", out var clsid) != 0)
        {
            LogOnce("PowerPoint.Application is not registered (is desktop PowerPoint installed?)");
            return null;
        }
        int hr = GetActiveObject(ref clsid, IntPtr.Zero, out var obj);
        if (hr == 0 && obj != null) { _app = obj; LogOnce("attached via running object table"); return _app; }

        // Office only registers in the running object table some time after it starts (or after it
        // first loses focus). PowerPoint is a single-instance COM server, so when its process is
        // already running, CreateInstance hands back that same instance instead of starting a new one.
        if (!PowerPointProcessRunning())
        {
            if (hr != MK_E_UNAVAILABLE) LogOnce($"GetActiveObject failed 0x{hr:X8}");
            return null;
        }
        // CreateInstance can block for minutes (PowerPoint elevated while SlideBridge is not, or a dialog
        // open), so try it rarely, on a pool thread, and give up after a few seconds.
        if (DateTime.UtcNow < _nextAttach) return null;
        _nextAttach = DateTime.UtcNow.AddSeconds(20);
        var type = Type.GetTypeFromProgID("PowerPoint.Application");
        if (type == null) return null;
        var attempt = Task.Run(() => Activator.CreateInstance(type));
        try
        {
            if (!attempt.Wait(8000))
            {
                _attachTimedOut = true;
                LogOnce($"CreateInstance did not answer in 8 s (GetActiveObject 0x{hr:X8}); elevation mismatch or dialog?");
                return null;
            }
            if (attempt.Result is { } inst)
            {
                _app = inst;
                _attachTimedOut = false;
                LogOnce("attached via CreateInstance to running PowerPoint");
                return _app;
            }
        }
        catch (Exception ex)
        {
            LogOnce($"attach failed (GetActiveObject 0x{hr:X8}): {ex.GetBaseException().Message}");
        }
        return null;
    }

    DateTime _nextAttach = DateTime.MinValue;
    bool _attachTimedOut;

    static bool PowerPointProcessRunning()
    {
        try { return System.Diagnostics.Process.GetProcessesByName("POWERPNT").Length > 0; }
        catch { return false; }
    }

    string? _lastLog;
    void LogOnce(string msg)
    {
        if (msg == _lastLog) return;
        _lastLog = msg;
        Log.Write("PowerPoint: " + msg);
    }

    static T Retry<T>(Func<T> fn)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { return fn(); }
            catch (COMException ex) when ((ex.HResult == RPC_E_CALL_REJECTED || ex.HResult == RPC_E_SERVERCALL_RETRYLATER) && attempt < 3)
            {
                Thread.Sleep(100);
            }
            catch (COMException ex) when (ex.HResult == RPC_E_CALL_REJECTED || ex.HResult == RPC_E_SERVERCALL_RETRYLATER)
            {
                throw new InvalidOperationException("PowerPoint sedang sibuk (tutup dialog yang terbuka dalam PowerPoint).", ex);
            }
        }
    }

    static string Hash(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s)))[..12].ToLowerInvariant();

    public void Dispose() => _sta.Dispose();


    [DllImport("ole32.dll", CharSet = CharSet.Unicode)]
    static extern int CLSIDFromProgID(string progId, out Guid clsid);

    [DllImport("oleaut32.dll")]
    static extern int GetActiveObject(ref Guid clsid, IntPtr reserved, [MarshalAs(UnmanagedType.IUnknown)] out object? obj);

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr pid);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    const uint SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
}
