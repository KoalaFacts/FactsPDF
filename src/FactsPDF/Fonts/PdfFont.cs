using System.IO.Compression;
using System.Text;
using static FactsPDF.SfntDirectory;

namespace FactsPDF;

/// <summary>Immutable explicitly supplied font with TrueType or CFF outlines (a plain sfnt, one face of a collection, WOFF or WOFF2); a variable TrueType font prints its default instance. No filesystem or network discovery.</summary>
/// <remarks>Thread-safe. Reuse one instance across conversions: full (non-subset) embedding compresses the font
/// program on first use and keeps that compressed copy for the lifetime of the instance.</remarks>
public sealed class PdfFont
{
    /// <summary>Default maximum font file size accepted by <see cref="FromBytes(ReadOnlySpan{byte}, int, CancellationToken)"/> and the other loaders (32 MiB).</summary>
    public const int DefaultMaxBytes = 33_554_432;
    private readonly byte[] data;
    private readonly UnicodeCmap cmap;
    private readonly ushort[] advances;
    private readonly double scale;
    /// <summary>PostScript name from the font's name table.</summary>
    public string PostScriptName { get; }
    /// <summary>Family name from the font's name table: the typographic family (name ID 16), else the family (ID 1), else <see cref="PostScriptName"/>.</summary>
    public string FamilyName { get; }
    /// <summary>The legacy family name (name ID 1) when the name table has one; CSS also matches the font by it.</summary>
    internal string? LegacyFamilyName { get; }
    /// <summary>Full font name (name ID 4) when the name table has one; <c>local()</c> in <c>@font-face</c> matches it.</summary>
    internal string? FullName { get; }
    /// <summary>Weight class from the OS/2 table (1 to 1000; 400 when the table records none).</summary>
    public int Weight { get; }
    /// <summary>Width from the OS/2 width class as a CSS font-stretch percentage (50 to 200; 100 is normal).</summary>
    public double Stretch { get; }
    /// <summary>Whether the OS/2 table marks the face italic or oblique.</summary>
    public bool IsItalic => Slant != FontSlant.Normal;
    internal FontSlant Slant { get; }
    /// <summary>Size of the font file in bytes.</summary>
    public int ByteLength => data.Length;
    internal ReadOnlySpan<byte> Data => data;
    // The zlib-compressed font program for full (non-subset) embedding. The font is immutable and zlib
    // output is deterministic for identical input, so the result is computed once and shared by every
    // conversion that embeds the whole font. Racing first conversions may each compress; one result wins.
    private byte[]? compressedData;
    internal SfntDirectory Directory { get; }
    /// <summary>The CFF outlines of an OpenType CFF (OTTO) font, embedded whole as FontFile3; null for TrueType outlines.</summary>
    internal CffOutlines? Cff { get; }
    /// <summary>The variation axes of a variable font (fvar), whose glyf, hmtx and metrics are its default instance; null for a static font.</summary>
    internal VariationAxis[]? Axes { get; }
    internal bool AllowsSubsetting => (U16(Directory.Table("OS/2", 10), 8) & 256) == 0;
    internal double Ascent1000 { get; }
    internal double Descent1000 { get; }
    /// <summary>The line gap Chrome adds to ascent and descent for line-height:normal (hhea lineGap, or OS/2 typoLineGap with USE_TYPO_METRICS).</summary>
    internal double LineGap1000 { get; }
    // The same three values as DirectWrite reports them to Chrome on Windows.
    private readonly double winAscent1000;
    private readonly double winDescent1000;
    private readonly double winLineGap1000;
    // And the hhea values, which Chrome on macOS uses even when the font sets USE_TYPO_METRICS.
    private readonly double hheaAscent1000;
    private readonly double hheaDescent1000;
    private readonly double hheaLineGap1000;
    internal double CapHeight1000 { get; }
    /// <summary>OS/2 xAvgCharWidth, which Chrome sizes text fields by.</summary>
    internal double AverageCharWidth1000 { get; }
    internal double XHeight1000 { get; }
    internal double XMin1000 { get; }
    internal double YMin1000 { get; }
    internal double XMax1000 { get; }
    internal double YMax1000 { get; }
    internal double ItalicAngle { get; }

