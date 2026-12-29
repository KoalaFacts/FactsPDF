using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace FactsPDF;

/// <summary>
/// The colour profile an image carries. Chrome prints the pixels unconverted beside the profile, so it is checked
/// and embedded, never applied here.
/// </summary>
internal static class IccProfile
{
    internal const int MaxBytes = 65_536;
    private static readonly string[] MatrixTags = ["rXYZ", "gXYZ", "bXYZ", "rTRC", "gTRC", "bTRC"];

    /// <summary>The zlib-compressed profile, once it is known to be an RGB profile a PDF viewer can use.</summary>
    internal static byte[] Compress(byte[] profile, CancellationToken cancellation)
    {
        var bytes = profile.AsSpan();
        if (bytes.Length < 132 || BinaryPrimitives.ReadUInt32BigEndian(bytes) != bytes.Length || !bytes[36..].StartsWith("acsp"u8))
            throw Unsupported("The image's ICC profile is malformed.");
        var input = bytes[12..].StartsWith("mntr"u8) || bytes[12..].StartsWith("scnr"u8)
            || bytes[12..].StartsWith("prtr"u8) || bytes[12..].StartsWith("spac"u8);
        var connection = bytes[20..].StartsWith("XYZ "u8) || bytes[20..].StartsWith("Lab "u8);
        if (bytes[8] is not (2 or 4) || !input || !bytes[16..].StartsWith("RGB "u8) || !connection)
            throw Unsupported("Only version 2 and 4 RGB ICC profiles are supported.");
        var count = BinaryPrimitives.ReadUInt32BigEndian(bytes[128..]);
        if (count > (bytes.Length - 132) / 12) throw Unsupported("The image's ICC profile is malformed.");
        var tags = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < count; i++)
        {
            var tag = bytes.Slice(132 + 12 * i, 12);
            var start = BinaryPrimitives.ReadUInt32BigEndian(tag[4..]);
            var size = BinaryPrimitives.ReadUInt32BigEndian(tag[8..]);
            if (start < 128 || size < 8 || start > bytes.Length || size > bytes.Length - start)
                throw Unsupported("The image's ICC profile is malformed.");
            tags.Add(Encoding.Latin1.GetString(tag[..4]));
        }
        if (!tags.Contains("A2B0") && !Array.TrueForAll(MatrixTags, tags.Contains))
            throw Unsupported("The image's ICC profile has no RGB conversion.");
        return PngReader.Compress(profile, cancellation);
    }

    /// <summary>The profile of a PNG iCCP chunk: a name, the compression method and a zlib stream.</summary>
    internal static byte[] Inflate(ReadOnlySpan<byte> chunk, CancellationToken cancellation)
    {
        var name = chunk.IndexOf((byte)0);
        if (name is < 1 or > 79 || chunk.Length < name + 3 || chunk[name + 1] != 0) throw Invalid("Invalid PNG iCCP metadata.");
        var output = new byte[MaxBytes + 1];
        var length = 0;
        try
        {
            using var zlib = new ZLibStream(new MemoryStream(chunk[(name + 2)..].ToArray(), false), CompressionMode.Decompress);
            while (length < output.Length)
            {
                cancellation.ThrowIfCancellationRequested();
                var read = zlib.Read(output, length, Math.Min(16_384, output.Length - length));
                if (read == 0) break;
                length += read;
            }
        }
        // The input is in memory, so any IOException here comes from the inflater itself.
        catch (Exception ex) when (ex is InvalidDataException or IOException) { throw Invalid("Invalid PNG iCCP zlib stream."); }
        if (length > MaxBytes) throw new FactsPdfException("FPDF1603", "The image's ICC profile exceeds 65536 bytes.");
        return output[..length];
    }

    private static FactsPdfException Invalid(string message) => new("FPDF1601", message);
    private static FactsPdfException Unsupported(string message) => new("FPDF1602", message);
}
