# OBS Slideshow (SlideBridge) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A Windows tray helper (SlideBridge) that drives the open PowerPoint presentation and serves an OBS Custom Browser Dock where the operator previews slides and sends them live.

**Architecture:** `SlideBridge.Core` (net8.0, cross-platform) holds the state model, command hub, `IPresentationController`, a `DemoController`, and an ASP.NET Core minimal server (HTTP + WebSocket on 127.0.0.1:8765) that also serves the embedded dock page. `SlideBridge` (net8.0-windows, WinForms tray) adds `PowerPointController` (COM late binding on one STA thread). `SlideBridge.Demo` (console) runs the server with fake slides for Linux testing.

**Tech Stack:** .NET 8, ASP.NET Core minimal APIs + WebSockets, WinForms (tray only), vanilla HTML/CSS/JS, xUnit, Playwright (Node), GitHub Actions (windows-latest), Inno Setup 6.

**Spec:** `docs/superpowers/specs/2026-11-30-obs-slideshow-design.md`

## Global Constraints

- Listen on `127.0.0.1:8765` only. Dock URL: `http://127.0.0.1:8765/dock`.
- Windows 10/11 + Microsoft PowerPoint desktop; OBS 28+.
- COM via `dynamic` late binding — no Office PIA / interop NuGet.
- Slideshow runs windowed: `ShowType = 2` (ppShowTypeWindow), default 1280x720 window — never fullscreen.
- Thumbnails 480x270, preview 1280x720, PNG, cached under `%LocalAppData%\SlideBridge\thumbs\<hash>\` (Core takes the cache dir as a parameter).
- Clicking a thumbnail must never change live. Only SHOW/NEXT/PREV/BLACK/START/STOP touch live.
- UI copy in Bahasa Melayu as in the mockup (PREVIEW, LIVE, SHOW ▶ LIVE, PREV, NEXT, BLACK, "Bersambung", "Terputus").
- Slide numbers are 1-based everywhere.

## Review Focus

- PowerPoint closed / no presentation open → state `error = "Tiada presentation dibuka dalam PowerPoint"`, dock shows message, helper keeps running (Task 2, 5).
- Presentation switched or slides added while dock open → `thumbVersion` changes, dock reloads grid, preview index clamped to slideCount (Task 2, 4).
- `show` with slide out of range (0, > count, non-number) → ignored, no exception (Task 1, 2).
- Helper restarts while OBS open → dock auto-reconnects within 2 s and redraws (Task 4).
- Port 8765 already in use → tray shows a balloon error and exits cleanly, not a crash (Task 5).

---

### Task 1: Core models and command parsing

**Files:**
- Create: `SlideBridge.sln`, `src/SlideBridge.Core/SlideBridge.Core.csproj`, `src/SlideBridge.Core/SlideState.cs`, `src/SlideBridge.Core/Command.cs`, `src/SlideBridge.Core/IPresentationController.cs`
- Create: `tests/SlideBridge.Tests/SlideBridge.Tests.csproj`, `tests/SlideBridge.Tests/CommandTests.cs`
- Create: `.gitignore` (bin/, obj/, publish/, dist/, node_modules/)

**Interfaces:**
- Produces:
  - `record SlideState(string? Presentation, int SlideCount, int LiveSlide, bool Running, bool Black, string ThumbVersion, string? Error)`; JSON camelCase with `"type":"state"` added on serialize via `string SlideState.ToJson()`.
  - `enum CommandKind { Show, Next, Prev, Black, Start, Stop, Refresh }`; `record Command(CommandKind Kind, int Slide = 0)`; `static Command? Command.Parse(string json)` returns null on bad JSON / unknown cmd / `show` without integer `slide`.
  - `interface IPresentationController { SlideState ReadState(); void Execute(Command c); void ExportThumb(int slide, string path, int w, int h); string? Notes(int slide); }`

- [ ] **Step 1: Failing tests** in `CommandTests`: `Parse("{\"cmd\":\"show\",\"slide\":5}")` → `Show,5`; `Parse("{\"cmd\":\"next\"}")` → `Next`; `Parse("{\"cmd\":\"show\"}")`, `Parse("{\"cmd\":\"show\",\"slide\":\"x\"}")`, `Parse("nope")`, `Parse("{\"cmd\":\"fly\"}")` → null; `new SlideState("a.pptx",12,3,true,false,"v1",null).ToJson()` contains `"type":"state"`, `"slideCount":12`, `"liveSlide":3`.
- [ ] **Step 2:** `dotnet test` → FAIL (types missing).
- [ ] **Step 3:** Implement with `System.Text.Json`.
- [ ] **Step 4:** `dotnet test` → PASS.
- [ ] **Step 5:** Commit `feat(core): state model, commands, controller interface`.

### Task 2: SlideHub + DemoController

**Files:**
- Create: `src/SlideBridge.Core/SlideHub.cs`, `src/SlideBridge.Core/DemoController.cs`, `src/SlideBridge.Core/ThumbCache.cs`
- Test: `tests/SlideBridge.Tests/SlideHubTests.cs`, `tests/SlideBridge.Tests/DemoControllerTests.cs`

**Interfaces:**
- Consumes: Task 1 types.
- Produces:
  - `class SlideHub(IPresentationController ctl, string cacheDir)`: `SlideState Current`; `event Action<SlideState> StateChanged` (raised only when state differs); `void Poll()` (reads state, catches all exceptions → state with `Error` set, other fields from last good state with `Running=false`); `void Handle(Command c)` (ignores `Show` with slide < 1 or > SlideCount; catches exceptions → Error; then `Poll()`); `string GetImagePath(int slide, bool large)` (returns cached PNG path for current `ThumbVersion`, exports via controller on miss: 480x270 or 1280x720; throws `ArgumentOutOfRangeException` when out of range); `Task RunAsync(TimeSpan interval, CancellationToken ct)` polling loop (300 ms in hosts).
  - `class DemoController(int slideCount = 8)`: in-memory slideshow; `Show` sets live & Running; Next/Prev move live within bounds; Black toggles; Start sets live=1 Running; Stop Running=false; `ExportThumb` writes a solid-colour PNG with slide number (use `SkiaSharp`? — no: write a tiny PNG via a hand-rolled encoder in `DemoPng.cs`, solid colour per slide, so Core stays dependency-free); `Notes(n)` = `"Nota demo slide n"`; `SimulateError(string?)` and `SetSlideCount(int)` (changes `ThumbVersion`) for tests.
  - `ThumbVersion` for PowerPoint = hash of full path + slide count + last-write time; for demo = `"demo-" + slideCount`.
- [ ] **Step 1: Failing tests:** Handle(Show 5) → `Current.LiveSlide==5`, StateChanged raised once; Show 0 and Show 99 → no change, no throw; Next at last slide stays; Black toggles; `SimulateError("x")` then Poll → `Current.Error=="x"`, hub doesn't throw; `SetSlideCount(3)` → new ThumbVersion; `GetImagePath(2,false)` returns existing file with PNG signature, second call doesn't re-export (count calls); `GetImagePath(9,false)` throws ArgumentOutOfRange.
- [ ] **Step 2:** run → FAIL. **Step 3:** implement. **Step 4:** run → PASS.
- [ ] **Step 5:** Commit `feat(core): slide hub, thumbnail cache, demo controller`.

### Task 3: HTTP/WebSocket server + demo host

**Files:**
- Create: `src/SlideBridge.Core/BridgeServer.cs`, `src/SlideBridge.Demo/SlideBridge.Demo.csproj`, `src/SlideBridge.Demo/Program.cs`
- Modify: `SlideBridge.Core.csproj` (`<FrameworkReference Include="Microsoft.AspNetCore.App" />`, `<EmbeddedResource Include="wwwroot/**" />`)
- Test: `tests/SlideBridge.Tests/ServerTests.cs`

**Interfaces:**
- Consumes: `SlideHub`.
- Produces: `static class BridgeServer { Task<WebApplication> StartAsync(SlideHub hub, int port = 8765, CancellationToken ct = default); }` binds `http://127.0.0.1:{port}`. Routes: `GET /dock` (embedded `wwwroot/dock.html`, `text/html; charset=utf-8`), `GET /thumb/{n}`, `GET /preview/{n}` (image/png, 404 out of range, `Cache-Control: no-cache`), `GET /notes/{n}` (text/plain), `GET /state` (state JSON), `/ws` WebSocket: send state on connect and on every `StateChanged`; parse each text message with `Command.Parse`, unknown ignored. Port in use → throws `IOException` the host can catch.
- `SlideBridge.Demo`: `dotnet run --project src/SlideBridge.Demo -- [port]` starts DemoController + hub loop + server, prints dock URL.
- [ ] **Step 1: Failing tests** (port 0-free random e.g. 18765+): GET /state → 200 with `"slideCount":8`; GET /thumb/1 → image/png; /thumb/99 → 404; WS: receive state, send `{"cmd":"show","slide":4}`, next received state has `liveSlide:4`; second server on same port → throws.
- [ ] **Step 2–4:** fail → implement → pass (a placeholder `wwwroot/dock.html` is fine until Task 4).
- [ ] **Step 5:** Commit `feat(core): bridge server and demo host`.