    // A synthetic view (Chrome's fake bold and fake italic) shares the program, metrics and advances
    // of the font it was made from; only how its glyphs are painted differs (see Synthetic).
    private readonly PdfFont? program;
    private PdfFont?[]? views;
    /// <summary>The font whose program is embedded for this font: itself, or the font a synthetic view was made from.</summary>
    internal PdfFont Program => program ?? this;
    /// <summary>Glyphs are emboldened as Chrome fakes a bold face: outlines stroked as well as filled (see <see cref="FakeBoldStrokeWidth"/>).</summary>
    internal bool SyntheticBold { get; }
    /// <summary>Glyphs are slanted as Chrome fakes an italic face: a horizontal skew of one quarter, advances unchanged.</summary>
    internal bool SyntheticItalic { get; }

    /// <summary>
    /// This font drawn with Chrome's synthesized bold and/or italic. One shared instance per program
    /// and combination, so equal requests coalesce into runs and share one embedded font.
    /// </summary>
    internal PdfFont Synthetic(bool bold, bool italic)
    {
        if (program is not null) return program.Synthetic(bold || SyntheticBold, italic || SyntheticItalic);
        if (!bold && !italic) return this;
        var index = (bold ? 1 : 0) | (italic ? 2 : 0);
        var cache = Volatile.Read(ref views) ?? Interlocked.CompareExchange(ref views, new PdfFont?[4], null) ?? views!;
        return Volatile.Read(ref cache[index]) ?? Interlocked.CompareExchange(ref cache[index], new PdfFont(this, bold, italic), null) ?? cache[index]!;
    }

    /// <summary>
    /// The stroke width (in points) of a fake bold glyph at a font size in points: a 32nd of the size at
    /// every size. Chrome prints fake bold as a Type3 font whose glyphs Skia emboldens once at the
    /// font's units-per-em size, where SkScalerContext's kStdFakeBoldInterpKeys/Values ratio is 1/32
    /// (its 1/24 for small screen text never applies in print); DejaVu Sans "i" grows from 193..377 to
    /// 161..409 of 2048 units. Stroked with the fill, the outline grows by half the width on each side.
    /// </summary>
    internal static double FakeBoldStrokeWidth(double fontSize) => fontSize / 32;

    /// <summary>The horizontal skew of Chrome's fake italic (Skia setSkewX(-1/4) in y-down space): x grows by a quarter of y.</summary>
    internal const double FakeItalicSkew = 0.25;

    private PdfFont(PdfFont original, bool bold, bool italic)
    {
        program = original; SyntheticBold = bold; SyntheticItalic = italic;
        data = original.data; cmap = original.cmap; advances = original.advances; scale = original.scale;
        PostScriptName = original.PostScriptName; FamilyName = original.FamilyName;
        LegacyFamilyName = original.LegacyFamilyName; FullName = original.FullName;
        Weight = original.Weight; Stretch = original.Stretch; Slant = original.Slant;
        Directory = original.Directory; Cff = original.Cff; Axes = original.Axes;
        Ascent1000 = original.Ascent1000; Descent1000 = original.Descent1000; LineGap1000 = original.LineGap1000;
        winAscent1000 = original.winAscent1000; winDescent1000 = original.winDescent1000; winLineGap1000 = original.winLineGap1000;
        hheaAscent1000 = original.hheaAscent1000; hheaDescent1000 = original.hheaDescent1000; hheaLineGap1000 = original.hheaLineGap1000;
        CapHeight1000 = original.CapHeight1000; XHeight1000 = original.XHeight1000;
        XMin1000 = original.XMin1000; YMin1000 = original.YMin1000; XMax1000 = original.XMax1000; YMax1000 = original.YMax1000;
        ItalicAngle = original.ItalicAngle;
    }

