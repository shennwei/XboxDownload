using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace XboxDownload.Web;

public static class NetworkHelper
{
    public static string DetectLocalIpv4()
    {
        var addresses = GetLocalIpv4();

        // Prefer the interface that carries a default gateway (the real LAN uplink).
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (!IsUsable(nic)) continue;

            var properties = nic.GetIPProperties();
            var hasGateway = properties.GatewayAddresses.Any(g =>
                g.Address.AddressFamily == AddressFamily.InterNetwork &&
                !g.Address.Equals(IPAddress.Any));

            if (!hasGateway) continue;

            var address = FirstUnicastIpv4(properties);
            if (address != null) return address.ToString();
        }

        return addresses.FirstOrDefault()?.ToString() ?? "";
    }

    public static IReadOnlyList<IPAddress> GetLocalIpv4()
    {
        var result = new List<IPAddress>();

        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (!IsUsable(nic)) continue;

            foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
            {
                var address = unicast.Address;
                if (address.AddressFamily != AddressFamily.InterNetwork) continue;
                if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any)) continue;
                if (IsLinkLocal(address)) continue;
                if (result.Any(x => x.Equals(address))) continue;
                result.Add(address);
            }
        }

        return result;
    }

    public static string ResolveRedirectIp(AppConfig config)
    {
        var configured = config.Accelerate.RedirectIp.Trim();
        if (configured.Length > 0) return configured;
        return DetectLocalIpv4();
    }

    private static bool IsUsable(NetworkInterface nic) =>
        nic.OperationalStatus == OperationalStatus.Up &&
        nic.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
        nic.NetworkInterfaceType != NetworkInterfaceType.Tunnel;

    private static IPAddress? FirstUnicastIpv4(IPInterfaceProperties properties) =>
        properties.UnicastAddresses
            .Select(x => x.Address)
            .FirstOrDefault(x =>
                x.AddressFamily == AddressFamily.InterNetwork &&
                !IPAddress.IsLoopback(x) &&
                !x.Equals(IPAddress.Any) &&
                !IsLinkLocal(x));

    private static bool IsLinkLocal(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes.Length == 4 && bytes[0] == 169 && bytes[1] == 254;
    }
}
