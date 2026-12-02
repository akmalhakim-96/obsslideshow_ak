# OBS Slideshow — SlideBridge

Panel dalam OBS untuk operator: **tengok slide dulu (PREVIEW), baru hantar ke LIVE**.
Slide PowerPoint (dan Canva melalui PowerPoint) main dengan **animasi dan video penuh**, sebab yang ditangkap OBS ialah slideshow PowerPoint sebenar.

![Panel OBS](docs/mockup-panel-obs.png)

## Cara ia berfungsi

```
[PowerPoint]  <-- kawal -->  [SlideBridge (tray)]  <-- 127.0.0.1:8765 -->  [Panel dalam OBS]
     |
     +-- tetingkap slideshow --> OBS Window Capture (gambar) + Application Audio Capture (bunyi)
```

- **SlideBridge** ialah app kecil di system tray Windows. Ia kawal PowerPoint yang sedang dibuka.
- **Panel** ialah Custom Browser Dock dalam OBS.
- Klik thumbnail = **preview sahaja**, penonton tak nampak apa-apa berubah.
- **SHOW ▶ LIVE** = PowerPoint lompat ke slide itu, dan animasi atau video terus main.

## Keperluan

- Windows 10/11
- Microsoft PowerPoint desktop (Office 2016 / 2019 / 2021 / 365). PowerPoint Online tak boleh digunakan.
- OBS Studio 28 atau lebih baru

## Pasang

