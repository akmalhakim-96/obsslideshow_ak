using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.Win32;
using SlideBridge.Core;

namespace SlideBridge;

/// <summary>Tray icon that hosts the bridge server and the PowerPoint controller.</summary>
sealed class TrayApp : IDisposable
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    readonly NotifyIcon _icon;
    readonly ToolStripMenuItem _autostart;
    readonly ToolStripMenuItem _clickerItem;
    readonly ToolStripMenuItem _borderlessItem;
    readonly ToolStripMenuItem _focusItem;
    readonly ToolStripMenuItem _secondItem;
    readonly ToolStripMenuItem _remoteItem;
    readonly ObsAudio _audio;
    ClickerHook? _clicker;
    const string SettingsKey = @"Software\SlideBridge";
    readonly PowerPointController _ppt = new();
    readonly SlideHub _hub;
    readonly CancellationTokenSource _cts = new();
    readonly SynchronizationContext _ui;
    WebApplication? _server;

    public TrayApp()
    {
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _hub = new SlideHub(_ppt, Path.Combine(Log.Dir, "thumbs"));

        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem("SlideBridge v" + BridgeServer.AppVersion) { Enabled = false });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Buka panel (pelayar)", null, (_, _) => OpenDock());
        menu.Items.Add("Salin URL dock untuk OBS", null, (_, _) =>
        {
            Clipboard.SetText(BridgeServer.DockUrl());
            _icon!.ShowBalloonTip(2000, "SlideBridge", "URL disalin: " + BridgeServer.DockUrl(), ToolTipIcon.Info);
        });
        _autostart = new ToolStripMenuItem("Mula bersama Windows", null, (_, _) => ToggleAutostart()) { Checked = IsAutostart() };
        menu.Items.Add(_autostart);
        _clickerItem = new ToolStripMenuItem("Kawal dengan pointer/clicker (Page Up / Page Down)", null, (_, _) => ToggleClicker())
        {
            Checked = ClickerSetting(),
            ToolTipText = "Bila slideshow berjalan, pointer USB gerakkan slide walaupun OBS atau tetingkap lain yang aktif.",
        };
        menu.Items.Add(_clickerItem);
        _borderlessItem = new ToolStripMenuItem("Slideshow tanpa bingkai (slide sahaja untuk OBS)", null, (_, _) => ToggleBorderless())
        {
            Checked = ReadSetting("Borderless", 1) != 0,
            ToolTipText = "Matikan jika slideshow keluar skrin penuh dan menutup skrin anda.",
        };
        _ppt.Borderless = _borderlessItem.Checked;
        menu.Items.Add(_borderlessItem);
        _focusItem = new ToolStripMenuItem("Aktifkan slideshow bila tukar slide (video lancar)", null, (_, _) => ToggleFocus())
        {
            Checked = ReadSetting("FocusShow", 1) != 0,
            ToolTipText = "Video PowerPoint main lancar hanya bila tetingkap slideshow aktif.",
        };
        _ppt.FocusShow = _focusItem.Checked;
        menu.Items.Add(_focusItem);
        _secondItem = new ToolStripMenuItem("Letak slideshow di monitor kedua", null, (_, _) => ToggleSecond())
        {
            Checked = ReadSetting("SecondMonitor", 0) != 0,
            ToolTipText = "Biasanya JANGAN tanda jika monitor kedua ialah skrin penonton / projector OBS.",
        };
        _ppt.OnSecondMonitor = _secondItem.Checked;
        menu.Items.Add(_secondItem);
        menu.Items.Add(new ToolStripSeparator());
        _remoteItem = new ToolStripMenuItem("Remote telefon (WiFi)", null, (_, _) => ToggleRemote())
        {
            Checked = ReadSetting("Remote", 0) != 0,
            ToolTipText = "Kawal slide dan volume OBS dari telefon dalam WiFi yang sama.",
        };
        menu.Items.Add(_remoteItem);
        menu.Items.Add("QR code telefon && tetapan OBS…", null, (_, _) => OpenUrl($"http://127.0.0.1:{BridgeServer.DefaultPort}/pair"));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Keluar", null, (_, _) => Quit());

        _icon = new NotifyIcon
        {
            Icon = LoadIcon(),
            Text = "SlideBridge",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => OpenDock();
        _hub.StateChanged += s => _ui.Post(_ => UpdateTooltip(s), null);
        _audio = new ObsAudio(Settings.LoadObs) { Log = m => Log.Write(m) };
    }

    BridgeOptions Options() => new()
    {
        Port = BridgeServer.DefaultPort,
        AllowLan = _remoteItem.Checked,
        RemoteToken = Settings.RemoteToken(),
        Audio = _audio,
        GetObsSettings = Settings.LoadObs,
        SaveObsSettings = o => { Settings.SaveObs(o); _audio.Reconnect(); },
    };

    void ToggleRemote()
    {
        bool on = !_remoteItem.Checked;
        using (var k = Registry.CurrentUser.CreateSubKey(SettingsKey)) k.SetValue("Remote", on ? 1 : 0, RegistryValueKind.DWord);
        _remoteItem.Checked = on;
        try
        {
            // The listening address changes (Wi-Fi or this PC only), so restart the server.
            var old = _server;
            if (old != null) Task.Run(async () => { await old.StopAsync(); await old.DisposeAsync(); }).Wait(5000);
            _server = Task.Run(() => BridgeServer.StartAsync(_hub, Options())).GetAwaiter().GetResult();
            Log.Write("remote " + (on ? "on" : "off"));
        }
        catch (Exception ex)
        {
            Log.Write("restart server: " + ex);
            _icon.ShowBalloonTip(5000, "SlideBridge", "Tidak dapat mulakan semula server: " + ex.Message, ToolTipIcon.Error);
            return;
        }
        if (on) OpenUrl($"http://127.0.0.1:{BridgeServer.DefaultPort}/pair");
    }

    static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Write("open url: " + ex.Message); }
    }

    public bool Start()
    {
        try
        {
            // Run off the UI thread: awaiting Kestrel startup on the WinForms context would deadlock.
            _server = Task.Run(() => BridgeServer.StartAsync(_hub, Options())).GetAwaiter().GetResult();
        }
        catch (IOException ex)
        {
            Log.Write("port in use: " + ex.Message);
            _icon.ShowBalloonTip(5000, "SlideBridge", $"Port {BridgeServer.DefaultPort} sedang digunakan. SlideBridge tidak dapat bermula.", ToolTipIcon.Error);
            Thread.Sleep(5000);
            return false;
        }
        _ = Task.Run(() => _hub.RunAsync(TimeSpan.FromMilliseconds(500), _cts.Token));
        _clicker = new ClickerHook(_hub) { Enabled = _clickerItem.Checked };
        _audio.Start();
        Log.Write("started " + BridgeServer.DockUrl());
        _icon.ShowBalloonTip(3000, "SlideBridge v" + BridgeServer.AppVersion + " berjalan", "Panel OBS: " + BridgeServer.DockUrl(), ToolTipIcon.Info);
        return true;
    }

    void UpdateTooltip(SlideState s)
    {
        var text = s.Error != null ? "SlideBridge — " + s.Error
            : $"SlideBridge — {s.Presentation} ({s.SlideCount} slide){(s.Running ? $", live {s.LiveSlide}" : "")}";
        _icon.Text = text.Length > 63 ? text[..63] : text;
    }

    public static void OpenDock()
    {
        try { Process.Start(new ProcessStartInfo(BridgeServer.DockUrl()) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Write("open dock: " + ex.Message); }
    }

    static bool IsAutostart()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue("SlideBridge") != null;
    }

    void ToggleAutostart()
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (IsAutostart()) k.DeleteValue("SlideBridge", false);
        else k.SetValue("SlideBridge", $"\"{Environment.ProcessPath}\"");
        _autostart.Checked = IsAutostart();
    }

    static int ReadSetting(string name, int fallback)
    {
        using var k = Registry.CurrentUser.OpenSubKey(SettingsKey);
        return k?.GetValue(name) as int? ?? fallback;
    }

    void ToggleSecond()
    {
        bool on = !_secondItem.Checked;
        using (var k = Registry.CurrentUser.CreateSubKey(SettingsKey)) k.SetValue("SecondMonitor", on ? 1 : 0, RegistryValueKind.DWord);
        _secondItem.Checked = on;
        _ppt.OnSecondMonitor = on;
        _icon.ShowBalloonTip(2500, "SlideBridge", "Berkuat kuasa bila slideshow dimulakan semula (HENTI kemudian MULA).", ToolTipIcon.Info);
    }

    void ToggleFocus()
    {
        bool on = !_focusItem.Checked;
        using (var k = Registry.CurrentUser.CreateSubKey(SettingsKey)) k.SetValue("FocusShow", on ? 1 : 0, RegistryValueKind.DWord);
        _focusItem.Checked = on;
        _ppt.FocusShow = on;
    }

    void ToggleBorderless()
    {
        bool on = !_borderlessItem.Checked;
        using (var k = Registry.CurrentUser.CreateSubKey(SettingsKey)) k.SetValue("Borderless", on ? 1 : 0, RegistryValueKind.DWord);
        _borderlessItem.Checked = on;
        _ppt.Borderless = on;
        _icon.ShowBalloonTip(2500, "SlideBridge", "Berkuat kuasa bila slideshow dimulakan semula (HENTI kemudian MULA).", ToolTipIcon.Info);
    }

    static bool ClickerSetting()
    {
        using var k = Registry.CurrentUser.OpenSubKey(SettingsKey);
        return (k?.GetValue("Clicker") as int? ?? 1) != 0;
    }

    void ToggleClicker()
    {
        bool on = !_clickerItem.Checked;
        using (var k = Registry.CurrentUser.CreateSubKey(SettingsKey)) k.SetValue("Clicker", on ? 1 : 0, RegistryValueKind.DWord);
        _clickerItem.Checked = on;
        if (_clicker != null) _clicker.Enabled = on;
    }

    static Icon LoadIcon()
    {
        using var s = typeof(TrayApp).Assembly.GetManifestResourceStream("icon.ico");
        return s != null ? new Icon(s) : SystemIcons.Application;
    }

    void Quit()
    {
        _icon.Visible = false;
        Application.Exit();
    }

    public void Dispose()
    {
        _cts.Cancel();
        _clicker?.Dispose();
        _audio.Dispose();
        try { if (_server != null) Task.Run(() => _server.StopAsync()).Wait(3000); } catch { }
        _ppt.Dispose();
        _icon.Dispose();
    }
}
