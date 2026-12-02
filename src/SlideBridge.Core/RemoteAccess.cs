using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace SlideBridge.Core;

/// <summary>
/// Who may use the server. This PC (loopback) always may; a phone on the Wi-Fi only when remote
/// access is on and it presents the secret token from the QR code (as ?k= once, then a cookie).
/// </summary>
public static class RemoteAccess
{
    public const string CookieName = "sb_k";

    public static bool Allow(IPAddress? remote, string? token, string? expected, bool allowLan)
    {
        if (remote != null && IPAddress.IsLoopback(remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote)) return true;
        if (!allowLan || string.IsNullOrEmpty(expected) || string.IsNullOrEmpty(token)) return false;
        return CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(token), System.Text.Encoding.UTF8.GetBytes(expected));
    }

    /// <summary>The Host header must be an IP address or localhost. A domain name means a website
    /// has pointed its name at this PC (DNS rebinding) to reach the server from a browser.</summary>
    public static bool HostAllowed(string? host)
    {
        if (string.IsNullOrEmpty(host)) return false;
        string h = host;
        if (h.StartsWith('['))
        {
            int end = h.IndexOf(']');
            if (end < 0) return false;
            h = h[1..end];
        }
        else
        {
            int colon = h.LastIndexOf(':');
            if (colon >= 0) h = h[..colon];
        }
        return h.Equals("localhost", StringComparison.OrdinalIgnoreCase) || IPAddress.TryParse(h, out _);
    }

    public static string NewToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(18)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    /// <summary>This PC's IPv4 addresses on active networks, private (home/office Wi-Fi) ranges first.</summary>
    public static IReadOnlyList<IPAddress> LanAddresses()
    {
        var list = new List<(IPAddress ip, int rank)>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var props = ni.GetIPProperties();
                bool hasGateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                foreach (var ua in props.UnicastAddresses)
                {
                    var ip = ua.Address;
                    if (ip.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(ip)) continue;
                    var b = ip.GetAddressBytes();
                    if (b[0] == 169 && b[1] == 254) continue; // no DHCP answer
                    bool priv = b[0] == 192 && b[1] == 168 || b[0] == 10 || b[0] == 172 && b[1] >= 16 && b[1] <= 31;
                    list.Add((ip, (priv ? 0 : 2) + (hasGateway ? 0 : 1)));
                }
            }
        }
        catch { }
        return list.OrderBy(x => x.rank).Select(x => x.ip).Distinct().ToList();
    }
}
