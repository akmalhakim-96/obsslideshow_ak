# OBS Slideshow (obsslideshow_ak) — Design

## Intent / kenapa

Operator OBS perlu **nampak slide dulu (preview), baru SHOW ke live**. Slide datang dari PowerPoint dan Canva, dan
selalunya ada **animasi dan video**, jadi gambar statik/PDF tak boleh diterima. Operator OBS sendiri yang tekan slide
(bukan presenter, bukan auto).

## Goals

- Panel dalam OBS (Custom Browser Dock) yang tunjuk thumbnail semua slide presentation yang sedang dibuka.
- Klik thumbnail = **preview** (gambar besar + nombor slide + speaker notes). Tiada apa berubah di live.
- **SHOW** = slideshow PowerPoint lompat ke slide itu. OBS tangkap tetingkap slideshow, jadi animasi dan video main betul.
- **NEXT / PREV** = langkah animasi / slide, sama macam klik dalam PowerPoint.
- **BLACK** (skrin hitam) dan **START / STOP** slideshow.
- Status live sentiasa nampak: slide live sekarang (bingkai merah), slide preview (bingkai hijau).
- Hotkey dalam panel: `→`/`Space` NEXT, `←` PREV, `Enter` SHOW preview, `B` BLACK, `↑/↓` gerak preview.
- Slide Canva masuk melalui Canva → Download → Microsoft PowerPoint (.pptx).

## Non-goals

- Kawal Canva secara terus (mod tangkap Canva Present = kerja masa depan).
- PowerPoint Online, Mac, Keynote, Google Slides.
- Edit slide.

## Anti-goals (gagal walaupun "jalan")

- Animasi/video tak main di live.
- Klik thumbnail terus ubah live (preview mesti selamat).
- Slideshow tutup skrin operator (slideshow mesti dalam tetingkap, bukan full screen di monitor utama).

## Constraints

- Windows 10/11 + Microsoft PowerPoint desktop dipasang (COM automation).
- OBS 28+ (Custom Browser Docks + Application Audio Capture).
- Dibina di cloud Linux; ujian sebenar dengan PowerPoint/OBS dibuat oleh pengguna.

## Approaches (dipertimbangkan)

1. **Kawal PowerPoint live melalui helper app + dock OBS** — DIPILIH. Animasi & video asli, boleh lompat ke mana-mana slide, satu cara untuk PowerPoint dan Canva (via PPTX).
2. Export setiap slide ke MP4 — animasi jadi ikut masa bukan klik, kerja export banyak. Ditolak.
3. Tangkap Canva Present terus — tiada thumbnail / lompat slide. Disimpan sebagai mod tambahan masa depan.

## Reka bentuk

```
[PowerPoint]  <--COM-->  [SlideBridge.exe (tray)]  <--HTTP+WebSocket localhost:8765-->  [OBS Custom Browser Dock]
     |                                                                                        (panel operator)
     +-- tetingkap slideshow  -->  OBS Window Capture (video) + Application Audio Capture (bunyi video slide)
```

### SlideBridge (helper, C# .NET 8)

- `SlideBridge.Core` (net8.0, cross-platform): server HTTP/WebSocket, state, protokol, `IPresentationController`,
  `DemoController` (slide palsu untuk ujian tanpa PowerPoint).
- `SlideBridge` (net8.0-windows, WinForms tray): `PowerPointController` guna COM late-binding (`dynamic`,
  tiada PIA), ikon tray (Open dock URL, Copy dock URL, Quit), autostart pilihan.
- Sumber presentation = `ActivePresentation` dalam PowerPoint (pengguna buka fail .pptx macam biasa).
- Thumbnail: `Slide.Export(png, 480x270)` ke cache `%LocalAppData%\SlideBridge\thumbs\<hash>\`, dijana semula bila presentation berubah. Preview besar 1280x720 dijana bila diminta.
- START slideshow: `SlideShowSettings.ShowType = ppShowTypeWindow`, saiz tetingkap ikut nisbah slide (default 1280x720), supaya ia jadi tetingkap biasa yang mudah ditangkap OBS dan tak tutup skrin operator.
- SHOW n: `SlideShowWindow.View.GotoSlide(n)` (mula slideshow dulu jika belum).
- NEXT/PREV: `View.Next()` / `View.Previous()`. BLACK: toggle `View.State` black/running.
- Poll state setiap ~300 ms (nama fail, jumlah slide, slide live, slideshow jalan?) dan push ke semua klien WebSocket bila berubah.
- Semua panggilan COM dalam satu thread STA khusus; ralat COM (PowerPoint sibuk/ditutup) dilapor sebagai status, tak crash.
- Dengar hanya pada `127.0.0.1`.

### Protokol (JSON melalui WebSocket `/ws`)

- Server → panel: `{"type":"state", "presentation":"x.pptx", "slideCount":12, "liveSlide":3, "running":true, "black":false, "thumbVersion":"abc", "error":null}`
- Panel → server: `{"cmd":"show","slide":5}`, `next`, `prev`, `black`, `start`, `stop`, `refresh`.
- HTTP: `GET /dock` (panel), `GET /thumb/{n}?v=`, `GET /preview/{n}?v=`, `GET /notes/{n}`.

### Panel (HTML/JS dalam dock)

- Atas: kotak PREVIEW (besar) + kotak LIVE kecil (thumbnail slide live), butang SHOW (besar, merah), NEXT, PREV, BLACK, START/STOP.
- Bawah: grid thumbnail, nombor slide, tanda LIVE/PREVIEW.
- Status sambungan (hijau/merah) dan mesej bila PowerPoint tiada presentation dibuka.
- Auto-reconnect bila helper restart.

### Pemasangan & dokumentasi

- GitHub Actions (windows-latest): build, ujian, publish self-contained, Inno Setup installer `SlideBridge-Setup.exe`, Release bila push tag.
- README (Bahasa Melayu): pasang, tambah dock di OBS (Docks → Custom Browser Docks → `http://127.0.0.1:8765/dock`),
  tambah Window Capture tetingkap slideshow + Application Audio Capture `POWERPNT.EXE`, cara export Canva ke PPTX.

### Ujian

- Unit test Core: state/diff, parsing arahan, DemoController.
- Ujian panel dengan Playwright terhadap server mod demo (di Linux).
- PowerPointController: tidak boleh diuji di cloud; senarai semak ujian manual dalam README.

## Keputusan saya (boleh dibetulkan)

- Nama helper "SlideBridge", port 8765.
- Slideshow dalam tetingkap (bukan full screen) supaya selamat untuk operator.
- Presentation diambil dari yang sedang dibuka di PowerPoint, bukan pilih fail dalam panel.
- Branch kerja: `ccr-5b85c485-e977xr`.
