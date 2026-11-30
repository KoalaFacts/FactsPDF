using System.Buffers.Binary;
using System.Text;

namespace FactsPDF;

/// <summary>Bounds-checked sfnt table directory, not an outline-program sanitizer (see <see cref="CffOutlines"/> for CFF).</summary>
internal sealed class SfntDirectory
{
    private readonly byte[] data;
    private readonly Dictionary<string, (int Offset, int Length)> tables = new(StringComparer.Ordinal);

    internal SfntDirectory(byte[] data)
    {
        this.data = data;
        Need(data.Length >= 12, "Truncated sfnt header.");
        var flavor = U32(data, 0);
        if (flavor is not (FontContainer.TrueTypeTag or FontContainer.OpenTypeCffTag))
            throw new FactsPdfException("FPDF1502", "Only sfnt fonts with TrueType (glyf) or CFF outlines (plain, in a collection, WOFF or WOFF2) are supported.");
        IsCff = flavor == FontContainer.OpenTypeCffTag;
        var count = U16(data, 4);
        Need(count is > 0 and <= 256 && 12L + 16L * count <= data.Length, "Invalid sfnt directory.");
        var ranges = new List<(int Start, int End)>();
        for (var i = 0; i < count; i++)
        {
            var at = 12 + i * 16;
            var tag = Encoding.ASCII.GetString(data, at, 4);
            var offset = U32(data, at + 8); var length = U32(data, at + 12);
            Need(offset >= 12 + 16 * count && (long)offset + length <= data.Length, "Table lies outside font data.");
            Need(tables.TryAdd(tag, ((int)offset, (int)length)), "Duplicate sfnt table.");
            if (length > 0) ranges.Add(((int)offset, checked((int)((long)offset + length))));
        }
        ranges.Sort((a, b) => a.Start.CompareTo(b.Start));
        for (var i = 1; i < ranges.Count; i++) Need(ranges[i - 1].End <= ranges[i].Start, "Overlapping sfnt tables.");
        if (tables.ContainsKey("CFF2"))
            throw new FactsPdfException("FPDF1502", "Variable CFF2 outlines are not supported; supply a static instance of the font, or one with TrueType or CFF outlines.");
        // The flavor names the outline format: an OpenType CFF font (OTTO) carries a CFF table and no
        // glyf; a TrueType font the reverse.
        Need(IsCff ? tables.ContainsKey("CFF ") && !tables.ContainsKey("glyf") : !tables.ContainsKey("CFF "),
            IsCff ? "An OpenType CFF font (OTTO) needs a CFF table and no glyf table." : "A TrueType font cannot carry a CFF table.");
        // A variable TrueType font prints its default instance (see PdfFont.Axes); gvar needs its fvar.
        Need(tables.ContainsKey("fvar") || !tables.ContainsKey("gvar"), "A gvar table needs an fvar table.");
        foreach (var tag in new[] { "COLR", "CBDT", "sbix", "SVG " })
            if (tables.ContainsKey(tag)) throw new FactsPdfException("FPDF1502", "Color fonts (COLR, CBDT, sbix, SVG) are not supported; supply a font with monochrome outlines.");
    }

    /// <summary>Whether the font has CFF outlines (an OpenType font with the OTTO flavor) rather than TrueType ones.</summary>
    internal bool IsCff { get; }

    internal ReadOnlySpan<byte> Table(string tag, int minimum)
    {
        // The message is built only on failure: an interpolated argument would allocate on every table read.
        if (!tables.TryGetValue(tag, out var t) || t.Length < minimum) Need(false, $"Missing or truncated {tag} table.");
        return data.AsSpan(t.Offset, t.Length);
    }
    internal bool Contains(string tag) => tables.ContainsKey(tag);
    /// <summary>Where a table lies in the font data, or (0, 0) when the font has no such table.</summary>
    internal (int Offset, int Length) Range(string tag) => tables.TryGetValue(tag, out var t) ? t : (0, 0);
    internal static ushort U16(ReadOnlySpan<byte> bytes, int at)
    { Need(at >= 0 && (long)at + 2 <= bytes.Length, "Truncated 16-bit font field."); return BinaryPrimitives.ReadUInt16BigEndian(bytes.Slice(at, 2)); }
    internal static short S16(ReadOnlySpan<byte> bytes, int at) => unchecked((short)U16(bytes, at));
    internal static uint U32(ReadOnlySpan<byte> bytes, int at)
    { Need(at >= 0 && (long)at + 4 <= bytes.Length, "Truncated 32-bit font field."); return BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(at, 4)); }
    internal static void Need([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool condition, string message)
    { if (!condition) throw new FactsPdfException("FPDF1501", message); }
}
