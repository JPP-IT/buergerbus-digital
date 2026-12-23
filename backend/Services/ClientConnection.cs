using System.Net;
using System.Net.Sockets;

namespace BuergerbusAPI.Services;

public static class ClientConnection
{
    // An IPv6 connection usually has a whole /64 network and can change its address at any time.
    public static string Of(HttpContext context) => context.Connection.RemoteIpAddress switch
    {
        null => "unknown",
        { IsIPv4MappedToIPv6: true } address => address.MapToIPv4().ToString(),
        { AddressFamily: AddressFamily.InterNetworkV6 } address => Convert.ToHexString(address.GetAddressBytes(), 0, 8),
        var address => address.ToString()
    };
}
