namespace ImageConverter.Model.Dtos;

/// <summary>
/// DTO for local image format conversion response.
/// </summary>
public class LocalConvertResponseDto
{
    public byte[] FileBytes { get; set; } = Array.Empty<byte>();
    public string ContentType { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public bool Success { get; set; }
    public string? ErrorMessage { get; set; }

    /// <summary>True when a concurrency slot was unavailable and the caller should retry.</summary>
    public bool Busy { get; set; }

    /// <summary>Uploaded file length, in bytes. Zero when conversion fails before the file is accepted.</summary>
    public long OriginalBytes { get; set; }

    /// <summary>Width of the encoded image, in pixels.</summary>
    public int Width { get; set; }

    /// <summary>Height of the encoded image, in pixels.</summary>
    public int Height { get; set; }
}