    /// <summary>The ascent, descent and line gap Chrome on a platform uses for this font at a size in CSS pixels.</summary>
    internal FontVerticalMetrics VerticalMetrics(ChromePlatform platform, double pixels)
    {
        if (platform == ChromePlatform.Windows)
            return new(winAscent1000 / 1000 * pixels, -winDescent1000 / 1000 * pixels, winLineGap1000 / 1000 * pixels);
        if (platform != ChromePlatform.MacOS)
            return new(Ascent1000 / 1000 * pixels, -Descent1000 / 1000 * pixels, LineGap1000 / 1000 * pixels);
        var metrics = new FontVerticalMetrics(hheaAscent1000 / 1000 * pixels, -hheaDescent1000 / 1000 * pixels, hheaLineGap1000 / 1000 * pixels);
        if (FamilyName is not ("Times" or "Helvetica" or "Courier")) return metrics;
        // Blink's FontMetrics::AscentDescentWithHacks brings these three families closer to their Microsoft
        // counterparts: 15% of the rounded height goes on top of the rounded ascent.
        var (ascent, descent, _) = metrics.Rounded();
        return metrics with { Ascent = ascent + Math.Floor((ascent + descent) * 0.15 + 0.5) };
    }

    internal ReadOnlySpan<byte> CompressedData(CancellationToken cancellation)
    {
        if (program is not null) return program.CompressedData(cancellation);
        return CompressProgram(cancellation);
    }

    private ReadOnlySpan<byte> CompressProgram(CancellationToken cancellation)
    {
        var cached = Volatile.Read(ref compressedData);
        if (cached is not null) return cached;
        using var compressed = new MemoryStream(data.Length / 2 + 64);
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            for (var at = 0; at < data.Length; at += 16384)
            {
                cancellation.ThrowIfCancellationRequested();
                zlib.Write(data, at, Math.Min(16384, data.Length - at));
            }
        return Interlocked.CompareExchange(ref compressedData, compressed.ToArray(), null) ?? compressedData!;
    }

