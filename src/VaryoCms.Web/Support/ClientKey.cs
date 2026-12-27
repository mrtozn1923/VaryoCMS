using System.Net;
using System.Net.Sockets;

namespace VaryoCms.Web.Support;

// Rate limit partition for a client. IPv6 clients usually own a whole /64, so limiting single addresses
// would let one machine rotate through unlimited partitions.
public static class ClientKey
{
    public static string From(IPAddress? address)
    {
        if (address is null) return "unknown";
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily != AddressFamily.InterNetworkV6) return address.ToString();

        byte[] bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes) + "/64";
    }
}
