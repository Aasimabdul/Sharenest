using System;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace ShareNest
{
    /// <summary>Discovers a reachable, local IPv4 address for LAN clients.</summary>
    public static class ShareAddress
    {
        public static string Resolve(string lanIpv4)
        {
            if (IsUsableLanIpv4(lanIpv4)) return lanIpv4;
            return DiscoverLanIpv4();
        }

        public static string BuildShareUrl(string lanIpv4, int port = 4450, string shareName = "ShareNest")
        {
            string ip = Resolve(lanIpv4);
            if (string.IsNullOrEmpty(ip)) return null;
            return "smb://" + ip + ":" + port + "/" + Uri.EscapeDataString(shareName ?? "ShareNest");
        }

        public static string DiscoverLanIpv4()
        {
            string bestAddress = null;
            int bestScore = int.MinValue;
            NetworkInterface[] interfaces;
            try { interfaces = NetworkInterface.GetAllNetworkInterfaces(); }
            catch { return null; }

            foreach (NetworkInterface ni in interfaces)
            {
                if (ni.OperationalStatus != OperationalStatus.Up
                    || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback
                    || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel
                    || IsVpnOrCellular(ni.Name))
                    continue;

                int interfaceScore = InterfaceScore(ni);
                try
                {
                    foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        IPAddress address = ua.Address;
                        if (!IsUsableLanIpv4(address)) continue;
                        int score = interfaceScore + (IsRfc1918(address.ToString()) ? 1000 : 0);
                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestAddress = address.ToString();
                        }
                    }
                }
                catch { }
            }

            return bestAddress;
        }

        public static bool IsUsableLanIpv4(string value)
        {
            return IPAddress.TryParse(value, out IPAddress address) && IsUsableLanIpv4(address);
        }

        private static bool IsUsableLanIpv4(IPAddress address)
        {
            if (address == null || address.AddressFamily != AddressFamily.InterNetwork
                || IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any))
                return false;
            byte[] b = address.GetAddressBytes();
            if (b[0] == 0 || b[0] == 127 || b[0] >= 224) return false;
            if (b[0] == 169 && b[1] == 254) return false;
            return true;
        }

        public static bool IsRfc1918(string ip)
        {
            if (!IPAddress.TryParse(ip, out IPAddress address)
                || address.AddressFamily != AddressFamily.InterNetwork) return false;
            byte[] b = address.GetAddressBytes();
            return b[0] == 10
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 168);
        }

        private static int InterfaceScore(NetworkInterface ni)
        {
            string name = (ni.Name ?? string.Empty).ToLowerInvariant();
            int score = ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? 300 : 0;
            if (name.Contains("wlan") || name.Contains("wifi")) score += 500;
            if (name.Contains("ap") || name.Contains("softap") || name.Contains("hotspot")) score += 650;
            if (name.Contains("p2p")) score += 250;
            if (name.Contains("eth")) score += 100;
            return score;
        }

        private static bool IsVpnOrCellular(string name)
        {
            string n = (name ?? string.Empty).ToLowerInvariant();
            return n.StartsWith("tun") || n.StartsWith("tap") || n.StartsWith("ppp")
                || n.StartsWith("rmnet") || n.StartsWith("ccmni") || n.StartsWith("pdp")
                || n.StartsWith("clat") || n.StartsWith("vpn");
        }
    }
}