    private PdfFont(byte[] ownedBytes, CancellationToken cancellation)
    {
        data = ownedBytes;
        var sfnt = Directory = new SfntDirectory(data);
        // CFF fonts carry the version 0.5 maxp (glyph count only); TrueType fonts version 1.0.
        var head = sfnt.Table("head", 54); var hhea = sfnt.Table("hhea", 36); var maxp = sfnt.Table("maxp", sfnt.IsCff ? 6 : 32);
        Need(U32(head, 0) == 0x00010000 && U32(head, 12) == 0x5f0f3cf5 && U16(head, 18) is >= 16 and <= 16384 && S16(head, 52) == 0, "Invalid head version or metrics.");
        Need(U32(maxp, 0) == (sfnt.IsCff ? 0x00005000u : 0x00010000u) && U32(hhea, 0) == 0x00010000 && S16(hhea, 32) == 0, "Invalid sfnt metrics version.");
        var glyphs = U16(maxp, 4); var metrics = U16(hhea, 34);
        Need(glyphs > 0 && metrics > 0 && metrics <= glyphs, "Invalid glyph/metric count.");
        scale = 1000d / U16(head, 18);
        XMin1000 = S16(head, 36) * scale; YMin1000 = S16(head, 38) * scale;
        XMax1000 = S16(head, 40) * scale; YMax1000 = S16(head, 42) * scale;
        Need(XMin1000 <= XMax1000 && YMin1000 <= YMax1000, "Invalid font bounding box.");
        var hmtx = sfnt.Table("hmtx", metrics * 4 + (glyphs - metrics) * 2);
        advances = new ushort[glyphs];
        for (var i = 0; i < glyphs; i++) advances[i] = U16(hmtx, Math.Min(i, metrics - 1) * 4);
        var os2 = sfnt.Table("OS/2", 68); var version = U16(os2, 0); var embedding = U16(os2, 8);
        var requiredLength = version switch { 0 => 68, 1 => 86, 2 or 3 or 4 => 96, 5 => 100, _ => int.MaxValue };
        Need(os2.Length >= requiredLength, "Unsupported OS/2 version or truncated version-specific fields.");
        // Preview-and-print requires read-only document handling that this renderer does not implement.
        // Conservatively decline restricted, preview-only, bitmap-only and unknown permission bits.
        if ((embedding & 0x000e) is not (0 or 8) || (embedding & ~0x010e) != 0)
            throw new FactsPdfException("FPDF1505", "Font embedding permissions are restricted, preview-only, bitmap-only or unsupported. Supply an appropriately licensed installable/editable font.");
        var ascent = (int)S16(hhea, 4); var descent = (int)S16(hhea, 6); var lineGap = (int)S16(hhea, 8);
        (hheaAscent1000, hheaDescent1000, hheaLineGap1000) = (ascent * scale, descent * scale, Math.Max(0, lineGap) * scale);
        var typographic = os2.Length >= 78 && (U16(os2, 62) & 0x80) != 0;
        if (typographic)
        { ascent = S16(os2, 68); descent = S16(os2, 70); lineGap = S16(os2, 72); }
        Need(ascent > 0 && descent <= 0, "Invalid vertical font metrics.");
        // macOS reads hhea even under USE_TYPO_METRICS; a font that leaves it unusable keeps the values above.
        if (hheaAscent1000 <= 0) (hheaAscent1000, hheaDescent1000, hheaLineGap1000) = (ascent * scale, descent * scale, Math.Max(0, lineGap) * scale);
        Ascent1000 = ascent * scale; Descent1000 = descent * scale; LineGap1000 = Math.Max(0, lineGap) * scale;
        (winAscent1000, winDescent1000, winLineGap1000) = (Ascent1000, Descent1000, LineGap1000);
        // Without USE_TYPO_METRICS, DirectWrite takes the OS/2 Windows ascent and descent, and keeps of the hhea
        // line gap what makes the line as tall as hhea's. A font that leaves both zero keeps hhea's.
        int windowsAscent = os2.Length >= 78 ? U16(os2, 74) : 0, windowsDescent = os2.Length >= 78 ? U16(os2, 76) : 0;
        if (!typographic && (windowsAscent | windowsDescent) != 0)
        {
            var gap = Math.Max(0, lineGap) + ascent - descent - windowsAscent - windowsDescent;
            (winAscent1000, winDescent1000, winLineGap1000) = (windowsAscent * scale, -windowsDescent * scale, Math.Max(0, gap) * scale);
        }
        AverageCharWidth1000 = S16(os2, 2) * scale;
        CapHeight1000 = version >= 2 && os2.Length >= 90 && S16(os2, 88) > 0 ? S16(os2, 88) * scale : Ascent1000;
        if (sfnt.Contains("post")) ItalicAngle = unchecked((int)U32(sfnt.Table("post", 16), 4)) / 65536d;
        if (sfnt.IsCff) Cff = new CffOutlines(sfnt.Table("CFF ", 4), glyphs, U16(head, 18));
        else
        {
            var longLoca = S16(head, 50); Need(longLoca is 0 or 1, "Unsupported loca representation.");
            var loca = sfnt.Table("loca", (glyphs + 1) * (longLoca == 1 ? 4 : 2)); var glyf = sfnt.Table("glyf", 0);
            long previous = 0;
            for (var i = 0; i <= glyphs; i++)
            {
                if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
                long offset = longLoca == 1 ? U32(loca, i * 4) : U16(loca, i * 2) * 2L;
                Need(offset >= previous && offset <= glyf.Length && (offset == previous || offset - previous >= 10 || i == 0), "Invalid loca/glyf range."); previous = offset;
            }
        }
        if (sfnt.Contains("fvar")) Axes = VariationAxis.Read(sfnt.Table("fvar", 16));
        cmap = new UnicodeCmap(sfnt.Table("cmap", 4), glyphs, cancellation);
        // The x-height vertical-align:middle centres on, as Skia reads it: OS/2 sxHeight, else the
        // ink top of the "x" glyph, else Blink's 0.56 of the ascent.
        var x = cmap.GlyphFor('x');
        XHeight1000 = version >= 2 && S16(os2, 86) > 0 ? S16(os2, 86) * scale
            : x != 0 && GlyphVerticalBounds1000(x).MaxY > 0 ? GlyphVerticalBounds1000(x).MaxY
            : Ascent1000 * 0.56;
        var names = sfnt.Table("name", 6);
        PostScriptName = ReadName(names);
        LegacyFamilyName = ReadNameString(names, 1);
        FamilyName = ReadNameString(names, 16) ?? LegacyFamilyName ?? PostScriptName;
        FullName = ReadNameString(names, 4);
        // What CSS font matching reads from an installed face: OS/2 weight and width classes and
        // the italic (bit 0) or oblique (bit 9, OS/2 version 4 and later) selection flags.
        var weightClass = U16(os2, 4);
        Weight = weightClass is >= 1 and <= 1000 ? weightClass : 400;
        Stretch = U16(os2, 6) switch { 1 => 50, 2 => 62.5, 3 => 75, 4 => 87.5, 6 => 112.5, 7 => 125, 8 => 150, 9 => 200, _ => 100 };
        var selection = U16(os2, 62);
        Slant = (selection & 1) != 0 ? FontSlant.Italic : version >= 4 && (selection & 0x200) != 0 ? FontSlant.Oblique : FontSlant.Normal;
    }

