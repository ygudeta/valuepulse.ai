using ValuePulse.Backend.Shared;

namespace ValuePulse.Backend.API.Services.Auth;

/// <summary>
/// Checks an uploaded profile picture on its decoded bytes (never on the declared name or type): PNG or JPEG only,
/// at most 256 KB. SVG, GIF, WebP, HTML and anything undecodable are refused.
/// </summary>
public static class AvatarImage
{
    public const int MaxBytes = 256 * 1024;

    /// <summary>Decodes a base64 string or data URL and validates it. Returns the bytes, or a plain message for the user.</summary>
    public static (byte[]? Bytes, string? Problem) Validate(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return (null, "Choose a PNG or JPEG picture.");
        var text = input.Trim();
        var comma = text.IndexOf(',');
        if (text.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma >= 0) text = text[(comma + 1)..];
        // quick bound before decoding: base64 is 4 chars per 3 bytes
        if (text.Length > (MaxBytes / 3 + 2) * 4) return (null, "The picture is too large. Use a file of 256 KB or less.");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(text); }
        catch (FormatException) { return (null, "That file could not be read. Use a PNG or JPEG picture."); }
        if (bytes.Length == 0) return (null, "Choose a PNG or JPEG picture.");
        if (bytes.Length > MaxBytes) return (null, "The picture is too large. Use a file of 256 KB or less.");
        return IsPng(bytes) || IsJpeg(bytes) ? (bytes, null) : (null, "Only PNG and JPEG pictures are accepted.");
    }

    public static bool IsPng(byte[] b) =>
        b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 && b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A;

    public static bool IsJpeg(byte[] b) => b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF;

    /// <summary>The picture's address, or null when there is none or storage is unavailable.</summary>
    public static string? Url(AzureBlobStorage blob, string? fileName)
    {
        if (string.IsNullOrEmpty(fileName) || blob.storageAccount == null) return null;
        try { return blob.GetBlobUrl(fileName, ContainerNames.maincontainer); }
        catch (Exception) { return null; }
    }
}