### Task 4: Dock panel UI

**Files:**
- Create: `src/SlideBridge.Core/wwwroot/dock.html` (single file, inline CSS/JS)
- Test: `tests/ui/dock.spec.js`, `tests/ui/package.json` (plain `playwright` + node script runner, no @playwright/test install needed beyond preinstalled `playwright`)

**Interfaces:**
- Consumes: Task 3 routes and WS protocol.
- Behaviour (matches mockup `docs/mockup-panel-obs.png`, which this task also commits): header with connection status (`● Bersambung — <file> (<n> slide)` green / `● Terputus` red) ; PREVIEW large image + LIVE small image; notes box; buttons PREV, SHOW ▶ LIVE (red, wide), NEXT, BLACK (+ START/STOP toggle shown as `MULA` / `HENTI`); 4-column thumbnail grid with LIVE (red border+tag) and PREVIEW (green border+tag). Click thumb → preview only. Keys: Enter show, →/Space next, ← prev, B black, ↑/↓ move preview by 4 (grid row), Left/Right are reserved for next/prev. Images use `?v=<thumbVersion>`. When `thumbVersion` changes, rebuild grid, clamp preview. Error → overlay message text from `error`. WS reconnect every 1 s after close. Layout fits OBS dock widths 320–700 px without horizontal scroll. Initial preview = live+1 (or 1).
- [ ] **Step 1: Failing UI test** (runs demo host on 18800): page shows 8 thumbs; click thumb 5 → preview label says 5, `/state` liveSlide unchanged; click SHOW → liveSlide 5 and thumb 5 has class `live`; press ArrowRight → liveSlide 6; kill and restart demo host → status returns to `Bersambung` within 3 s; screenshot at width 520 has no horizontal scroll (`scrollWidth <= clientWidth`).
- [ ] **Step 2–4:** fail → implement → pass.
- [ ] **Step 5:** Commit `feat(dock): operator panel`.

