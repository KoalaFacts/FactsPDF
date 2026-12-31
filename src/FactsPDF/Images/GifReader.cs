using System.Buffers.Binary;

namespace FactsPDF;

/// <summary>
/// The first frame of a GIF, which is what Chrome prints of an animated one, expanded into the planes a PNG uses. The
/// image is the logical screen, grown to hold the frame. What the frame does not cover is transparent; the background
/// colour and the pixel aspect ratio are ignored, as in Chrome. Nothing after the frame is read.
/// </summary>
internal static class GifReader
{
    private const int MaxCodes = 4096;

    internal static bool Recognizes(ReadOnlySpan<byte> bytes) => bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8);

    internal static PngInfo Read(ReadOnlySpan<byte> bytes, PdfImageLimits limits, CancellationToken cancellation)
    {
        Need(bytes, 6, 7);
        int width = U16(bytes, 6), height = U16(bytes, 8);
        // Colours outside the table are black, as in Chrome.
        var palette = new byte[768];
        var at = Table(bytes, 13, bytes[10], palette);
        var transparent = -1;
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            Need(bytes, at, 1);
            var block = bytes[at++];
            if (block == 0x2c) break;
            if (block != 0x21) throw Invalid("A GIF without an image or with an unknown block.");
            Need(bytes, at, 2);
            // A graphic control extension: its flags, a delay and the transparent colour.
            if (bytes[at] == 0xf9 && bytes[at + 1] >= 4)
            {
                Need(bytes, at + 2, 4);
                transparent = (bytes[at + 2] & 1) != 0 ? bytes[at + 5] : -1;
            }
            at++;
            while (true)
            {
                Need(bytes, at, 1);
                var size = bytes[at++];
                if (size == 0) break;
                Need(bytes, at, size);
                at += size;
            }
        }
        Need(bytes, at, 9);
        int left = U16(bytes, at), top = U16(bytes, at + 2), across = U16(bytes, at + 4), down = U16(bytes, at + 6);
        if (across == 0 || down == 0) throw Invalid("GIF image dimensions must be nonzero.");
        var flags = bytes[at + 8];
        at += 9;
        if ((flags & 0x80) != 0)
        {
            Array.Clear(palette);
            at = Table(bytes, at, flags, palette);
        }
        width = Math.Max(width, left + across); height = Math.Max(height, top + down);
        var masked = transparent >= 0 || across != width || down != height;
        var pixels = (long)width * height;
        if (width > limits.MaxDimension || height > limits.MaxDimension || pixels > limits.MaxPixels
            || pixels * (masked ? 4 : 3) > Math.Min(limits.MaxDecodedBytes, Array.MaxLength))
            throw new FactsPdfException("FPDF1603", "GIF exceeds MaxDimension, MaxPixels or MaxDecodedBytes.");
        Need(bytes, at, 1);
        var bits = bytes[at++];
        if (bits is < 1 or > 8) throw Invalid("Invalid GIF code size.");

        var color = new byte[pixels * 3];
        var alpha = masked ? new byte[pixels] : null;
        var codes = new CodeReader(bytes[at..]);
        var prefix = new short[MaxCodes]; var suffix = new byte[MaxCodes]; var pending = new byte[MaxCodes];
        int clear = 1 << bits, end = clear + 1, next = end + 1, length = bits + 1, previous = -1;
        byte first = 0;
        var interlaced = (flags & 0x40) != 0;
        int x = 0, y = 0, step = interlaced ? 8 : 1, pass = 0;
        for (var remaining = (long)across * down; remaining > 0;)
        {
            var code = codes.Next(length);
            if (code == clear) { next = end + 1; length = bits + 1; previous = -1; continue; }
            if (code < 0 || code == end) throw Invalid("GIF image data is truncated.");
            if (code > next || previous < 0 && code > clear) throw Invalid("Invalid GIF image code.");
            var count = 0;
            var current = code;
            if (code == next) { pending[count++] = first; current = previous; }
            while (current > end) { pending[count++] = suffix[current]; current = prefix[current]; }
            pending[count++] = first = (byte)current;
            if (previous >= 0 && next < MaxCodes)
            {
                prefix[next] = (short)previous; suffix[next++] = first;
                if (next == 1 << length && length < 12) length++;
            }
            previous = code;
            while (count > 0 && remaining > 0)
            {
                var index = pending[--count];
                remaining--;
                if (index != transparent)
                {
                    var target = (long)(top + y) * width + left + x;
                    palette.AsSpan(index * 3, 3).CopyTo(color.AsSpan((int)(target * 3), 3));
                    if (alpha is not null) alpha[target] = 255;
                }
                if (++x < across) continue;
                x = 0;
                cancellation.ThrowIfCancellationRequested();
                // Interlaced rows come in four passes: every 8th from 0, every 8th from 4, every 4th from 2, every 2nd from 1.
                for (y += step; interlaced && y >= down && ++pass < 4; step = 8 >> pass - 1) y = 8 >> pass;
            }
        }
        return new(width, height, 3, PngReader.Compress(color, cancellation), alpha is null ? null : PngReader.Compress(alpha, cancellation), null);
    }

    private static int Table(ReadOnlySpan<byte> bytes, int at, int flags, byte[] palette)
    {
        if ((flags & 0x80) == 0) return at;
        var size = 3 << (flags & 7) + 1;
        Need(bytes, at, size);
        bytes.Slice(at, size).CopyTo(palette);
        return at + size;
    }

    private static int U16(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadUInt16LittleEndian(bytes[at..]);

    private static void Need(ReadOnlySpan<byte> bytes, int at, int count)
    {
        if (bytes.Length - at < count) throw Invalid("Truncated GIF.");
    }

    private static FactsPdfException Invalid(string message) => new("FPDF1601", message);

    // Codes of a growing number of bits, least significant bit first, in blocks of up to 255 bytes.
    private ref struct CodeReader(ReadOnlySpan<byte> blocks)
    {
        private readonly ReadOnlySpan<byte> blocks = blocks;
        private int at, block, held, count;

        /// <summary>The next code, or -1 at the end of the data.</summary>
        internal int Next(int length)
        {
            while (count < length)
            {
                if (block == 0)
                {
                    if (at >= blocks.Length || blocks[at] == 0) return -1;
                    block = blocks[at++];
                }
                if (at >= blocks.Length) return -1;
                held |= blocks[at++] << count;
                count += 8; block--;
            }
            var code = held & (1 << length) - 1;
            held >>= length; count -= length;
            return code;
        }
    }
}
