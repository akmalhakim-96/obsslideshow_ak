using SlideBridge.Core;

// Runs the dock server with fake slides so the panel can be tried without PowerPoint.
// Usage: dotnet run --project src/SlideBridge.Demo -- [port] [slideCount]
int port = args.Length > 0 && int.TryParse(args[0], out var p) ? p : BridgeServer.DefaultPort;
int count = args.Length > 1 && int.TryParse(args[1], out var c) ? c : 8;

var cache = Path.Combine(Path.GetTempPath(), "SlideBridgeDemo", Environment.ProcessId.ToString());
var hub = new SlideHub(new DemoController(count), cache);
hub.Poll();
var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { cts.Cancel(); } catch (ObjectDisposedException) { } };

var app = await BridgeServer.StartAsync(hub, port);
Console.WriteLine($"SlideBridge demo: {BridgeServer.DockUrl(port)}");
await hub.RunAsync(TimeSpan.FromMilliseconds(300), cts.Token);
await app.StopAsync();
try { Directory.Delete(cache, true); } catch { }
