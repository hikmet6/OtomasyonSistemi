using System.Net;
using System.Net.Sockets;

namespace Otomasyon.Modules.Organization;

/// <summary>
/// A network a location allows people to sign in from: a CIDR range such as <c>192.168.1.0/24</c> or a
/// single address (written without a prefix, meaning /32 or /128).
/// </summary>
internal readonly record struct IpRange(IPAddress Network, int PrefixLength)
{
    private static readonly IpRange Loopback = new(new IPAddress([127, 0, 0, 0]), 8);

    /// <summary>
    /// Whether an address of the computer itself is in the range: nobody signs in from there, but what does not name its visitor
    /// (a proxy set up wrongly) seems to, so such a range would let everybody in.
    /// </summary>
    public bool IncludesThisComputer => Contains(IPAddress.Loopback) || Loopback.Contains(Network) || Contains(IPAddress.IPv6Loopback);

    /// <summary>
    /// Reads a range. The address part must be the network address (no host bits set), so a typo like
    /// <c>192.168.1.5/24</c> is refused instead of silently meaning something else.
    /// </summary>
    public static bool TryParse(string? text, out IpRange range)
    {
        range = default;
        var value = text?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        var slash = value.IndexOf('/', StringComparison.Ordinal);
        var addressText = slash < 0 ? value : value[..slash];
        if (!IPAddress.TryParse(addressText, out var address) || addressText.Contains('%', StringComparison.Ordinal))
        {
            return false;
        }

        // IPAddress also reads short forms ("192.168.1", "3232235777"); only the full dotted form counts.
        if (address.AddressFamily == AddressFamily.InterNetwork && addressText.Count(c => c == '.') != 3)
        {
            return false;
        }

        address = Normalize(address);
        var maxPrefix = address.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        var prefix = maxPrefix;
        if (slash >= 0)
        {
            // A mapped IPv6 address keeps its own prefix scale; mapping to IPv4 only happens for addresses without a prefix.
            if (!int.TryParse(value.AsSpan(slash + 1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out prefix)
                || prefix < 0 || prefix > maxPrefix)
            {
                return false;
            }
        }

        if (HasHostBits(address, prefix))
        {
            return false;
        }

        range = new IpRange(address, prefix);
        return true;
    }

    public bool Contains(IPAddress address)
    {
        address = Normalize(address);
        if (address.AddressFamily != Network.AddressFamily)
        {
            return false;
        }

        var wanted = address.GetAddressBytes();
        var network = Network.GetAddressBytes();
        var whole = PrefixLength / 8;
        for (var i = 0; i < whole; i++)
        {
            if (wanted[i] != network[i])
            {
                return false;
            }
        }

        var rest = PrefixLength % 8;
        if (rest == 0)
        {
            return true;
        }

        var mask = (byte)(0xFF << (8 - rest));
        return (wanted[whole] & mask) == (network[whole] & mask);
    }

    /// <summary>The canonical text: a bare address for a single host, otherwise <c>network/prefix</c>.</summary>
    public string Format()
    {
        var maxPrefix = Network.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        return PrefixLength == maxPrefix ? Network.ToString() : $"{Network}/{PrefixLength}";
    }

    /// <summary>An IPv4 address that arrives mapped into IPv6 (as ::ffff:a.b.c.d) is the IPv4 address.</summary>
    private static IPAddress Normalize(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    private static bool HasHostBits(IPAddress address, int prefix)
    {
        var bytes = address.GetAddressBytes();
        for (var bit = prefix; bit < bytes.Length * 8; bit++)
        {
            if ((bytes[bit / 8] & (0x80 >> (bit % 8))) != 0)
            {
                return true;
            }
        }

        return false;
    }
}
