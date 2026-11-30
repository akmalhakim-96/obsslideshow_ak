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

    readonly StaDispatcher _sta = new();
    dynamic? _app;
    int _refresh;

    public SlideState ReadState() => _sta.Invoke(() => Retry(ReadStateCore));

    public void Execute(Command c) => _sta.Invoke(() => Retry(() => { ExecuteCore(c); return 0; }));

    public void ExportThumb(int slide, string path, int width, int height) =>
        _sta.Invoke(() => Retry(() =>
        {
            var pres = Presentation() ?? throw new InvalidOperationException(NoPresentation);
            pres.Slides.Item(slide).Export(path, "PNG", width, height);
            return 0;
        }), 30000);

    public string? Notes(int slide) => _sta.Invoke(() =>
    {
        try
        {
            var pres = Presentation();
            if (pres == null) return null;
            string text = pres.Slides.Item(slide).NotesPage.Shapes.Placeholders.Item(2).TextFrame.TextRange.Text;
            return text;
        }
        catch { return null; }
    });

    SlideState ReadStateCore()
    {
        var app = App();
        if (app == null)
            return new SlideState(null, 0, 0, false, false, "", PowerPointProcessRunning() ? CannotAttach : NotRunning);
        var pres = Presentation();
        if (pres == null) return new SlideState(null, 0, 0, false, false, "", NoPresentation);

        string fullName = pres.FullName;
        string name = pres.Name;
        int count = pres.Slides.Count;
        var (running, live, black) = (false, 0, false);
        var win = ShowWindow(pres);
        if (win != null)
        {
            running = true;
            var view = win.View;
            try { live = view.CurrentShowPosition; } catch { live = 0; }
            int state = view.State;
            black = state == ppSlideShowBlackScreen;
        }
        string stamp = "";
        try { if (File.Exists(fullName)) stamp = File.GetLastWriteTimeUtc(fullName).Ticks.ToString(); } catch { }
        var version = Hash($"{fullName}|{count}|{stamp}|{_refresh}");
        return new SlideState(name, count, Math.Min(live, count), running, black, version, null);
    }

    void ExecuteCore(Command c)
    {
        var pres = Presentation() ?? throw new InvalidOperationException(NoPresentation);
        var win = ShowWindow(pres);
        switch (c.Kind)
        {
            case CommandKind.Refresh:
                _refresh++;
                break;
            case CommandKind.Start:
                if (win == null) StartShow(pres);
                break;
            case CommandKind.Show:
                win ??= StartShow(pres);
                Unblack(win);
                win.View.GotoSlide(c.Slide);
                break;
            case CommandKind.Next:
                if (win == null) StartShow(pres); else { Unblack(win); win.View.Next(); }
                break;
            case CommandKind.Prev:
                if (win != null) { Unblack(win); win.View.Previous(); }
                break;
            case CommandKind.Black:
                if (win != null)
                {
                    int state = win.View.State;
                    win.View.State = state == ppSlideShowBlackScreen ? ppSlideShowRunning : ppSlideShowBlackScreen;
                }
                break;
            case CommandKind.Stop:
                win?.View.Exit();
                break;
        }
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
            win.Left = 0f; win.Top = 0f;
            win.Width = wPx * k;
            win.Height = hPx * k;
        }
        catch (Exception ex) { Log.Write("resize via COM failed: " + ex.Message); }

        if (Borderless)
        {
            // Make sure the full-screen window really shrank; otherwise force it with Win32.
            try
            {
                IntPtr hwnd = new IntPtr((int)win.HWND);
                if (GetWindowRect(hwnd, out var r) && (r.Right - r.Left > wPx + 4 || r.Bottom - r.Top > hPx + 4))
                {
                    SetWindowPos(hwnd, IntPtr.Zero, 0, 0, wPx, hPx, SWP_NOZORDER | SWP_NOACTIVATE);
                    Log.Write($"slideshow resized with SetWindowPos to {wPx}x{hPx}");
                }
            }
            catch (Exception ex) { Log.Write("resize via Win32 failed: " + ex.Message); }
        }

        if (prevFocus != IntPtr.Zero) SetForegroundWindow(prevFocus);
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

    /// <summary>The presentation being shown, else the active one, else the first open one.</summary>
    dynamic? Presentation()
    {
        var app = App();
        if (app == null) return null;
        if (app.SlideShowWindows.Count > 0) return app.SlideShowWindows.Item(1).Presentation;
        if (app.Presentations.Count == 0) return null;
        try { return app.ActivePresentation; }
        catch (COMException) { return app.Presentations.Item(1); }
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
        try
        {
            var type = Type.GetTypeFromProgID("PowerPoint.Application");
            if (type != null && Activator.CreateInstance(type) is { } inst)
            {
                _app = inst;
                LogOnce("attached via CreateInstance to running PowerPoint");
                return _app;
            }
        }
        catch (Exception ex)
        {
            LogOnce($"attach failed (GetActiveObject 0x{hr:X8}): {ex.Message}");
        }
        return null;
    }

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
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    const uint SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
}
