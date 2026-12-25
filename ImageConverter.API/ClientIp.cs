using System.Net;

namespace ImageConverter.API;

/// <summary>
/// Partition key for per-IP rate limiting. Forwarded headers middleware is
/// expected to have already replaced <see cref="ConnectionInfo.RemoteIpAddress"/>
/// when the request arrived through Railway's reverse proxy.
/// </summary>
public static class ClientIp
{
    public const string Unknown = "unknown";

    public static string Resolve(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress;
        if (address is null)
            return Unknown;

        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        return address.ToString();
    }

    public static string Resolve(IPAddress? address)
    {
        if (address is null)
            return Unknown;

        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        return address.ToString();
    }
}
