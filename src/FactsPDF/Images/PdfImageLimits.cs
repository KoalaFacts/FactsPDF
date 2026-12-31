namespace FactsPDF;

/// <summary>Independent bounds for explicitly supplied image bytes and validation work.</summary>
public sealed record PdfImageLimits
{
    /// <summary>Maximum encoded image size in bytes (8 MiB by default).</summary>
    public int MaxBytes { get; init; } = 8_388_608;
    /// <summary>Maximum width or height in pixels.</summary>
    public int MaxDimension { get; init; } = 8_192;
    /// <summary>Maximum width × height of a PNG or GIF in pixels. A JPEG has its own bound, <see cref="MaxJpegPixels"/>.</summary>
    public int MaxPixels { get; init; } = 16_777_216;
    /// <summary>Maximum decoded sample bytes of a PNG or GIF, including any alpha channel. A JPEG has its own bound,
    /// <see cref="MaxJpegDecodedBytes"/>.</summary>
    public int MaxDecodedBytes { get; init; } = 50_331_648;
    /// <summary>Maximum width × height of a JPEG in pixels (8192 × 6144, a 50-megapixel photo, by default). It is
    /// higher than <see cref="MaxPixels"/> because a JPEG is validated and embedded without expanding its samples.</summary>
    public int MaxJpegPixels { get; init; } = 50_331_648;
    /// <summary>Maximum sample bytes a JPEG stands for: width × height × components.</summary>
    public int MaxJpegDecodedBytes { get; init; } = 150_994_944;
    /// <summary>Maximum 8 × 8 JPEG blocks validated per image, including padded edge blocks.</summary>
    public int MaxMcuBlocks { get; init; } = 2_400_000;
}
