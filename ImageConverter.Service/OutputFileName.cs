namespace ImageConverter.Service;

/// <summary>
/// Builds a download name from the uploaded file name. The result is a single
/// path segment of ASCII letters, digits, hyphens, and underscores, plus an
/// extension chosen by the server.
/// </summary>
public static class OutputFileName
{
    public const int MaxBaseLength = 80;

    public static string Create(string? uploadedFileName, string extension)
    {
        if (string.IsNullOrEmpty(extension) || extension[0] != '.')
            throw new ArgumentException("Extension must start with a dot.", nameof(extension));

        var leaf = (uploadedFileName ?? string.Empty).Replace('\\', '/');
        var slash = leaf.LastIndexOf('/');
        if (slash >= 0)
            leaf = leaf[(slash + 1)..];

        var dot = leaf.LastIndexOf('.');
        if (dot >= 0)
            leaf = leaf[..dot];

        var buffer = new char[leaf.Length];
        var length = 0;
        foreach (var c in leaf)
        {
            if (IsSafe(c))
            {
                buffer[length++] = c;
            }
            else if (!char.IsControl(c) && (length == 0 || buffer[length - 1] != '_'))
            {
                buffer[length++] = '_';
            }
        }

        var cleaned = new string(buffer, 0, length).Trim('_', '-');
        if (cleaned.Length == 0)
            cleaned = "converted";

        if (cleaned.Length > MaxBaseLength)
        {
            cleaned = cleaned[..MaxBaseLength].Trim('_', '-');
            if (cleaned.Length == 0)
                cleaned = "converted";
        }

        return cleaned + extension;
    }

    private static bool IsSafe(char c) =>
        c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '-' or '_';
}
