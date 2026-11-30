using SlideBridge.Core;

namespace SlideBridge;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Contains("--selftest")) return SelfTest().GetAwaiter().GetResult();

        using var mutex = new Mutex(true, "SlideBridge-SingleInstance", out bool first);
        if (!first)
        {
            // Already running: just open the panel for the user.
            TrayApp.OpenDock();
            return 0;
        }

        ApplicationConfiguration.Initialize();
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        using var tray = new TrayApp();
        if (!tray.Start()) return 2;
        Application.Run();
        return 0;
    }

    /// <summary>CI smoke test: server + demo slides answer /state, then exit.</summary>
    static async Task<int> SelfTest()
    {
        const int port = 18765;
        try
        {
            var hub = new SlideHub(new DemoController(), Path.Combine(Path.GetTempPath(), "SlideBridgeSelfTest"));
            hub.Poll();
            var app = await BridgeServer.StartAsync(hub, port);
            using var http = new HttpClient();
            var state = await http.GetStringAsync($"http://127.0.0.1:{port}/state");
            var dock = await http.GetStringAsync($"http://127.0.0.1:{port}/dock");
            await app.StopAsync();
            bool ok = state.Contains("\"slideCount\":8") && dock.Contains("SHOW");
            Log.Write($"selftest {(ok ? "OK" : "FAIL")}: {state}");
            return ok ? 0 : 1;
        }
        catch (Exception ex)
        {
            Log.Write("selftest error: " + ex);
            return 1;
        }
    }
}
