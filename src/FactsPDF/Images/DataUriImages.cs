namespace FactsPDF;

/// <summary>
/// Images written inline as <c>data:</c> URLs in <c>img src</c>: <c>data:image/png;base64,...</c>,
/// <c>data:image/jpeg;base64,...</c> and <c>data:image/gif;base64,...</c>, or <c>data:image/svg+xml</c> in base64 or percent-encoded UTF-8. Each distinct URL is decoded once per conversion through the same
/// bounded loader as supplied images, and counts against the same <see cref="PdfOptions.MaxImageResources"/>
/// and <see cref="PdfOptions.MaxTotalImageBytes"/> limits together with them.
/// </summary>
internal sealed class DataUriImages
{
    private readonly Dictionary<string, PdfImage> loaded = new(StringComparer.Ordinal);
    private readonly PdfOptions options;
    private readonly CancellationToken cancellation;
    private int count;
    private long bytes;

    internal DataUriImages(PdfOptions options, CancellationToken cancellation)
    {
        this.options = options;
        this.cancellation = cancellation;
        count = options.Images.Count;
        foreach (var image in options.Images.Values) bytes += image.ByteLength;
    }

    /// <summary>Whether an img src is a data URL.</summary>
    internal static bool IsDataUri(string src) => src.StartsWith("data:", StringComparison.OrdinalIgnoreCase);

    /// <summary>Decodes a data URL image, or fails FPDF1103 (a form that is not supported), FPDF1603 (a limit)
    /// or the image loader's own code.</summary>
    internal PdfImage Load(string src, int offset)
    {
        cancellation.ThrowIfCancellationRequested();
        if (loaded.TryGetValue(src, out var known)) return known;
        var comma = src.IndexOf(',', StringComparison.Ordinal);
        var header = comma < 0 ? ReadOnlySpan<char>.Empty : src.AsSpan(5, comma - 5);
        var svg = header.StartsWith("image/svg+xml", StringComparison.OrdinalIgnoreCase);
        var base64 = true;
        if (svg && !SvgHeader(header, out base64)) throw UnsupportedHeader(offset);
        if (svg && !base64) return Add(src, SvgBytes(src, comma + 1, offset), svg, offset);
        if (!(svg || header.Equals("image/png;base64", StringComparison.OrdinalIgnoreCase)
            || header.Equals("image/jpeg;base64", StringComparison.OrdinalIgnoreCase)
            || header.Equals("image/gif;base64", StringComparison.OrdinalIgnoreCase)))
            throw UnsupportedHeader(offset);
        var body = src.AsSpan(comma + 1);
        // A data URL body is percent-decoded before base64 decoding; escapes are not supported.
        if (body.Contains('%'))
            throw new FactsPdfException("FPDF1103", "img data URLs with percent escapes in the base64 body are not supported.", offset);
        var remaining = options.MaxTotalImageBytes - bytes;
        if ((long)body.Length / 4 * 3 > remaining + 3) throw new FactsPdfException("FPDF1603", "Images exceed MaxTotalImageBytes.", offset);
        var decoded = new byte[(body.Length + 3) / 4 * 3];
        // White space is skipped as the forgiving-base64 decode skips it; missing padding is not accepted.
        if (!Convert.TryFromBase64Chars(body, decoded, out var written))
            throw new FactsPdfException("FPDF1103", "img data URL holds invalid or unpadded base64.", offset);
        return Add(src, decoded.AsSpan(0, written), svg, offset);
    }

    private PdfImage Add(string src, ReadOnlySpan<byte> decoded, bool svg, int offset)
    {
        if (count >= options.MaxImageResources) throw new FactsPdfException("FPDF1603", "Images exceed MaxImageResources.", offset);
        var remaining = options.MaxTotalImageBytes - bytes;
        if (decoded.Length > remaining) throw new FactsPdfException("FPDF1603", "Images exceed MaxTotalImageBytes.", offset);
        var image = PdfImage.FromBytes(decoded, new PdfImageLimits { MaxBytes = (int)Math.Max(1, remaining) }, cancellation);
        if (image.Svg is not null != svg)
            throw new FactsPdfException("FPDF1103", "The media type of an img data URL does not match its content.", offset);
        count++;
        bytes += image.ByteLength;
        loaded.Add(src, image);
        return image;
    }

    // image/svg+xml with an optional UTF-8 charset (or the common misspelling ";utf8") and base64 marker.
    private static bool SvgHeader(ReadOnlySpan<char> header, out bool base64)
    {
        var parameters = header["image/svg+xml".Length..].ToString().ToLowerInvariant();
        base64 = parameters.EndsWith(";base64", StringComparison.Ordinal);
        if (base64) parameters = parameters[..^7];
        return parameters is "" or ";utf8" or ";utf-8" or ";charset=utf8" or ";charset=utf-8" or ";charset=us-ascii";
    }

    // The percent-decoded body, which ends where a fragment starts; the URL parser removes tabs and line breaks.
    private static byte[] SvgBytes(string src, int start, int offset)
    {
        var body = src.AsSpan(start);
        if (body.IndexOf('#') is >= 0 and var fragment) body = body[..fragment];
        var text = System.Text.Encoding.UTF8.GetBytes(body.ToString().Replace("\t", "").Replace("\n", "").Replace("\r", ""));
        var length = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '%' && i + 2 < text.Length && char.IsAsciiHexDigit((char)text[i + 1]) && char.IsAsciiHexDigit((char)text[i + 2]))
            {
                text[length++] = Convert.ToByte(System.Text.Encoding.ASCII.GetString(text, i + 1, 2), 16);
                i += 2;
            }
            else text[length++] = text[i];
        }
        if (length == 0) throw new FactsPdfException("FPDF1103", "img data URL holds no image.", offset);
        return text[..length];
    }

    private static FactsPdfException UnsupportedHeader(int offset) => new("FPDF1103",
        "img data URLs must be data:image/png;base64,..., data:image/jpeg;base64,..., data:image/gif;base64,... or data:image/svg+xml,...; other media types and parameters are not supported.", offset);
}