    /// <summary>Copies and validates a font with TrueType or CFF outlines: a plain sfnt, WOFF, WOFF2, or the first face of a collection.</summary>
    /// <param name="source">Font file bytes. CFF2-outline and color fonts are rejected; a variable TrueType font prints its default instance.</param>
    /// <param name="maxBytes">Maximum accepted size in bytes, of the file and of the decoded font; must be positive.</param>
    /// <param name="cancellationToken">Cancels validation.</param>
    /// <returns>An immutable font that can be shared across conversions and threads.</returns>
    /// <exception cref="FactsPdfException">The bytes are not a supported font or exceed <paramref name="maxBytes"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxBytes"/> is less than 1.</exception>
    public static PdfFont FromBytes(ReadOnlySpan<byte> source, int maxBytes = DefaultMaxBytes,
        CancellationToken cancellationToken = default)
        => FromCollection(source, 0, maxBytes, cancellationToken);

    /// <summary>Copies and validates one face of a TrueType collection (TTC); for any other format only face 0 exists.</summary>
    /// <param name="source">Font file bytes.</param>
    /// <param name="faceIndex">Zero-based face index; <see cref="CountFaces"/> gives the number of faces.</param>
    /// <param name="maxBytes">Maximum accepted size in bytes, of the file and of the extracted face; must be positive.</param>
    /// <param name="cancellationToken">Cancels validation.</param>
    /// <returns>An immutable font that can be shared across conversions and threads.</returns>
    /// <exception cref="FactsPdfException">The face does not exist, or is not a supported font.</exception>
    public static PdfFont FromCollection(ReadOnlySpan<byte> source, int faceIndex, int maxBytes = DefaultMaxBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(faceIndex);
        cancellationToken.ThrowIfCancellationRequested();
        if (source.Length > maxBytes) throw new FactsPdfException("FPDF1503", "Font exceeds its byte limit.");
        return new PdfFont(FontContainer.Decode(source.ToArray(), faceIndex, maxBytes, cancellationToken), cancellationToken);
    }

