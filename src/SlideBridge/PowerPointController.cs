using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using SlideBridge.Core;

namespace SlideBridge;

/// <summary>Drives the desktop PowerPoint that is already open, via COM late binding. Never launches PowerPoint.</summary>
public sealed class PowerPointController : IPresentationController, IDisposable
{
    const int ppShowTypeWindow = 2;
    const int ppSlideShowRunning = 1, ppSlideShowBlackScreen = 3;
    const int RPC_E_CALL_REJECTED = unchecked((int)0x80010001);
    const int RPC_E_SERVERCALL_RETRYLATER = unchecked((int)0x8001010A);
    const int MK_E_UNAVAILABLE = unchecked((int)0x800401E3);
    public const string NoPresentation = "Tiada presentation dibuka dalam PowerPoint";
    public const string NotRunning = "PowerPoint belum dibuka. Buka fail .pptx dalam PowerPoint.";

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
        if (app == null) return new SlideState(null, 0, 0, false, false, "", NotRunning);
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

    /// <summary>Starts a windowed (not fullscreen) slideshow and gives focus back to whatever had it (OBS).</summary>
    dynamic StartShow(dynamic pres)
    {
        var prevFocus = GetForegroundWindow();
        var settings = pres.SlideShowSettings;
        int oldType = settings.ShowType;
        settings.ShowType = ppShowTypeWindow;
        dynamic win;
        try { win = settings.Run(); }
        finally { try { settings.ShowType = oldType; } catch { } }
        try
        {
            float slideW = pres.PageSetup.SlideWidth, slideH = pres.PageSetup.SlideHeight;
            float w = 960f; // points = 1280 px at 96 dpi
            win.Width = w;
            win.Height = w * slideH / slideW;
        }
        catch { /* size is cosmetic */ }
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
        if (CLSIDFromProgID("PowerPoint.Application", out var clsid) != 0) return null;
        int hr = GetActiveObject(ref clsid, IntPtr.Zero, out var obj);
        if (hr == MK_E_UNAVAILABLE || hr != 0 || obj == null) return null;
        _app = obj;
        return _app;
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
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
}