### Task 5: PowerPoint controller + tray app

**Files:**
- Create: `src/SlideBridge/SlideBridge.csproj` (net8.0-windows, WinForms, `OutputType WinExe`, icon), `src/SlideBridge/Program.cs`, `src/SlideBridge/TrayApp.cs`, `src/SlideBridge/PowerPointController.cs`, `src/SlideBridge/StaDispatcher.cs`, `src/SlideBridge/icon.ico`

**Interfaces:**
- Consumes: `IPresentationController`, `SlideHub`, `BridgeServer`.
- `PowerPointController : IPresentationController` — every COM call marshalled through `StaDispatcher.Invoke<T>(Func<T>)` (one dedicated STA thread). Get app via `Marshal.GetActiveObject`-equivalent for .NET 8 (`[DllImport("oleaut32")] GetActiveObject` with CLSID from `CLSIDFromProgID("PowerPoint.Application")`); never launch PowerPoint itself. No app / `Presentations.Count==0` → state with `Error="Tiada presentation dibuka dalam PowerPoint"`. Presentation = `ActivePresentation`. Running = `SlideShowWindows.Count>0`; Live = `SlideShowWindow.View.CurrentShowPosition`; Black = `View.State==3`. Start: `SlideShowSettings.ShowType=2; .Run()` then set window `Width/Height` to 960x540 points (=1280x720 px at 96 dpi). Show n: start if not running, `View.GotoSlide(n)`. Next/Prev: `View.Next()/Previous()`. Black: `View.State = State==3 ? 1 : 3`. Stop: `View.Exit()`. ExportThumb: `Slides(n).Export(path,"PNG",w,h)`. Notes: `Slides(n).NotesPage.Shapes.Placeholders(2).TextFrame.TextRange.Text`, null on failure. Release COM objects not needed (late-bound, GC) but catch `COMException` with `RPC_E_CALL_REJECTED` (0x80010001) → retry up to 3× 100 ms.
- `TrayApp`: NotifyIcon "SlideBridge" with menu: `Buka panel` (opens dock URL in browser), `Salin URL dock`, `Mula bersama Windows` (HKCU Run toggle), `Keluar`. Start server; `IOException` → balloon "Port 8765 sedang digunakan" and exit code 2. Log to `%LocalAppData%\SlideBridge\log.txt`. Single instance via named mutex.
- [ ] **Step 1:** Build-only verification in CI (cannot run PowerPoint). Add `--selftest` arg: starts server with `DemoController`, hits `/state`, exits 0 — used by CI smoke test.
- [ ] **Step 2:** Commit `feat(app): PowerPoint controller and tray app`.

### Task 6: CI, installer, README

**Files:**
- Create: `.github/workflows/build.yml`, `installer/SlideBridge.iss`, `README.md`

- CI: on push (all branches) + tags `v*`: ubuntu job runs `dotnet test` and the UI test against demo host; windows job (needs ubuntu) publishes `src/SlideBridge` self-contained single-file win-x64, runs `SlideBridge.exe --selftest`, builds Inno installer `dist/SlideBridge-Setup.exe`, uploads artifact; on tag creates Release with the installer (copy Window Island's workflow pattern).
- Installer: per-user (`PrivilegesRequired=lowest`), `{localappdata}\Programs\SlideBridge`, start-menu shortcut, optional autostart task, launches after install.
- README (Bahasa Melayu): what it is; install; OBS setup steps (Docks → Custom Browser Docks → name `Slideshow`, URL `http://127.0.0.1:8765/dock`; Window Capture → `[POWERPNT.EXE]` slideshow window, method "Windows 10 (1903 and up)"; Application Audio Capture → POWERPNT.EXE); Canva → Share → Download → Microsoft PowerPoint; hotkeys; troubleshooting; manual test checklist for PowerPoint (open pptx, thumbnails appear, preview doesn't change live, SHOW jumps, NEXT runs animation, video plays with sound, BLACK, close PowerPoint → message, reopen → recovers); mockup image.
- [ ] **Step 1:** Push; CI green on both jobs (`windows` smoke `--selftest` exit 0, installer artifact exists).
- [ ] **Step 2:** Commit `ci: build, test, installer; docs: README`.