1. Muat turun `SlideBridge-Setup.exe` dari [Releases](https://github.com/akmalhakim-96/obsslideshow_ak/releases/latest).
2. Jalankan installer. Tak perlu admin.
3. Ikon SlideBridge akan keluar di system tray (tepi jam).

## Setup dalam OBS (sekali sahaja)

1. **Tambah panel**
   - OBS → menu **Docks → Custom Browser Docks…**
   - Dock Name: `Slideshow`, URL: `http://127.0.0.1:8765/dock`, tekan **Apply**.
   - Seret panel tu ke mana-mana tempat dalam OBS.
2. **Mulakan slideshow sekali** supaya tetingkapnya wujud. Buka fail `.pptx` dalam PowerPoint, kemudian tekan **MULA SLIDESHOW** dalam panel.
3. **Tangkap gambar slide**
   - Dalam scene, tambah **Window Capture**.
   - Window: `[POWERPNT.EXE]: PowerPoint Slide Show - …`
   - Capture Method: **Windows 10 (1903 and up)**.
   - Tick **Client area**. Kalau perlu, guna Transform → Fit to screen (Ctrl+F).
4. **Tangkap bunyi video dalam slide**
   - Tambah **Application Audio Capture (BETA)**.
   - Window: `[POWERPNT.EXE]`.

Slideshow dibuka sebagai **tetingkap kecil tanpa bingkai yang mengandungi slide sahaja** (tiada bar, tiada butang), di penjuru kiri atas skrin, supaya skrin operator tak tertutup. Window Capture hanya nampak slide. Tekan **Ctrl+F** sekali pada source itu dalam OBS supaya slide penuh ke skrin OBS. Tetingkap itu boleh berada di belakang tetingkap lain, asalkan tidak di-minimize.

Kalau slideshow masih keluar skrin penuh dan tutup skrin awak: klik kanan ikon SlideBridge, buang tanda **Slideshow tanpa bingkai**, kemudian tekan HENTI dan MULA semula. Mod ni guna tetingkap biasa PowerPoint, dan awak perlu crop bar bawah dalam OBS (Filters, kemudian Crop/Pad).

## Slide dari Canva

Dalam Canva, pergi ke **Share → Download → Microsoft PowerPoint (.pptx)**, kemudian buka fail tu dalam PowerPoint.
Kebanyakan animasi dan video akan ikut sekali. Ada sesetengah efek khas Canva yang mungkin berubah, jadi semak slide tu sekali sebelum live.

## Guna semasa live

| Butang / kekunci | Fungsi |
|---|---|
| Klik thumbnail, `↑` `↓` | Pilih slide untuk PREVIEW (live tak berubah) |
| **SHOW ▶ LIVE**, `Enter` | Hantar slide preview ke live; preview terus lompat ke slide seterusnya |
| **NEXT ▶**, `→`, `Space` | Animasi atau slide seterusnya (sama macam klik dalam PowerPoint) |
| **◀ PREV**, `←` | Langkah sebelum |
| **BLACK**, `B` | Skrin hitam (tekan sekali lagi untuk kembali) |
| **MULA / HENTI SLIDESHOW** | Buka atau tutup tetingkap slideshow |

Untuk guna kekunci, klik dulu di dalam panel supaya panel aktif.

### Remote telefon (Android / iPhone)

Kawal slide dan volume OBS dari telefon. Tak perlu install app.

1. Klik kanan ikon SlideBridge di tray, kemudian tandakan **Remote telefon (WiFi)**. Halaman yang ada **QR code** akan terbuka di PC.
   - Kalau Windows tanya kebenaran firewall, tandakan **Private networks** dan tekan **Allow access**.
2. Pastikan telefon guna **WiFi yang sama** dengan PC.
3. Imbas QR code dengan kamera telefon, kemudian buka link tu.
4. (Pilihan) Tambah ke skrin utama telefon. Di Chrome: menu ⋮ → **Add to Home screen**. Di Safari: **Share** → **Add to Home Screen**.

Dalam telefon ada dua tab:
- **Slide:** gambar slide LIVE, dengan **3 slide seterusnya** (NEXT 1, 2, 3) di bawahnya. Ada butang besar **PREV / NEXT**, **BLACK**, **MULA/HENTI**, dan grid slide. **Double-tap** mana-mana slide untuk terus live. Atau tap sekali untuk pilih, kemudian tekan **SHOW slide n ▶ LIVE**. Kalau ada lebih dari satu fail dibuka, pilihan fail keluar di atas.
- **Volume cepat:** di bahagian atas tab Slide ada satu slider volume. Pilih sumber audio dalam dropdown 🔊. Pilihan tu disimpan dalam telefon.
- **Volume OBS:** slider dan butang 🔇 untuk setiap sumber audio dalam OBS. Untuk susun semula, tekan dan tahan **☰** di kiri, kemudian seret ke atas atau ke bawah. Susunan disimpan dalam telefon tersebut. Sumber yang **sedang keluar di OBS** (Desktop Audio, Mic, dan media dalam scene yang sedang live) dipaparkan di bahagian **🔴 LIVE SEKARANG** di atas. Yang lain dipaparkan di bahagian **LAIN-LAIN** di bawah. Tekan **👁 Sembunyi** untuk sorokkan sumber yang tak perlu. Sumber tu akan masuk ke bahagian **TERSEMBUNYI** di bawah sekali, dan awak boleh tekan **Tunjuk** di situ untuk keluarkan semula.

**Untuk volume OBS (sekali sahaja):**
1. Dalam OBS, buka **Tools → WebSocket Server Settings**, tandakan **Enable WebSocket server**, kemudian klik **Show Connect Info**.
2. Klik kanan ikon SlideBridge dan pilih **QR code telefon & tetapan OBS…**.
3. Masukkan **Server Port** dan **Server Password**, kemudian tekan **Simpan & sambung**.

Keselamatan: QR code mengandungi kod rahsia. Telefon lain dalam WiFi yang sama tak boleh kawal slide tanpa kod tu. Halaman QR dan tetapan OBS hanya boleh dibuka di PC ini sendiri.

### Video dalam slide

- Video PowerPoint hanya main lancar bila **tetingkap slideshow aktif**. Sebab tu, bila awak tekan SHOW, NEXT atau PREV (dari panel atau pointer), SlideBridge akan aktifkan tetingkap slideshow dulu. Fokus kekunci ikut beralih ke slideshow. Butang panel dan pointer tetap berfungsi, dan kekunci anak panah juga terus berfungsi dalam slideshow.
- Tetingkap slideshow (slide sahaja) diletakkan di **monitor utama**, supaya ia tak muncul di skrin penonton atau projector. Kalau awak nak ia di monitor kedua, klik kanan ikon tray dan tandakan **Letak slideshow di monitor kedua**.
- Untuk matikan ciri ni: klik kanan ikon tray dan buang tanda **Aktifkan slideshow bila tukar slide**.
- Thumbnail dijana semasa slideshow belum berjalan. Untuk fail yang ada banyak slide, tunggu sekitar 1 minit selepas buka fail sebelum tekan MULA.

### Dua fail atau lebih

- Di atas panel ada **Fail: [nama fail ▼]** yang menyenaraikan semua fail `.pptx` yang dibuka dalam PowerPoint.
- Pilih fail lain untuk **preview** slide-slidenya. Fail yang sedang live tak berubah, dan kotak LIVE tunjuk nama fail tersebut.
- Tekan **SHOW** untuk hantar slide dari fail yang dipilih ke live. Slideshow fail lama ditutup secara automatik.
- **NEXT / PREV / BLACK** dan pointer sentiasa kawal fail yang sedang live.
- **↻ Refresh** baca semula senarai fail dan jana semula thumbnail. Guna butang ini selepas tutup atau buka fail, atau selepas edit slide.
- OBS Window Capture: dalam Properties, pastikan **Window Match Priority** = *Match title, otherwise find window of same type*. Itu tetapan asal OBS, dan ia membolehkan OBS ikut slideshow fail baru.

### Pointer / clicker USB

Cucuk dongle USB pointer. Bila slideshow sedang berjalan, butang **next** pointer = NEXT, butang **back** = PREV,
**walaupun OBS atau tetingkap lain yang aktif**. Tak perlu setup apa-apa.

- Pointer kebanyakannya hantar kekunci Page Down / Page Up. SlideBridge tangkap kekunci ini **hanya semasa slideshow berjalan**, jadi bila tiada slideshow, Page Up/Down di app lain berfungsi seperti biasa.
- Nak matikan: klik kanan ikon SlideBridge di tray, kemudian buang tanda **Kawal dengan pointer/clicker**.
- Kalau pointer awak tak gerakkan slide, mungkin ia hantar kekunci lain (contohnya anak panah). Beritahu jenama atau model pointer tu.
Bingkai **merah** = slide LIVE, bingkai **hijau** = slide PREVIEW.

Thumbnail akan dikemas kini sendiri bila fail `.pptx` disimpan (Ctrl+S).

## Masalah biasa

| Masalah | Penyelesaian |
|---|---|
| Panel tulis "Terputus" | SlideBridge tak berjalan. Buka SlideBridge dari Start Menu. |
| "PowerPoint belum dibuka" | Buka fail `.pptx` dalam PowerPoint desktop (bukan PowerPoint dalam browser). |
| "PowerPoint terbuka tetapi SlideBridge tidak dapat sambung" | Jangan buka PowerPoint atau SlideBridge dengan "Run as administrator". Tutup PowerPoint, buka semula, dan tunggu 5 saat. |
| "PowerPoint tidak menjawab" / "tidak dapat sambung ke PowerPoint" | Tutup tetingkap dialog dalam PowerPoint. Pastikan PowerPoint, OBS dan SlideBridge **tidak** dibuka dengan "Run as administrator". Tutup PowerPoint, buka semula, kemudian tekan ↻ Refresh. |
| "PowerPoint sedang sibuk" | Tutup dialog yang terbuka dalam PowerPoint (Save As, Print, dan lain-lain). |
| "Port 8765 sedang digunakan" | Ada app lain guna port 8765. Tutup app tu, atau restart PC. |
| Video slide tiada bunyi di stream | Tambah Application Audio Capture untuk `POWERPNT.EXE`. |
| Window Capture hitam | Tukar Capture Method ke **Windows 10 (1903 and up)**. |

Log disimpan di `%LocalAppData%\SlideBridge\log.txt`.

## Senarai semak ujian (dengan PowerPoint sebenar)

- [ ] Buka `.pptx` → panel tunjuk semua thumbnail dan nama fail
- [ ] Klik thumbnail → PREVIEW berubah, slideshow / stream **tak** berubah
- [ ] SHOW → slideshow lompat ke slide itu, bingkai merah pindah
- [ ] NEXT pada slide beranimasi → animasi main satu demi satu
- [ ] Slide ada video → video main dan bunyi masuk OBS
- [ ] BLACK → skrin hitam, tekan lagi → kembali
- [ ] Tutup PowerPoint → panel tunjuk mesej; buka semula → panel pulih sendiri
- [ ] Fail Canva (.pptx) → animasi utama masih ada

---

## Untuk developer

```
src/SlideBridge.Core   server HTTP/WebSocket, state, panel (wwwroot/dock.html), DemoController   (net8.0)
src/SlideBridge        app tray Windows + PowerPointController (COM)                              (net8.0-windows)
src/SlideBridge.Demo   server dengan slide palsu untuk cuba panel tanpa PowerPoint                (net8.0)
tests/                 xUnit (Core) + ujian UI Playwright (tests/ui/dock.test.js)
```

- Cuba panel tanpa PowerPoint: `dotnet run --project src/SlideBridge.Demo`, kemudian buka `http://127.0.0.1:8765/dock`.
- Ujian: `dotnet test tests/SlideBridge.Tests`, kemudian `dotnet build src/SlideBridge.Demo && node tests/ui/dock.test.js`.
- Keluaran baru: tukar `<Version>` dalam `src/SlideBridge/SlideBridge.csproj`, kemudian jalankan workflow **Build SlideBridge** secara manual (Actions → Run workflow) atau push tag `v1.0.1`. GitHub Actions akan bina `SlideBridge-Setup.exe` dan cipta Release.

Protokol WebSocket (`/ws`):
- Server → panel: `{"type":"state","presentation":"x.pptx","slideCount":12,"liveSlide":3,"running":true,"black":false,"thumbVersion":"…","error":null}`
- Panel → server: `{"cmd":"show","slide":5}`, `{"cmd":"next"}`, `prev`, `black`, `start`, `stop`, `refresh`
