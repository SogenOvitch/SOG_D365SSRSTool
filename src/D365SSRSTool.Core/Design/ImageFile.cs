using System.Text.RegularExpressions;

namespace D365SSRSTool.Core.Design;

/// <summary>A picture to embed in a report: the name its file suggests, what its bytes are, and the bytes.</summary>
public sealed partial record ImageFile(string Name, string MimeType, byte[] Data)
{
    /// <summary>The kinds of picture SSRS shows (image/x-png is an older name of the first).</summary>
    public static IReadOnlyList<string> MimeTypes { get; } = ["image/png", "image/jpeg", "image/gif", "image/bmp", "image/x-png"];

    /// <summary>Reads a picture. Returns why it cannot be embedded, or null.</summary>
    public static string? TryRead(string path, out ImageFile? image)
    {
        image = null;
        byte[] data;
        try
        {
            data = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return $"{path} cannot be read: {ex.Message}";
        }
        if (MimeTypeOf(data) is not { } type) return $"{Path.GetFileName(path)} is not a picture SSRS shows: PNG, JPEG, GIF or BMP.";
        string name = NotInName().Replace(Path.GetFileNameWithoutExtension(path), "_");
        image = new ImageFile(name.Length > 0 && char.IsAsciiLetter(name[0]) ? name : "Image_" + name, type, data);
        return null;
    }

    /// <summary>What the first bytes say: the extension of a file may lie. Null when SSRS shows no such picture.</summary>
    public static string? MimeTypeOf(ReadOnlySpan<byte> data) =>
        data.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]) ? "image/png"
        : data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? "image/jpeg"
        : data.StartsWith("GIF8"u8) ? "image/gif"
        : data.StartsWith("BM"u8) ? "image/bmp"
        : null;

    /// <summary>12 KB, 1.3 MB: what it adds to the report.</summary>
    public string Size => Data.Length < 1024 * 1024
        ? $"{Math.Max(1, (Data.Length + 512) / 1024)} KB"
        : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Data.Length / 1048576.0:0.0} MB");

    [GeneratedRegex("[^A-Za-z0-9_]")]
    private static partial Regex NotInName();
}
