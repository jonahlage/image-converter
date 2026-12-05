using System.Globalization;

namespace ImageConverter.API;

/// <summary>
/// Resolves the listen URL from the PORT environment variable.
/// A null result means the host should keep its configured URLs
/// (http://localhost:5000 when launched with the development profile).
/// </summary>
public static class ListenAddress
{
    public static string? FromPort(string? portValue)
    {
        if (string.IsNullOrWhiteSpace(portValue))
            return null;

        var trimmed = portValue.Trim();
        if (!int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out var port)
            || port is < 1 or > 65535)
        {
            throw new InvalidOperationException($"PORT '{trimmed}' is not a valid TCP port.");
        }

        return $"http://0.0.0.0:{port}";
    }
}
