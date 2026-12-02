using System.Net;
using QRCoder;

namespace SlideBridge.Core;

/// <summary>Page shown on this PC: QR code for the phone remote and the OBS WebSocket settings.</summary>
internal static class PairPage
{
    public static string Render(BridgeOptions opt, bool saved)
    {
        string E(string s) => WebUtility.HtmlEncode(s);
        var ips = RemoteAccess.LanAddresses();
        string body;
        if (!opt.AllowLan || string.IsNullOrEmpty(opt.RemoteToken))
        {
            body = "<div class=warn>Remote telefon sedang <b>dimatikan</b>. Klik kanan ikon SlideBridge di tray &rarr; tandakan <b>Remote telefon (WiFi)</b>.</div>";
        }
        else if (ips.Count == 0)
        {
            body = "<div class=warn>PC ini tidak bersambung ke mana-mana WiFi/network. Sambung ke WiFi yang sama dengan telefon, kemudian muat semula halaman ini.</div>";
        }
        else
        {
            var urls = ips.Select(ip => $"http://{ip}:{opt.Port}/remote?k={opt.RemoteToken}").ToList();
            var png = PngByteQRCodeHelper.GetQRCode(urls[0], QRCodeGenerator.ECCLevel.M, 8);
            var others = urls.Count > 1
                ? "<p class=dim>Kalau tak dapat sambung, cuba alamat lain:<br>" + string.Join("<br>", urls.Skip(1).Select(u => $"<code>{E(u)}</code>")) + "</p>"
                : "";
            body = $"""
                <div class=qr><img alt="QR" src="data:image/png;base64,{Convert.ToBase64String(png)}"></div>
                <ol>
                  <li>Pastikan telefon guna <b>WiFi yang sama</b> dengan PC ini.</li>
                  <li>Buka kamera telefon, imbas QR code ini, buka link.</li>
                  <li>Chrome: menu &#8942; &rarr; <b>Add to Home screen</b>. iPhone Safari: <b>Share</b> &rarr; <b>Add to Home Screen</b>.</li>
                </ol>
                <p class=dim>Alamat: <code>{E(urls[0])}</code></p>
                {others}
                <p class=dim>Tak boleh sambung? Benarkan SlideBridge dalam Windows Firewall (Private network), dan pastikan WiFi PC ditetapkan sebagai <b>Private</b>.</p>
                """;
        }

        var obs = opt.GetObsSettings?.Invoke() ?? new ObsSettings(4455, "");
        var status = opt.Audio?.Current ?? AudioState.Off;
        string statusHtml = status.Connected
            ? $"<span class=ok>&#9679; OBS bersambung ({status.Inputs.Count} sumber audio)</span>"
            : $"<span class=bad>&#9679; {E(status.Error ?? "OBS belum disambungkan")}</span>";
        return $$"""
            <!doctype html><html lang=ms><head><meta charset=utf-8><meta name=viewport content="width=device-width, initial-scale=1">
            <title>Remote telefon</title>
            <style>
              body{margin:0;background:#272a33;color:#e6e6e6;font:15px/1.5 "Segoe UI",system-ui,sans-serif}
              main{max-width:720px;margin:0 auto;padding:20px}
              h1{font-size:22px} h2{font-size:17px;margin-top:28px}
              .qr{background:#fff;display:inline-block;padding:12px;border-radius:10px}
              .qr img{display:block;width:260px;height:260px;image-rendering:pixelated}
              code{background:#1b1d23;padding:1px 5px;border-radius:4px;word-break:break-all}
              .dim{color:#9aa0aa;font-size:13px} .warn{background:#3a2a1a;border:1px solid #f3a712;border-radius:6px;padding:12px}
              .ok{color:#3ddc84} .bad{color:#f3a712}
              label{display:block;margin:10px 0 4px} input{background:#1b1d23;color:#fff;border:1px solid #555;border-radius:5px;padding:8px;font-size:15px;width:260px}
              button{margin-top:12px;background:#e5243b;color:#fff;border:0;border-radius:6px;padding:10px 18px;font-weight:700;font-size:15px}
              .saved{color:#3ddc84}
            </style></head><body><main>
            <h1>Remote telefon</h1>
            {{body}}
            <h2>Volume OBS (pilihan)</h2>
            <p>{{statusHtml}}</p>
            <ol class=dim>
              <li>Dalam OBS: <b>Tools &rarr; WebSocket Server Settings</b>.</li>
              <li>Tandakan <b>Enable WebSocket server</b>. Klik <b>Show Connect Info</b> untuk lihat Server Port dan Password.</li>
              <li>Masukkan di bawah dan tekan Simpan.</li>
            </ol>
            <form method=post action="/obs/settings">
              <label>Server Port</label><input name=port inputmode=numeric value="{{obs.Port}}">
              <label>Server Password</label><input name=password type=password value="{{E(obs.Password)}}" autocomplete=off>
              <br><button type=submit>Simpan &amp; sambung</button> {{(saved ? "<span class=saved>Disimpan.</span>" : "")}}
            </form>
            </main></body></html>
            """;
    }
}