    /// <summary>The number of faces in a font file: the face count of a TrueType collection, or 1 for any other font.</summary>
    /// <param name="source">Font file bytes.</param>
    /// <exception cref="FactsPdfException">The collection header is invalid.</exception>
    public static int CountFaces(ReadOnlySpan<byte> source) => FontContainer.FaceCount(source);

    /// <summary>Reads at most <paramref name="maxBytes"/> + 1 bytes from a stream, then validates them as a static TrueType-outline font (plain, WOFF, WOFF2 or the first face of a collection).</summary>
    /// <param name="source">Readable stream positioned at the font data. It is not closed.</param>
    /// <param name="maxBytes">Maximum accepted size in bytes; must be positive.</param>
    /// <param name="cancellationToken">Cancels reading and validation.</param>
    /// <returns>An immutable font that can be shared across conversions and threads.</returns>
    /// <exception cref="FactsPdfException">The bytes are not a supported font or exceed <paramref name="maxBytes"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxBytes"/> is less than 1.</exception>
    public static PdfFont FromStream(Stream source, int maxBytes = DefaultMaxBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!source.CanRead) throw new ArgumentException("Font stream must be readable.", nameof(source));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        cancellationToken.ThrowIfCancellationRequested();
        using var buffer = new MemoryStream(Math.Min(maxBytes, 8192));
        var chunk = new byte[8192];
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = source.Read(chunk, 0, (int)Math.Min(chunk.Length, (long)maxBytes - buffer.Length + 1));
            if (count == 0) break;
            if (buffer.Length + count > maxBytes) throw new FactsPdfException("FPDF1503", "Font exceeds its byte limit.");
            buffer.Write(chunk, 0, count);
        }
        return new PdfFont(FontContainer.Decode(buffer.ToArray(), 0, maxBytes, cancellationToken), cancellationToken);
    }
    /// <summary>Reads and validates a static TrueType-outline font file (plain, WOFF, WOFF2 or the first face of a collection).</summary>
    /// <param name="path">Path of the font file; only this file is read.</param>
    /// <param name="maxBytes">Maximum accepted size in bytes; must be positive.</param>
    /// <param name="cancellationToken">Cancels reading and validation.</param>
    /// <returns>An immutable font that can be shared across conversions and threads.</returns>
    /// <exception cref="FactsPdfException">The file is not a supported font or exceeds <paramref name="maxBytes"/>.</exception>
    public static PdfFont FromFile(string path, int maxBytes = DefaultMaxBytes, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);
        return FromStream(file, maxBytes, cancellationToken);
    }

    internal ushort GlyphFor(int scalar) => cmap.GlyphFor(scalar);

    // The OpenType layout data (GSUB, GPOS, GDEF, legacy kern) read on first use and kept for the life of
    // the program; NoLayout marks a font that has none, so a font without these tables costs nothing.
    private static readonly object NoLayout = new();
    private object? layout;

    /// <summary>The font's substitution and positioning data for shaping, or null when it has none (a synthetic view shares its program's).</summary>
    internal FontLayout? Layout
    {
        get
        {
            if (program is not null) return program.Layout;
            var current = Volatile.Read(ref layout);
            if (current is null)
            {
                current = (object?)FontLayout.Create(this, data, Directory, scale) ?? NoLayout;
                current = Interlocked.CompareExchange(ref layout, current, null) ?? current;
            }
            return current as FontLayout;
        }
    }
    internal double Width1000(ushort glyph) => glyph < advances.Length ? advances[glyph] * scale : throw new FactsPdfException("FPDF1501", "Invalid glyph index.");

    // The validated TrueType loca/glyf header records per-glyph ink bounds.
    // Use the actual glyphs in each linked run rather than the font-wide head
    // box: tall accents remain clickable without overlapping nearby links.
    internal (double MinY, double MaxY) GlyphVerticalBounds1000(ushort glyph)
    {
        if (glyph >= advances.Length)
            throw new FactsPdfException("FPDF1501", "Invalid glyph index.");
        if (Cff is not null)
        {
            var (minY, maxY) = Cff.GlyphVerticalBounds(glyph);
            return (minY * scale, maxY * scale);
        }
        var longLoca = S16(Directory.Table("head", 54), 50) == 1;
        var loca = Directory.Table("loca", (advances.Length + 1) * (longLoca ? 4 : 2));
        long start = longLoca ? U32(loca, glyph * 4) : U16(loca, glyph * 2) * 2L;
        long end = longLoca ? U32(loca, (glyph + 1) * 4) : U16(loca, (glyph + 1) * 2) * 2L;
        if (start == end) return (0, 0); // e.g. a whitespace glyph
        var outline = Directory.Table("glyf", 0);
        Need(end - start >= 10 && end <= outline.Length, "Invalid glyph bounds.");
        var minimum = S16(outline, checked((int)start) + 4) * scale;
        var maximum = S16(outline, checked((int)start) + 8) * scale;
        Need(minimum <= maximum, "Inverted glyph vertical bounds.");
        return (minimum, maximum);
    }

    private static string ReadName(ReadOnlySpan<byte> name)
    {
        var count = U16(name, 2); var storage = U16(name, 4);
        Need(6L + count * 12L <= name.Length && storage >= 6 + count * 12 && storage <= name.Length, "Invalid font name records.");
        string? chosen = null; var best = -1;
        for (var i = 0; i < count; i++)
        {
            var at = 6 + i * 12; var platform = U16(name, at); var encoding = U16(name, at + 2);
            var length = U16(name, at + 8); var offset = storage + U16(name, at + 10);
            Need((long)offset + length <= name.Length, "Font name lies outside string storage.");
            if (U16(name, at + 6) != 6) continue;
            var unicode = platform == 0 || platform == 3 && encoding is 1 or 10;
            if (!unicode && !(platform == 1 && encoding == 0)) continue;
            Need(!unicode || length % 2 == 0, "Invalid UTF-16 font name length.");
            var text = unicode ? Encoding.BigEndianUnicode.GetString(name.Slice(offset, length)) : Encoding.ASCII.GetString(name.Slice(offset, length));
            if (text.Length is < 1 or > 63 || !text.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '+')) continue;
            var score = (unicode ? 2 : 0) + (platform == 3 ? 1 : 0);
            if (score > best) { chosen = text; best = score; }
        }
        if (chosen is null) throw new FactsPdfException("FPDF1502", "A supported ASCII PostScript name is required.");
        return chosen;
    }

    // A name-table string, preferring the Windows English (US) record as fontconfig and Chrome do,
    // then any other Windows or Unicode record, then Macintosh Roman. Null when no record has it.
    // ReadName has already checked that every record lies inside the string storage.
    private static string? ReadNameString(ReadOnlySpan<byte> name, int nameId)
    {
        var count = U16(name, 2); var storage = U16(name, 4);
        string? chosen = null; var best = -1;
        for (var i = 0; i < count; i++)
        {
            var at = 6 + i * 12;
            if (U16(name, at + 6) != nameId) continue;
            var platform = U16(name, at); var encoding = U16(name, at + 2); var language = U16(name, at + 4);
            var length = U16(name, at + 8); var offset = storage + U16(name, at + 10);
            var unicode = platform == 0 || platform == 3 && encoding is 0 or 1 or 10;
            if (!unicode && !(platform == 1 && encoding == 0) || unicode && length % 2 != 0) continue;
            var score = platform == 3 ? language == 0x409 ? 4 : 3 : platform == 0 ? 2 : 1;
            if (score <= best) continue;
            var text = (unicode ? Encoding.BigEndianUnicode.GetString(name.Slice(offset, length))
                : Encoding.Latin1.GetString(name.Slice(offset, length))).Trim();
            if (text.Length == 0) continue;
            chosen = text; best = score;
        }
        return chosen;
    }
}
