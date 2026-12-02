using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using SlideBridge.Core;

namespace SlideBridge;

/// <summary>Per-user settings in HKCU\Software\SlideBridge. The OBS password is encrypted for this Windows user (DPAPI).</summary>
static class Settings
{
    const string Key = @"Software\SlideBridge";

    /// <summary>The phone remote's secret, created once and kept so a phone that was paired stays paired.</summary>
    public static string RemoteToken()
    {
        using var k = Registry.CurrentUser.CreateSubKey(Key);
        if (k.GetValue("RemoteToken") is string t && t.Length >= 20) return t;
        t = RemoteAccess.NewToken();
        k.SetValue("RemoteToken", t);
        return t;
    }

    public static ObsSettings? LoadObs()
    {
        using var k = Registry.CurrentUser.OpenSubKey(Key);
        int port = k?.GetValue("ObsPort") as int? ?? 4455;
        string password = "";
        if (k?.GetValue("ObsPassword") is byte[] enc)
        {
            try { password = Encoding.UTF8.GetString(ProtectedData.Unprotect(enc, null, DataProtectionScope.CurrentUser)); }
            catch { }
        }
        return new ObsSettings(port, password);
    }

    public static void SaveObs(ObsSettings s)
    {
        using var k = Registry.CurrentUser.CreateSubKey(Key);
        k.SetValue("ObsPort", s.Port, RegistryValueKind.DWord);
        k.SetValue("ObsPassword", ProtectedData.Protect(Encoding.UTF8.GetBytes(s.Password), null, DataProtectionScope.CurrentUser), RegistryValueKind.Binary);
    }
}
