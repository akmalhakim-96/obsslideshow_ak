using SlideBridge.Core;

// Runs the dock server with fake slides so the panel can be tried without PowerPoint.
// Usage: dotnet run --project src/SlideBridge.Demo -- [port] [slideCount] [secondFileSlideCount ...]
int port = args.Length > 0 && int.TryParse(args[0], out var p) ? p : BridgeServer.DefaultPort;
int count = args.Length > 1 && int.TryParse(args[1], out var c) ? c : 8;

var cache = Path.Combine(Path.GetTempPath(), "SlideBridgeDemo", Environment.ProcessId.ToString());
string[] names = { "Demo.pptx", "Kedua.pptx", "Ketiga.pptx", "Keempat.pptx" };
var files = new List<(string, int)> { (names[0], count) };
for (int i = 2; i < args.Length && files.Count < names.Length; i++)
    if (int.TryParse(args[i], out var n)) files.Add((names[files.Count], n));
var hub = new SlideHub(DemoController.WithFiles(files.ToArray()), cache);
hub.Poll();
var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { cts.Cancel(); } catch (ObjectDisposedException) { } };

var app = await BridgeServer.StartAsync(hub, new BridgeOptions { Port = port, Audio = new DemoAudio() });
Console.WriteLine($"SlideBridge demo: {BridgeServer.DockUrl(port)}  remote: http://127.0.0.1:{port}/remote");
await hub.RunAsync(TimeSpan.FromMilliseconds(300), cts.Token);
await app.StopAsync();
try { Directory.Delete(cache, true); } catch { }
