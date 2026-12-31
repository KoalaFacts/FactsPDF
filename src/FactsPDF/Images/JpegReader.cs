using System.Buffers.Binary;

namespace FactsPDF;

internal static class JpegErrors
{
    internal static FactsPdfException Invalid(string message) => new("FPDF1601", message);
    internal static FactsPdfException Unsupported(string message) => new("FPDF1602", message);
    internal static FactsPdfException Limit(string message) => new("FPDF1603", message);
    internal static void Need(bool condition, string message)
    { if (!condition) throw Invalid(message); }
}

internal readonly record struct JpegInfo(int Width, int Height, int Components, byte[]? Profile = null);
internal sealed record JpegComponent(int Id, int Horizontal, int Vertical, int Quantizer)
{
    internal int Blocks => Horizontal * Vertical;
}
internal sealed record JpegFrame(int Width, int Height, int McusAcross, int McuCount, JpegComponent[] Components);

/// <summary>Bounded single-frame baseline or progressive JPEG (JFIF, Exif or Adobe) structural and entropy validation, without IDCT or pixel buffers.</summary>
internal ref struct JpegReader
{
    private readonly ReadOnlySpan<byte> data;
    private readonly PdfImageLimits limits;
    private readonly CancellationToken cancellation;
    private readonly Action<int>? onScanBlockCheckpoint, onHeaderByteCheckpoint;
    private readonly bool[] quantizers;
    private readonly JpegHuffmanTable?[,] huffman;
    private readonly List<(int Index, int Count, byte[] Bytes)> profile;
    private int position, segmentCount, metadataBytes, restartInterval;
    private JpegFrame? frame;
    // Set by a progressive frame, whose coefficients arrive in several scans.
    private JpegProgression? progression;
    private bool hasExif, hasJfif;

    private JpegReader(ReadOnlySpan<byte> bytes, PdfImageLimits bounds,
        Action<int>? scanCheckpoint, Action<int>? headerCheckpoint, CancellationToken token)
    {
        data = bytes; limits = bounds; cancellation = token;
        onScanBlockCheckpoint = scanCheckpoint; onHeaderByteCheckpoint = headerCheckpoint;
        quantizers = new bool[4]; huffman = new JpegHuffmanTable?[2, 4]; profile = [];
        position = 2; segmentCount = metadataBytes = restartInterval = 0;
        frame = null; progression = null; hasExif = hasJfif = false;
    }

    // Optional per-call test checkpoints; public image loading supplies neither.
    internal static JpegInfo Read(ReadOnlySpan<byte> bytes, PdfImageLimits limits, CancellationToken cancellation,
        Action<int>? onScanBlockCheckpoint = null, Action<int>? onHeaderByteCheckpoint = null)
    {
        var reader = new JpegReader(bytes, limits, onScanBlockCheckpoint, onHeaderByteCheckpoint, cancellation);
        return reader.Read();
    }

    private JpegInfo Read()
    {
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            var marker = Marker();
            if (marker == 0xd9 && progression is not null)
            {
                JpegErrors.Need(progression.HasEveryComponent, "A progressive JPEG has no scan for a component.");
                JpegErrors.Need(position == data.Length, "Trailing data after JPEG EOI is unsupported.");
                return Info();
            }
            JpegErrors.Need(marker is not (0xd8 or 0xd9) && marker is not (>= 0xd0 and <= 0xd7), "Unexpected standalone JPEG marker.");
            if (marker == 1) throw JpegErrors.Unsupported("JPEG TEM markers are unsupported.");
            var payload = Segment();
            if (marker is >= 0xe0 and <= 0xef or 0xfe)
            {
                if (payload.Length > 65_536 - metadataBytes) throw JpegErrors.Limit("Image metadata exceeds 65536 bytes.");
                metadataBytes += payload.Length;
            }
            switch (marker)
            {
                case 0xe0:
                    // JFIF is optional: files written by cameras and by image editors start with Exif or
                    // carry only an Adobe APP14 segment. Three components numbered 1, 2, 3 (see Frame) are
                    // YCbCr with or without it, for a browser's decoder and for a PDF DCTDecode filter alike.
                    if (hasJfif) throw JpegErrors.Unsupported("Additional APP0/JFIF extension segments are unsupported.");
                    hasJfif = true; Jfif(payload); break;
                case 0xe1:
                    // APP1 carries either EXIF or metadata such as XMP; XMP does not affect decoding
                    // and is bounded by metadataBytes above.
                    if (payload.StartsWith("Exif\0\0"u8))
                    {
                        if (hasExif) throw JpegErrors.Unsupported("Only one Exif APP1 segment is supported.");
                        hasExif = true; JpegExif.Validate(payload[6..], cancellation);
                    }
                    break;
                case 0xe2:
                    if (!payload.StartsWith("ICC_PROFILE\0"u8) || payload.Length < 14)
                        throw JpegErrors.Unsupported("Only ICC_PROFILE APP2 metadata is supported.");
                    profile.Add((payload[12], payload[13], payload[14..].ToArray())); break;
                // Application segments that do not affect decoding (APP12 Ducky quality notes, APP13
                // Photoshop image resources and other vendor metadata), bounded by metadataBytes above.
                case >= 0xe3 and <= 0xed or 0xef: break;
                case 0xee:
                    // Adobe APP14 marks the component transform; 3-component JFIF files
                    // with transform 1 (YCbCr) embed directly. Other transforms remain unsupported.
                    if (payload.Length < 12 || !payload.StartsWith("Adobe"u8) || payload[11] != 1)
                        throw JpegErrors.Unsupported("Only the standard Adobe APP14 color-transform marker is supported.");
                    break;
                case 0xfe: break;
                case 0xdb: Quantizers(payload); break;
                case 0xc4: Huffman(payload); break;
                case 0xc0 or 0xc2: Frame(payload, progressive: marker == 0xc2); break;
                case 0xdd:
                    JpegErrors.Need(payload.Length == 2, "Invalid JPEG restart interval length.");
                    restartInterval = U16(payload); break;
                case 0xda:
                    if (progression is not null) { ProgressiveScan(payload); break; }
                    Scan(payload); return Info();
                default:
                    throw JpegErrors.Unsupported("JPEG coding process, color profile or marker is outside the supported baseline and progressive subset.");
            }
        }
    }

    private readonly JpegInfo Info() => new(frame!.Width, frame.Height, frame.Components.Length, Profile());

    // The profile may be split over several segments, numbered from 1. A grayscale image does not use an RGB one.
    private readonly byte[]? Profile()
    {
        if (profile.Count == 0) return null;
        var parts = profile.OrderBy(part => part.Index).ToList();
        for (var i = 0; i < parts.Count; i++)
            if (parts[i].Index != i + 1 || parts[i].Count != parts.Count)
                throw JpegErrors.Unsupported("The image's ICC profile segments are incomplete.");
        var compressed = IccProfile.Compress(parts.SelectMany(part => part.Bytes).ToArray(), cancellation);
        return frame!.Components.Length == 3 ? compressed : null;
    }

    private byte Byte()
    {
        if ((position & 8191) == 0)
        {
            onHeaderByteCheckpoint?.Invoke(position);
            cancellation.ThrowIfCancellationRequested();
        }
        if (position == data.Length) throw JpegErrors.Invalid("Truncated JPEG marker or header.");
        return data[position++];
    }

    private int Marker()
    {
        JpegErrors.Need(Byte() == 255, "Expected a JPEG marker.");
        int marker; do { marker = Byte(); } while (marker == 255);
        JpegErrors.Need(marker != 0, "Stuffed data is not a JPEG header marker.");
        return marker;
    }

    private ReadOnlySpan<byte> Segment()
    {
        if (++segmentCount > 256) throw JpegErrors.Limit("Image exceeds 256 marker segments.");
        var length = (Byte() << 8) | Byte();
        JpegErrors.Need(length >= 2 && length - 2 <= data.Length - position, "Truncated or invalid JPEG segment length.");
        var payload = data.Slice(position, length - 2); position += length - 2; return payload;
    }

    private static int U16(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt16BigEndian(bytes);

    private static void Jfif(ReadOnlySpan<byte> p)
    {
        if (!p.StartsWith("JFIF\0"u8)) throw JpegErrors.Unsupported("Image requires JFIF APP0 metadata.");
        JpegErrors.Need(p.Length >= 14, "Truncated JFIF metadata.");
        if (p[5] != 1 || p[6] > 2 || p[7] > 2 || p[12] != 0 || p[13] != 0)
            throw JpegErrors.Unsupported("JFIF version, density units or thumbnail is unsupported.");
        JpegErrors.Need(p.Length == 14 && U16(p[8..]) > 0 && U16(p[10..]) > 0, "Invalid JFIF size or density.");
        if (U16(p[8..]) != U16(p[10..])) throw JpegErrors.Unsupported("Non-square JFIF pixels are unsupported.");
    }

    private void Quantizers(ReadOnlySpan<byte> p)
    {
        JpegErrors.Need(!p.IsEmpty, "Empty JPEG quantization segment.");
        while (!p.IsEmpty)
        {
            var spec = p[0]; p = p[1..]; var id = spec & 15;
            if ((spec >> 4) != 0) throw JpegErrors.Unsupported("Only 8-bit JPEG quantizers are supported.");
            JpegErrors.Need(id < 4 && p.Length >= 64, "Invalid JPEG quantizer table or length.");
            if (quantizers[id]) throw JpegErrors.Unsupported("JPEG quantizer redefinition is unsupported.");
            for (var i = 0; i < 64; i++) JpegErrors.Need(p[i] != 0, "JPEG quantizers must be nonzero.");
            quantizers[id] = true; p = p[64..];
        }
    }

    private void Huffman(ReadOnlySpan<byte> p)
    {
        JpegErrors.Need(!p.IsEmpty, "Empty JPEG Huffman segment.");
        while (!p.IsEmpty)
        {
            JpegErrors.Need(p.Length >= 17, "Truncated JPEG Huffman table.");
            var kind = p[0] >> 4; var id = p[0] & 15;
            JpegErrors.Need(kind <= 1, "Invalid JPEG Huffman table class.");
            JpegErrors.Need(id < 4, "Invalid JPEG Huffman table identifier.");
            if (id > 1 && progression is null) throw JpegErrors.Unsupported("Only baseline Huffman table identifiers 0 and 1 are supported.");
            if (huffman[kind, id] is not null && progression is null) throw JpegErrors.Unsupported("JPEG Huffman redefinition is unsupported.");
            var count = 0; for (var i = 1; i <= 16; i++) count += p[i];
            JpegErrors.Need(count is > 0 and <= 256 && count <= p.Length - 17, "Invalid JPEG Huffman symbol count.");
            huffman[kind, id] = new(p.Slice(1, 16), p.Slice(17, count), kind, progression is not null);
            p = p[(17 + count)..];
        }
    }

    private void Frame(ReadOnlySpan<byte> p, bool progressive)
    {
        if (frame is not null) throw JpegErrors.Unsupported("Multiple JPEG frames are unsupported.");
        JpegErrors.Need(p.Length >= 6, "Truncated JPEG frame.");
        if (p[0] != 8) throw JpegErrors.Unsupported("Only 8-bit JPEG is supported.");
        var height = U16(p[1..]); var width = U16(p[3..]); var count = (int)p[5];
        JpegErrors.Need(width > 0 && height > 0, "JPEG dimensions must be nonzero.");
        if (count is not (1 or 3)) throw JpegErrors.Unsupported("Only grayscale or JFIF YCbCr images are supported.");
        JpegErrors.Need(p.Length == 6 + 3 * count, "Invalid JPEG frame component length.");
        var seen = new bool[256]; var sumBlocks = 0; var horizontal = 1; var vertical = 1;
        var components = new JpegComponent[count];
        for (var i = 0; i < count; i++)
        {
            var at = 6 + i * 3; var id = p[at]; var sampling = p[at + 1]; var q = p[at + 2];
            JpegErrors.Need(!seen[id], "Duplicate JPEG component identifier."); seen[id] = true;
            if (id != i + 1) throw JpegErrors.Unsupported("JFIF components must be ordered Y, Cb, Cr.");
            if (i == 0 && count == 3)
            {
                if (sampling is not (0x11 or 0x21 or 0x22)) throw JpegErrors.Unsupported("Unsupported JPEG chroma sampling.");
                horizontal = sampling >> 4; vertical = sampling & 15;
            }
            else if (sampling != 0x11) throw JpegErrors.Unsupported("Unsupported JPEG component sampling.");
            JpegErrors.Need(q < 4, "Invalid JPEG quantization table identifier.");
            var blocks = (sampling >> 4) * (sampling & 15); sumBlocks += blocks;
            components[i] = new(id, sampling >> 4, sampling & 15, q);
        }
        var pixels = checked((long)width * height);
        var samples = checked(pixels * count);
        var across = (width + 8L * horizontal - 1) / (8 * horizontal);
        var mcus = checked(across
            * ((height + 8L * vertical - 1) / (8 * vertical)));
        if (width > limits.MaxDimension || height > limits.MaxDimension || pixels > limits.MaxJpegPixels
            || samples > limits.MaxJpegDecodedBytes || checked(mcus * sumBlocks) > limits.MaxMcuBlocks)
            throw JpegErrors.Limit("JPEG exceeds MaxDimension, MaxJpegPixels, MaxJpegDecodedBytes or MaxMcuBlocks.");
        frame = new(width, height, (int)across, checked((int)mcus), components);
        if (progressive) progression = new(frame);
    }

    private void Scan(ReadOnlySpan<byte> p)
    {
        JpegErrors.Need(frame is not null && p.Length >= 1, "JPEG scan requires a frame.");
        var components = frame!.Components;
        if (p[0] != components.Length) throw JpegErrors.Unsupported("JPEG requires one complete interleaved scan.");
        JpegErrors.Need(p.Length == 1 + 2 * components.Length + 3, "Invalid JPEG scan header length.");
        JpegErrors.Need(p[^3] == 0 && p[^2] == 63 && p[^1] == 0, "Invalid baseline JPEG spectral or approximation parameters.");
        var dc = new JpegHuffmanTable[components.Length]; var ac = new JpegHuffmanTable[components.Length];
        for (var i = 0; i < components.Length; i++)
        {
            if (p[1 + 2 * i] != components[i].Id) throw JpegErrors.Unsupported("JPEG scan component order is unsupported.");
            var d = p[2 + 2 * i] >> 4; var a = p[2 + 2 * i] & 15;
            if (d > 1 || a > 1) throw JpegErrors.Unsupported("Unsupported baseline JPEG Huffman table reference.");
            JpegErrors.Need(quantizers[components[i].Quantizer] && huffman[0, d] is not null
                && huffman[1, a] is not null, "JPEG scan references an undefined table.");
            dc[i] = huffman[0, d]!; ac[i] = huffman[1, a]!;
        }
        var entropy = new JpegEntropyReader(data[position..], cancellation, onScanBlockCheckpoint);
        entropy.Validate(frame.McuCount, components, dc, ac, restartInterval);
    }

    private void ProgressiveScan(ReadOnlySpan<byte> p)
    {
        JpegErrors.Need(p.Length >= 1, "Invalid JPEG scan header length.");
        var count = (int)p[0]; var components = frame!.Components;
        JpegErrors.Need(count >= 1 && count <= components.Length && p.Length == 1 + 2 * count + 3, "Invalid JPEG scan header length.");
        var first = (int)p[^3]; var last = (int)p[^2]; var high = p[^1] >> 4; var low = p[^1] & 15;
        JpegErrors.Need((first == 0 ? last == 0 : last is <= 63 && last >= first && count == 1)
            && low <= 13 && (high == 0 || high == low + 1), "Invalid progressive JPEG spectral or approximation parameters.");
        var scanned = new int[count]; var dc = new JpegHuffmanTable?[count]; JpegHuffmanTable? ac = null;
        for (var i = 0; i < count; i++)
        {
            var id = p[1 + 2 * i]; var index = Array.FindIndex(components, component => component.Id == id);
            JpegErrors.Need(index >= 0 && (i == 0 || index > scanned[i - 1]), "Invalid JPEG scan component order.");
            var d = p[2 + 2 * i] >> 4; var a = p[2 + 2 * i] & 15;
            JpegErrors.Need(d < 4 && a < 4 && quantizers[components[index].Quantizer], "JPEG scan references an undefined table.");
            scanned[i] = index;
            // Refining DC takes raw bits; every other scan reads one table.
            if (first == 0 && high == 0) dc[i] = huffman[0, d];
            else if (first > 0) ac = huffman[1, a];
            JpegErrors.Need(first > 0 ? ac is not null : high > 0 || dc[i] is not null, "JPEG scan references an undefined table.");
            progression!.Begin(index, first, last, high, low);
        }
        var entropy = new JpegEntropyReader(data[position..], cancellation, onScanBlockCheckpoint);
        position += entropy.Validate(frame, new(scanned, dc, ac, first, last, high > 0, restartInterval), progression!);
    }
}
