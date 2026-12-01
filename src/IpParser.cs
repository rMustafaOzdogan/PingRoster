using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace PingRoster
{
    /// <summary>
    /// Holds the deduplicated IPv4 target addresses and any validation errors
    /// produced while parsing user input.
    /// </summary>
    public sealed class IpParseResult
    {
        public List<IPAddress> Addresses { get; private set; }
        public List<string> Errors { get; private set; }
        public bool ExceededLimit { get; set; }

        public IpParseResult()
        {
            Addresses = new List<IPAddress>();
            Errors = new List<string>();
        }
    }

    /// <summary>
    /// Represents an active local IPv4 network interface and its suggested scan range.
    /// </summary>
    public sealed class LocalSubnetInfo
    {
        public string DisplayName { get; set; }
        public string RangeText { get; set; }
        public string AdapterIp { get; set; }
        public bool HasGateway { get; set; }
    }

    /// <summary>
    /// Parses flexible IPv4 target expressions (single IPs, comma/newline lists,
    /// short/full ranges, CIDR subnets, and trailing wildcards) and detects local subnets.
    /// </summary>
    public static class IpParser
    {
        // Cap scans at /16 (65,536 addresses) to avoid exhausting memory or flooding
        // the network when a user accidentally enters a massive block such as 10.0.0.0/8.
        public const int MaxAddressesPerScan = 65536;

        /// <summary>
        /// Parses raw user input containing one or more IPv4 addresses or ranges.
        /// </summary>
        public static IpParseResult Parse(string input)
        {
            var result = new IpParseResult();
            if (string.IsNullOrWhiteSpace(input))
            {
                return result;
            }

            // Track 32-bit integer representations so duplicate IPs across overlapping
            // ranges are silently deduplicated while preserving insertion order.
            var seen = new HashSet<uint>();
            var primaryChunks = input.Split(new[] { '\r', '\n', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);

            foreach (var rawChunk in primaryChunks)
            {
                var chunk = rawChunk.Trim();
                if (chunk.Length == 0)
                {
                    continue;
                }

                // Keep ranges containing '-' intact even when spaces surround the hyphen
                // (e.g., "192.168.1.1 - 192.168.1.50").
                if (chunk.IndexOf('-') >= 0)
                {
                    ParseToken(chunk, result, seen);
                    if (result.ExceededLimit) return result;
                }
                else
                {
                    // Allow space- or tab-separated IP tokens on the same line.
                    var subTokens = chunk.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    foreach (var sub in subTokens)
                    {
                        ParseToken(sub.Trim(), result, seen);
                        if (result.ExceededLimit) return result;
                    }
                }
            }

            return result;
        }

        private static void ParseToken(string token, IpParseResult result, HashSet<uint> seen)
        {
            if (string.IsNullOrEmpty(token)) return;

            if (token.IndexOf('-') >= 0)
            {
                ParseRange(token, result, seen);
                return;
            }

            if (token.IndexOf('/') >= 0)
            {
                ParseCidr(token, result, seen);
                return;
            }

            if (token.IndexOf('*') >= 0)
            {
                ParseWildcard(token, result, seen);
                return;
            }

            IPAddress singleIp;
            if (!TryParseStrictIpv4(token, out singleIp))
            {
                result.Errors.Add(string.Format("Invalid IP address: '{0}'", token));
                return;
            }

            AddIp(IpToUint32(singleIp), result, seen);
        }

        /// <summary>
        /// Parses either a full IPv4 range ("192.168.1.1-192.168.1.50") or a short
        /// last-octet range ("192.168.1.1-254").
        /// </summary>
        private static void ParseRange(string token, IpParseResult result, HashSet<uint> seen)
        {
            var parts = token.Split('-');
            if (parts.Length != 2)
            {
                result.Errors.Add(string.Format("Invalid IP range: '{0}'", token));
                return;
            }

            var startStr = parts[0].Trim();
            var endStr = parts[1].Trim();

            IPAddress startIp;
            if (!TryParseStrictIpv4(startStr, out startIp))
            {
                result.Errors.Add(string.Format("Invalid start IP address: '{0}'", startStr));
                return;
            }

            uint startVal = IpToUint32(startIp);
            uint endVal;

            // Support compact last-octet notation such as 192.168.1.1-254 by replacing
            // only the low 8 bits of the start address.
            int endOctet;
            if (endStr.IndexOf('.') < 0 && int.TryParse(endStr, out endOctet))
            {
                if (endOctet < 0 || endOctet > 255)
                {
                    result.Errors.Add(string.Format("Last octet must be between 0 and 255: '{0}'", token));
                    return;
                }
                endVal = (startVal & 0xFFFFFF00u) | (uint)endOctet;
            }
            else
            {
                IPAddress endIp;
                if (!TryParseStrictIpv4(endStr, out endIp))
                {
                    result.Errors.Add(string.Format("Invalid end IP address: '{0}'", endStr));
                    return;
                }
                endVal = IpToUint32(endIp);
            }

            // Report inverted ranges explicitly instead of silently swapping so typos
            // like "192.168.1.100-50" do not scan unintended addresses.
            if (endVal < startVal)
            {
                result.Errors.Add(string.Format("Start IP cannot be greater than end IP: '{0}'", token));
                return;
            }

            ulong count = (ulong)endVal - (ulong)startVal + 1UL;
            if (count > (ulong)MaxAddressesPerScan || (ulong)result.Addresses.Count + count > (ulong)MaxAddressesPerScan)
            {
                result.ExceededLimit = true;
                result.Errors.Add(string.Format("Maximum of {0:N0} IP addresses can be scanned at once.", MaxAddressesPerScan));
                return;
            }

            // Iterate using ulong so reaching 255.255.255.255 never overflows uint.
            for (ulong cur = startVal; cur <= endVal; cur++)
            {
                AddIp((uint)cur, result, seen);
            }
        }

        /// <summary>
        /// Parses CIDR notation (e.g., "192.168.1.0/24") and expands usable host addresses.
        /// </summary>
        private static void ParseCidr(string token, IpParseResult result, HashSet<uint> seen)
        {
            var parts = token.Split('/');
            if (parts.Length != 2)
            {
                result.Errors.Add(string.Format("Invalid CIDR format: '{0}'", token));
                return;
            }

            IPAddress baseIp;
            if (!TryParseStrictIpv4(parts[0].Trim(), out baseIp))
            {
                result.Errors.Add(string.Format("Invalid CIDR IP address: '{0}'", token));
                return;
            }

            int prefix;
            if (!int.TryParse(parts[1].Trim(), out prefix) || prefix < 0 || prefix > 32)
            {
                result.Errors.Add(string.Format("CIDR prefix must be between 0 and 32: '{0}'", token));
                return;
            }

            if (prefix < 16)
            {
                result.ExceededLimit = true;
                result.Errors.Add(string.Format("CIDR range is too large (/{0}). Maximum supported prefix is /16 ({1:N0} IPs).", prefix, MaxAddressesPerScan));
                return;
            }

            uint ipVal = IpToUint32(baseIp);
            uint mask = prefix == 0 ? 0u : (0xFFFFFFFFu << (32 - prefix));
            uint network = ipVal & mask;
            uint broadcast = network | ~mask;

            uint first = network;
            uint last = broadcast;
            if (prefix <= 30)
            {
                // Skip network and broadcast addresses on standard subnets (/30 and larger)
                // while keeping /31 point-to-point links and /32 single hosts intact.
                first = network + 1;
                last = broadcast - 1;
            }

            ulong count = (ulong)last - (ulong)first + 1UL;
            if ((ulong)result.Addresses.Count + count > (ulong)MaxAddressesPerScan)
            {
                result.ExceededLimit = true;
                result.Errors.Add(string.Format("Maximum of {0:N0} IP addresses can be scanned at once.", MaxAddressesPerScan));
                return;
            }

            for (ulong cur = first; cur <= last; cur++)
            {
                AddIp((uint)cur, result, seen);
            }
        }

        private static void ParseWildcard(string token, IpParseResult result, HashSet<uint> seen)
        {
            var octets = token.Split('.');
            if (octets.Length != 4)
            {
                result.Errors.Add(string.Format("Invalid wildcard format: '{0}'", token));
                return;
            }

            // Expand trailing wildcard (e.g., 192.168.1.*) into the standard 1..254 host range.
            if (octets[3] == "*" && octets[0] != "*" && octets[1] != "*" && octets[2] != "*")
            {
                string prefixStr = string.Format("{0}.{1}.{2}.1-{0}.{1}.{2}.254", octets[0], octets[1], octets[2]);
                ParseRange(prefixStr, result, seen);
                return;
            }

            result.Errors.Add(string.Format("Wildcard is only supported in the last octet (e.g., 192.168.1.*): '{0}'", token));
        }

        private static void AddIp(uint ipVal, IpParseResult result, HashSet<uint> seen)
        {
            if (seen.Add(ipVal))
            {
                if (result.Addresses.Count >= MaxAddressesPerScan)
                {
                    result.ExceededLimit = true;
                    result.Errors.Add(string.Format("Maximum of {0:N0} IP addresses can be scanned at once.", MaxAddressesPerScan));
                    return;
                }
                result.Addresses.Add(Uint32ToIp(ipVal));
            }
        }

        /// <summary>
        /// Strictly validates dotted-quad IPv4 syntax (exactly four 0-255 decimal octets).
        /// Unlike IPAddress.TryParse, this rejects shorthand forms like "192.168.1" so
        /// incomplete input while typing is not misinterpreted as "192.168.0.1".
        /// </summary>
        public static bool TryParseStrictIpv4(string text, out IPAddress address)
        {
            address = null;
            if (string.IsNullOrWhiteSpace(text)) return false;

            var parts = text.Split('.');
            if (parts.Length != 4) return false;

            var bytes = new byte[4];
            for (int i = 0; i < 4; i++)
            {
                if (parts[i].Length == 0 || parts[i].Length > 3) return false;
                for (int c = 0; c < parts[i].Length; c++)
                {
                    if (!char.IsDigit(parts[i][c])) return false;
                }
                int val;
                if (!int.TryParse(parts[i], out val) || val < 0 || val > 255) return false;
                bytes[i] = (byte)val;
            }

            address = new IPAddress(bytes);
            return address.AddressFamily == AddressFamily.InterNetwork;
        }

        /// <summary>
        /// Converts an IPv4 address to a big-endian unsigned 32-bit integer for
        /// arithmetic range expansion and true numeric sorting.
        /// </summary>
        public static uint IpToUint32(IPAddress ip)
        {
            var bytes = ip.GetAddressBytes();
            return ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
        }

        /// <summary>
        /// Converts a big-endian unsigned 32-bit integer back to an IPv4 IPAddress.
        /// </summary>
        public static IPAddress Uint32ToIp(uint value)
        {
            var bytes = new byte[4];
            bytes[0] = (byte)((value >> 24) & 0xFF);
            bytes[1] = (byte)((value >> 16) & 0xFF);
            bytes[2] = (byte)((value >> 8) & 0xFF);
            bytes[3] = (byte)(value & 0xFF);
            return new IPAddress(bytes);
        }

        /// <summary>
        /// Enumerates active non-loopback IPv4 network adapters and builds practical
        /// local subnet scan ranges, prioritizing adapters with a default gateway.
        /// </summary>
        public static List<LocalSubnetInfo> DetectLocalSubnets()
        {
            var list = new List<LocalSubnetInfo>();
            try
            {
                var nics = NetworkInterface.GetAllNetworkInterfaces();
                foreach (var nic in nics)
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;

                    var props = nic.GetIPProperties();
                    bool hasGateway = props.GatewayAddresses != null && props.GatewayAddresses.Count > 0;

                    foreach (var ua in props.UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        if (IPAddress.IsLoopback(ua.Address)) continue;

                        var bytes = ua.Address.GetAddressBytes();
                        // Skip link-local APIPA (169.254.x.x) addresses.
                        if (bytes[0] == 169 && bytes[1] == 254) continue;

                        uint ipVal = IpToUint32(ua.Address);
                        uint maskVal = ua.IPv4Mask != null ? IpToUint32(ua.IPv4Mask) : 0xFFFFFF00u;

                        // Clamp masks wider than /24 (e.g., /16 or /8) to the local /24 block
                        // so the one-click subnet fill suggests a fast, practical LAN scan.
                        uint effectiveMask = maskVal;
                        if ((maskVal & 0xFFFFFF00u) != 0xFFFFFF00u && maskVal < 0xFFFFFF00u)
                        {
                            effectiveMask = 0xFFFFFF00u;
                        }

                        uint network = ipVal & effectiveMask;
                        uint broadcast = network | ~effectiveMask;
                        uint start = network + 1;
                        uint end = broadcast > start ? broadcast - 1 : broadcast;

                        var startIp = Uint32ToIp(start);
                        var endBytes = Uint32ToIp(end).GetAddressBytes();
                        string rangeText = (start & 0xFFFFFF00u) == (end & 0xFFFFFF00u)
                            ? string.Format("{0}-{1}", startIp, endBytes[3])
                            : string.Format("{0}-{1}", startIp, Uint32ToIp(end));

                        list.Add(new LocalSubnetInfo
                        {
                            DisplayName = string.Format("{0} ({1})", nic.Name, rangeText),
                            RangeText = rangeText,
                            AdapterIp = ua.Address.ToString(),
                            HasGateway = hasGateway
                        });
                    }
                }
            }
            catch
            {
                // Gracefully return any subnets discovered before an adapter enumeration error.
            }

            list.Sort(delegate(LocalSubnetInfo a, LocalSubnetInfo b)
            {
                if (a.HasGateway != b.HasGateway) return a.HasGateway ? -1 : 1;
                return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
            });

            return list;
        }
    }
}
