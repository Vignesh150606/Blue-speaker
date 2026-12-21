using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace BlueSpeaker.Core;

/// <summary>Finds the addresses a phone could use to reach this laptop, most likely first.</summary>
public static class NetworkAddresses
{
    static readonly string[] VirtualHints = ["virtual", "hyper-v", "vmware", "virtualbox", "wsl", "tap-", "wintun", "vpn", "wireguard"];

    public sealed record Local(IPAddress Address, IPAddress Broadcast, int Rank);

    public static List<Local> Find()
    {
        var found = new List<Local>();
        foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up ||
                nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;

            IPInterfaceProperties ip = nic.GetIPProperties();
            string label = nic.Name + " " + nic.Description;
            bool isVirtual = VirtualHints.Any(h => label.Contains(h, StringComparison.OrdinalIgnoreCase));
            bool hasGateway = ip.GatewayAddresses.Any(g =>
                g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));

            foreach (UnicastIPAddressInformation u in ip.UnicastAddresses)
            {
                if (u.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                byte[] address = u.Address.GetAddressBytes(), mask = u.IPv4Mask.GetAddressBytes();
                if (address[0] == 169 && address[1] == 254) continue; // no network handed out an address
                byte[] broadcast = [.. address.Select((b, i) => (byte)(b | ~mask[i]))];
                // A phone hotspot or USB link always has a gateway: the phone itself.
                found.Add(new(u.Address, new IPAddress(broadcast), isVirtual ? 2 : hasGateway ? 0 : 1));
            }
        }
        return [.. found.OrderBy(l => l.Rank)];
    }
}
