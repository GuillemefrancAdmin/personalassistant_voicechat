using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace PersonalAssistant.VoiceChat.Browser;

/// <summary>Which addresses the assistant's browser may reach: public http(s) hosts only. Loopback, private,
/// link-local, carrier-grade NAT, multicast and IPv6 local addresses are refused, and so are "localhost" and dotless
/// names (local network hosts such as <c>localaitools</c>). Host names are resolved, and every address must be public.</summary>
public sealed class NetworkGuard(Func<string, CancellationToken, Task<IPAddress[]>>? resolve = null)
{
    private readonly Func<string, CancellationToken, Task<IPAddress[]>> _resolve =
        resolve ?? ((host, ct) => Dns.GetHostAddressesAsync(host, ct));
    private readonly ConcurrentDictionary<string, bool> _hosts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Null when <paramref name="url"/> may be opened, otherwise why not.</summary>
    public async Task<string?> CheckAsync(Uri url, CancellationToken ct)
    {
        if (url.Scheme is not ("http" or "https")) return $"adresse refusée ({url.Scheme})";
        var host = url.IdnHost.Trim('[', ']');
        if (host.Length == 0) return "adresse sans hôte";
        if (_hosts.TryGetValue(host, out var known)) return known ? null : "adresse locale refusée";
        var ok = await IsPublicHostAsync(host, ct).ConfigureAwait(false);
        _hosts[host] = ok;
        return ok ? null : "adresse locale refusée";
    }

    private async Task<bool> IsPublicHostAsync(string host, CancellationToken ct)
    {
        if (IPAddress.TryParse(host, out var ip)) return IsPublic(ip);
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".lan", StringComparison.OrdinalIgnoreCase) || !host.Contains('.'))
            return false;
        try
        {
            var addresses = await _resolve(host, ct).ConfigureAwait(false);
            return addresses.Length > 0 && addresses.All(IsPublic);
        }
        catch (SocketException)
        {
            return false;
        }
    }

    /// <summary>True for a globally routable unicast address.</summary>
    public static bool IsPublic(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return !(b[0] == 0 || b[0] == 10 || b[0] == 127 || b[0] >= 224                      // this network, private, loopback, multicast/reserved
                     || (b[0] == 169 && b[1] == 254)                                              // link-local
                     || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)                                 // private
                     || (b[0] == 192 && b[1] == 168)                                              // private
                     || (b[0] == 100 && b[1] >= 64 && b[1] <= 127)                                // carrier-grade NAT
                     || (b[0] == 192 && b[1] == 0 && b[2] == 0)                                   // IETF protocol assignments
                     || (b[0] == 198 && (b[1] == 18 || b[1] == 19)));                             // benchmarking
        }
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (IPAddress.IPv6Loopback.Equals(ip) || IPAddress.IPv6None.Equals(ip)) return false;
            var b = ip.GetAddressBytes();
            return !((b[0] & 0xFE) == 0xFC                                                       // unique local fc00::/7
                     || (b[0] == 0xFE && (b[1] & 0xC0) == 0x80)                                   // link-local fe80::/10
                     || (b[0] == 0xFE && (b[1] & 0xC0) == 0xC0)                                   // site-local fec0::/10
                     || b[0] == 0xFF);                                                            // multicast
        }
        return false;
    }
}
