using System.Buffers.Binary;

namespace D365SSRSTool.Core.Preview;

/// <summary>One page image of a preview, with its size in device-independent pixels (1/96 inch): its real size at 100 %.</summary>
public sealed record PreviewPage(string Path, int Number, double Width, double Height)
{
    /// <summary>Reads the pixel size from the PNG header; <paramref name="dpi"/> is the resolution it was rendered at.</summary>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static PreviewPage FromPng(string path, int number, int dpi)
    {
        Span<byte> header = stackalloc byte[24];
        using (FileStream file = File.OpenRead(path))
            file.ReadExactly(header);

        // Signature (8 bytes), IHDR length and type (8 bytes), then width and height, big-endian.
        int width = BinaryPrimitives.ReadInt32BigEndian(header[16..20]);
        int height = BinaryPrimitives.ReadInt32BigEndian(header[20..24]);
        double scale = 96.0 / (dpi > 0 ? dpi : 96);
        return new PreviewPage(path, number, width * scale, height * scale);
    }
}
