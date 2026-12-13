using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Metriquee.Shared.Hosting;

/// <summary>
///     Which proxies may set <c>X-Forwarded-For</c>/<c>-Proto</c>/<c>-Host</c>. Trusted by default: loopback and
///     the networks this container is attached to (the Docker network the bundled nginx shares with it).
///     <c>TrustedProxies</c> (env <c>TRUSTED_PROXIES</c>: IPs or CIDRs, comma- or space-separated) adds more,
///     e.g. a reverse proxy on another host. Headers from any other sender are ignored, so a client cannot
///     fake its IP (rate limits) or scheme (Secure cookies). Each API applies this list to its
///     <c>ForwardedHeadersOptions</c>.
/// </summary>
public static class TrustedProxies
{
    public const string ConfigKey = "TrustedProxies";

    /// <summary>Loopback, the given local networks, and every IP or CIDR listed in <paramref name="extra" />.</summary>
    public static IReadOnlyList<System.Net.IPNetwork> Build(string? extra, IEnumerable<System.Net.IPNetwork> local)
    {
        var list = new List<System.Net.IPNetwork>
        {
            System.Net.IPNetwork.Parse("127.0.0.0/8"),
            System.Net.IPNetwork.Parse("::1/128")
        };
        list.AddRange(local);

        foreach (var item in (extra ?? "").Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (System.Net.IPNetwork.TryParse(item, out var network)) list.Add(network);
            else if (IPAddress.TryParse(item, out var ip))
                list.Add(new System.Net.IPNetwork(ip, ip.AddressFamily == AddressFamily.InterNetwork ? 32 : 128));
            else throw new FormatException($"TRUSTED_PROXIES entry '{item}' is not an IP address or CIDR.");
        }

        return list.Distinct().ToList();
    }

    /// <summary>The trusted networks for this process: loopback, its own networks and the configured extras.</summary>
    public static IReadOnlyList<System.Net.IPNetwork> ForThisHost(string? extra) => Build(extra, LocalNetworks());

    private static IEnumerable<System.Net.IPNetwork> LocalNetworks()
    {
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                continue;
            foreach (var address in nic.GetIPProperties().UnicastAddresses)
            {
                var ip = address.Address;
                if (ip.IsIPv6LinkLocal || address.PrefixLength <= 0) continue;
                var network = MaskTo(ip, address.PrefixLength);
                if (network is not null) yield return network.Value;
            }
        }
    }

    private static System.Net.IPNetwork? MaskTo(IPAddress ip, int prefix)
    {
        var bytes = ip.GetAddressBytes();
        if (prefix > bytes.Length * 8) return null;
        for (var i = 0; i < bytes.Length; i++)
        {
            var keep = Math.Clamp(prefix - i * 8, 0, 8);
            bytes[i] &= (byte)(0xFF << (8 - keep));
        }

        return new System.Net.IPNetwork(new IPAddress(bytes), prefix);
    }
}
