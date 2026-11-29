using System.Globalization;
using System.Text;
using static FactsPDF.SfntDirectory;

namespace FactsPDF;

/// <summary>
/// The CFF (Compact Font Format 1, Adobe TN 5176) outlines of an OpenType font with the OTTO flavor,
/// bounds-checked: the INDEX structures, the Top, Private and FDArray DICTs, the charset and FDSelect of
/// a CID-keyed font, and every Type 2 charstring a glyph's ink bounds are read from. The program is
/// embedded as it is (FontFile3, subtype OpenType); a CID-keyed font's glyphs are shown by CID.
/// </summary>
internal sealed class CffOutlines
{
    private readonly byte[] cff;
    private readonly Index charStrings, globalSubrs;
    private readonly Index[] localSubrs;
    private readonly byte[]? fdSelect;
    private readonly ushort[]? cids;

    private readonly record struct Index(int Count, int OffSize, int OffsetsAt, int DataBase, int End);

    internal CffOutlines(ReadOnlySpan<byte> table, int glyphCount, int unitsPerEm)
    {
        cff = table.ToArray();
        Need(cff.Length >= 4 && cff[0] == 1 && cff[2] >= 4 && cff[2] <= cff.Length && cff[3] is >= 1 and <= 4, "Invalid CFF header.");
        var names = ReadIndex(cff[2]);
        Need(names.Count == 1, "A CFF table in an OpenType font holds exactly one font.");
        var topDicts = ReadIndex(names.End);
        Need(topDicts.Count == 1, "Invalid CFF Top DICT INDEX.");
        var strings = ReadIndex(topDicts.End);
        globalSubrs = ReadIndex(strings.End);
        var top = ReadDict(Element(topDicts, 0));
        if (top.TryGetValue(1206, out var type) && (type.Length != 1 || type[0] != 2))
            throw new FactsPdfException("FPDF1502", "Only Type 2 charstrings are supported in CFF fonts.");
        Need(top.TryGetValue(17, out var charStringsAt) && charStringsAt.Length == 1, "The CFF Top DICT has no CharStrings.");
        charStrings = ReadIndex(Offset(charStringsAt[0]));
        Need(charStrings.Count == glyphCount, "The CFF CharStrings INDEX does not match the maxp glyph count.");
        var hasTopMatrix = top.TryGetValue(1207, out var topMatrix);
        if (top.ContainsKey(1230))
        {
            // A CID-keyed font: per-glyph Private DICTs through FDSelect, glyphs named by CID in the charset.
            Need(top.TryGetValue(1236, out var fdArrayAt) && fdArrayAt.Length == 1, "A CID-keyed CFF font needs FDArray and FDSelect.");
            Need(top.TryGetValue(1237, out var fdSelectAt) && fdSelectAt.Length == 1, "A CID-keyed CFF font needs FDArray and FDSelect.");
            var fdArray = ReadIndex(Offset(fdArrayAt[0]));
            Need(fdArray.Count is > 0 and <= 256, "Invalid CFF FDArray.");
            localSubrs = new Index[fdArray.Count];
            for (var fd = 0; fd < fdArray.Count; fd++)
            {
                var dict = ReadDict(Element(fdArray, fd));
                CheckMatrix(hasTopMatrix ? topMatrix : null, dict.TryGetValue(1207, out var fdMatrix) ? fdMatrix : null, unitsPerEm);
                localSubrs[fd] = PrivateSubrs(dict);
            }
            fdSelect = ReadFdSelect(Offset(fdSelectAt[0]), glyphCount, fdArray.Count);
            Need(top.TryGetValue(15, out var charsetAt) && charsetAt.Length == 1 && charsetAt[0] > 2, "A CID-keyed CFF font needs a charset.");
            cids = ReadCharset(Offset(charsetAt[0]), glyphCount);
        }
        else
        {
            CheckMatrix(hasTopMatrix ? topMatrix : null, null, unitsPerEm);
            localSubrs = [PrivateSubrs(top)];
        }
    }

    /// <summary>Whether the font is CID-keyed: its glyphs are shown by the CID the charset gives them, not by glyph index.</summary>
    internal bool IsCidKeyed => cids is not null;

    /// <summary>The code a PDF CIDFontType0 font shows a glyph by: its CID in a CID-keyed font, else its glyph index.</summary>
    internal ushort CodeFor(ushort glyph) => cids is null ? glyph : cids[glyph];

    // Charstring coordinates are font units only when the FontMatrix scales by 1/unitsPerEm (the Top DICT
    // default, 0.001, for a 1000-unit em; a CID-keyed font's FDArray matrix applies after the Top one).
    private static void CheckMatrix(double[]? top, double[]? fd, int unitsPerEm)
    {
        static bool Plain(double[] m) => m.Length == 6 && m[1] == 0 && m[2] == 0 && m[4] == 0 && m[5] == 0 && m[0] == m[3] && m[0] > 0;
        Need((top is null || top.Length == 6) && (fd is null || fd.Length == 6), "Invalid CFF FontMatrix.");
        if (top is not null && !Plain(top) || fd is not null && !Plain(fd))
            throw new FactsPdfException("FPDF1502", "CFF fonts with a skewed or offset FontMatrix are not supported.");
        var scale = fd is null ? top?[0] ?? 0.001 : top is null ? fd[0] : top[0] * fd[0];
        if (Math.Abs(scale * unitsPerEm - 1) > 1e-6)
            throw new FactsPdfException("FPDF1502", "The CFF FontMatrix does not match the font's unitsPerEm.");
    }

    private Index PrivateSubrs(Dictionary<int, double[]> dict)
    {
        if (!dict.TryGetValue(18, out var privateAt)) return default;
        Need(privateAt.Length == 2, "Invalid CFF Private DICT entry.");
        var size = Offset(privateAt[0]); var at = Offset(privateAt[1]);
        Need((long)at + size <= cff.Length, "The CFF Private DICT lies outside the table.");
        var priv = ReadDict((at, size));
        if (!priv.TryGetValue(19, out var subrs)) return default;
        Need(subrs.Length == 1, "Invalid CFF Subrs entry.");
        return ReadIndex(Offset(at + subrs[0]));
    }

    private byte[] ReadFdSelect(int at, int glyphCount, int fdCount)
    {
        var select = new byte[glyphCount];
        Need(at < cff.Length, "The CFF FDSelect lies outside the table.");
        switch (cff[at])
        {
            case 0:
                Need((long)at + 1 + glyphCount <= cff.Length, "Truncated CFF FDSelect.");
                cff.AsSpan(at + 1, glyphCount).CopyTo(select);
                break;
            case 3:
                var ranges = U16(cff, at + 1);
                Need(ranges > 0 && (long)at + 5 + ranges * 3L <= cff.Length, "Truncated CFF FDSelect.");
                Need(U16(cff, at + 3) == 0 && U16(cff, at + 3 + ranges * 3) == glyphCount, "Invalid CFF FDSelect ranges.");
                for (var r = 0; r < ranges; r++)
                {
                    int first = U16(cff, at + 3 + r * 3), next = U16(cff, at + 3 + (r + 1) * 3);
                    Need(first < next, "Unordered CFF FDSelect ranges.");
                    select.AsSpan(first, next - first).Fill(cff[at + 5 + r * 3]);
                }
                break;
            default: Need(false, "Unsupported CFF FDSelect format."); break;
        }
        foreach (var fd in select) Need(fd < fdCount, "CFF FDSelect names an absent Font DICT.");
        return select;
    }

    private ushort[] ReadCharset(int at, int glyphCount)
    {
        var result = new ushort[glyphCount];
        Need(at < cff.Length, "The CFF charset lies outside the table.");
        var format = cff[at]; var glyph = 1; var p = at + 1;
        if (format == 0)
            for (; glyph < glyphCount; glyph++, p += 2) result[glyph] = U16(cff, p);
        else
        {
            Need(format is 1 or 2, "Unsupported CFF charset format.");
            while (glyph < glyphCount)
            {
                Need(p + (format == 1 ? 3 : 4) <= cff.Length, "Truncated CFF charset.");
                var first = U16(cff, p);
                var left = format == 1 ? cff[p + 2] : U16(cff, p + 2);
                p += format == 1 ? 3 : 4;
                for (var i = 0; i <= left && glyph < glyphCount; i++, glyph++)
                {
                    Need(first + i <= ushort.MaxValue, "Invalid CFF charset range.");
                    result[glyph] = (ushort)(first + i);
                }
            }
        }
        return result;
    }

    private Index ReadIndex(int at)
    {
        var count = U16(cff, at);
        if (count == 0) return new(0, 0, at + 2, at + 2, at + 2);
        Need(at + 3 <= cff.Length, "Truncated CFF INDEX.");
        var offSize = cff[at + 2];
        Need(offSize is >= 1 and <= 4 && (long)at + 3 + (count + 1L) * offSize <= cff.Length, "Invalid CFF INDEX offset size.");
        var offsetsAt = at + 3; var dataBase = offsetsAt + (count + 1) * offSize - 1;
        long previous = 0;
        for (var i = 0; i <= count; i++)
        {
            var offset = ReadOffset(offsetsAt + i * offSize, offSize);
            Need(i == 0 ? offset == 1 : offset >= previous, "Invalid CFF INDEX offsets.");
            previous = offset;
        }
        Need(dataBase + previous <= cff.Length, "A CFF INDEX lies outside the table.");
        return new(count, offSize, offsetsAt, dataBase, (int)(dataBase + previous));
    }

    private (int At, int Length) Element(Index index, int i)
    {
        var start = index.DataBase + (int)ReadOffset(index.OffsetsAt + i * index.OffSize, index.OffSize);
        var end = index.DataBase + (int)ReadOffset(index.OffsetsAt + (i + 1) * index.OffSize, index.OffSize);
        return (start, end - start);
    }

    private long ReadOffset(int at, int size)
    {
        long value = 0;
        for (var i = 0; i < size; i++) value = (value << 8) | cff[at + i];
        return value;
    }

    private int Offset(double value)
    {
        Need(value >= 0 && value < cff.Length && value == Math.Floor(value), "A CFF offset lies outside the table.");
        return (int)value;
    }

    // A DICT: operator (an escaped one as 1200 + its second byte) to operands.
    private Dictionary<int, double[]> ReadDict((int At, int Length) span)
    {
        var result = new Dictionary<int, double[]>();
        var operands = new List<double>(8);
        var at = span.At; var end = span.At + span.Length;
        Need(end <= cff.Length, "A CFF DICT lies outside the table.");
        while (at < end)
        {
            int b0 = cff[at++];
            if (b0 <= 21)
            {
                var key = b0;
                if (b0 == 12) { Need(at < end, "Truncated CFF DICT operator."); key = 1200 + cff[at++]; }
                result[key] = [.. operands];
                operands.Clear();
            }
            else if (b0 == 28) { Need(at + 2 <= end, "Truncated CFF DICT operand."); operands.Add((short)U16(cff, at)); at += 2; }
            else if (b0 == 29) { Need(at + 4 <= end, "Truncated CFF DICT operand."); operands.Add((int)U32(cff, at)); at += 4; }
            else if (b0 == 30) operands.Add(ReadReal(ref at, end));
            else if (b0 is >= 32 and <= 246) operands.Add(b0 - 139);
            else if (b0 is >= 247 and <= 254)
            {
                Need(at < end, "Truncated CFF DICT operand.");
                int b1 = cff[at++];
                operands.Add(b0 <= 250 ? (b0 - 247) * 256 + b1 + 108 : -(b0 - 251) * 256 - b1 - 108);
            }
            else Need(false, "Reserved CFF DICT byte.");
            Need(operands.Count <= 48, "Too many CFF DICT operands.");
        }
        Need(operands.Count == 0, "A CFF DICT ends with operands and no operator.");
        return result;
    }

    private double ReadReal(ref int at, int end)
    {
        var text = new StringBuilder(16);
        while (true)
        {
            Need(at < end && text.Length < 64, "Truncated CFF real number.");
            int b = cff[at++];
            foreach (var nibble in new[] { b >> 4, b & 15 })
            {
                switch (nibble)
                {
                    case <= 9: text.Append((char)('0' + nibble)); break;
                    case 0xa: text.Append('.'); break;
                    case 0xb: text.Append('E'); break;
                    case 0xc: text.Append("E-"); break;
                    case 0xe: text.Append('-'); break;
                    case 0xf:
                        Need(double.TryParse(text.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value), "Invalid CFF real number.");
                        return value;
                    default: Need(false, "Invalid CFF real number."); break;
                }
            }
        }
    }

    /// <summary>The vertical ink bounds of a glyph in font units (its outline's exact extent), or (0, 0) without an outline.</summary>
    internal (double MinY, double MaxY) GlyphVerticalBounds(ushort glyph)
    {
        Need(glyph < charStrings.Count, "Invalid glyph index.");
        var state = new Charstring { Stack = new double[48], MinY = double.MaxValue, MaxY = double.MinValue };
        var (at, length) = Element(charStrings, glyph);
        Run(at, at + length, localSubrs[fdSelect?[glyph] ?? 0], ref state, 0);
        return state.MinY > state.MaxY ? (0, 0) : (state.MinY, state.MaxY);
    }

    private struct Charstring
    {
        internal double[] Stack;
        internal int Count, Stems, Operations;
        internal bool WidthRead, Ended, Open;
        internal double X, Y, MinY, MaxY;
    }

    private static int Bias(int count) => count < 1240 ? 107 : count < 33900 ? 1131 : 32768;

    private void Run(int at, int end, Index local, ref Charstring s, int depth)
    {
        Need(depth <= 10, "CFF subroutines nest too deeply.");
        while (at < end && !s.Ended)
        {
            Need(++s.Operations <= 65536, "A CFF charstring runs too long.");
            int b = cff[at++];
            if (b is >= 32 or 28)
            {
                double value;
                if (b == 28) { Need(at + 2 <= end, "Truncated CFF charstring number."); value = (short)U16(cff, at); at += 2; }
                else if (b <= 246) value = b - 139;
                else if (b <= 254) { Need(at < end, "Truncated CFF charstring number."); int b1 = cff[at++]; value = b <= 250 ? (b - 247) * 256 + b1 + 108 : -(b - 251) * 256 - b1 - 108; }
                else { Need(at + 4 <= end, "Truncated CFF charstring number."); value = (int)U32(cff, at) / 65536d; at += 4; }
                Need(s.Count < 48, "CFF charstring stack overflow.");
                s.Stack[s.Count++] = value;
                continue;
            }
            switch (b)
            {
                case 1 or 3 or 18 or 23: // hstem, vstem, hstemhm, vstemhm
                    Width(ref s, s.Count % 2 == 1);
                    s.Stems += s.Count / 2; s.Count = 0;
                    break;
                case 19 or 20: // hintmask, cntrmask: arguments are an implied vstem
                    Width(ref s, s.Count % 2 == 1);
                    s.Stems += s.Count / 2; s.Count = 0;
                    at += (s.Stems + 7) / 8;
                    break;
                case 21: Width(ref s, s.Count > 2); Need(s.Count >= 2, "CFF rmoveto needs two arguments."); MoveTo(ref s, s.Stack[0], s.Stack[1]); break;
                case 22: Width(ref s, s.Count > 1); Need(s.Count >= 1, "CFF hmoveto needs an argument."); MoveTo(ref s, s.Stack[0], 0); break;
                case 4: Width(ref s, s.Count > 1); Need(s.Count >= 1, "CFF vmoveto needs an argument."); MoveTo(ref s, 0, s.Stack[0]); break;
                case 5: // rlineto
                    for (var i = 0; i + 1 < s.Count; i += 2) Line(ref s, s.Stack[i], s.Stack[i + 1]);
                    s.Count = 0;
                    break;
                case 6 or 7: // hlineto, vlineto: alternating
                    for (var i = 0; i < s.Count; i++)
                        if ((i % 2 == 0) == (b == 6)) Line(ref s, s.Stack[i], 0); else Line(ref s, 0, s.Stack[i]);
                    s.Count = 0;
                    break;
                case 8: // rrcurveto
                    for (var i = 0; i + 5 < s.Count; i += 6) Curve(ref s, s.Stack[i], s.Stack[i + 1], s.Stack[i + 2], s.Stack[i + 3], s.Stack[i + 4], s.Stack[i + 5]);
                    s.Count = 0;
                    break;
                case 24: // rcurveline
                {
                    var i = 0;
                    for (; s.Count - i >= 8; i += 6) Curve(ref s, s.Stack[i], s.Stack[i + 1], s.Stack[i + 2], s.Stack[i + 3], s.Stack[i + 4], s.Stack[i + 5]);
                    if (s.Count - i >= 2) Line(ref s, s.Stack[i], s.Stack[i + 1]);
                    s.Count = 0;
                    break;
                }
                case 25: // rlinecurve
                {
                    var i = 0;
                    for (; s.Count - i >= 8; i += 2) Line(ref s, s.Stack[i], s.Stack[i + 1]);
                    if (s.Count - i >= 6) Curve(ref s, s.Stack[i], s.Stack[i + 1], s.Stack[i + 2], s.Stack[i + 3], s.Stack[i + 4], s.Stack[i + 5]);
                    s.Count = 0;
                    break;
                }
                case 26: // vvcurveto
                {
                    var i = s.Count % 4 == 1 ? 1 : 0; var dx1 = i == 1 ? s.Stack[0] : 0;
                    for (; i + 3 < s.Count; i += 4) { Curve(ref s, dx1, s.Stack[i], s.Stack[i + 1], s.Stack[i + 2], 0, s.Stack[i + 3]); dx1 = 0; }
                    s.Count = 0;
                    break;
                }
                case 27: // hhcurveto
                {
                    var i = s.Count % 4 == 1 ? 1 : 0; var dy1 = i == 1 ? s.Stack[0] : 0;
                    for (; i + 3 < s.Count; i += 4) { Curve(ref s, s.Stack[i], dy1, s.Stack[i + 1], s.Stack[i + 2], s.Stack[i + 3], 0); dy1 = 0; }
                    s.Count = 0;
                    break;
                }
                case 30 or 31: // vhcurveto, hvcurveto: alternating start tangents, an optional last extra delta
                {
                    var horizontal = b == 31;
                    for (var i = 0; s.Count - i >= 4; horizontal = !horizontal)
                    {
                        var last = s.Count - i == 5 ? s.Stack[i + 4] : 0;
                        if (horizontal) Curve(ref s, s.Stack[i], 0, s.Stack[i + 1], s.Stack[i + 2], last, s.Stack[i + 3]);
                        else Curve(ref s, 0, s.Stack[i], s.Stack[i + 1], s.Stack[i + 2], s.Stack[i + 3], last);
                        i += s.Count - i == 5 ? 5 : 4;
                    }
                    s.Count = 0;
                    break;
                }
                case 10 or 29: // callsubr, callgsubr
                {
                    Need(s.Count > 0, "A CFF subroutine call needs an index.");
                    var subrs = b == 10 ? local : globalSubrs;
                    var index = (int)s.Stack[--s.Count] + Bias(subrs.Count);
                    Need(index >= 0 && index < subrs.Count, "A CFF charstring calls an absent subroutine.");
                    var (subAt, subLength) = Element(subrs, index);
                    Run(subAt, subAt + subLength, local, ref s, depth + 1);
                    break;
                }
                case 11: return; // return
                case 14: // endchar
                    if (!s.WidthRead && s.Count is 1 or 5) { Shift(ref s); s.WidthRead = true; }
                    if (s.Count == 4)
                        throw new FactsPdfException("FPDF1502", "CFF accented glyphs built with endchar (seac) are not supported.");
                    s.Ended = true;
                    break;
                case 12:
                {
                    Need(at < end, "Truncated CFF charstring operator.");
                    int b1 = cff[at++];
                    var a = s.Stack;
                    switch (b1)
                    {
                        case 35: // flex
                            Need(s.Count >= 13, "CFF flex needs 13 arguments.");
                            Curve(ref s, a[0], a[1], a[2], a[3], a[4], a[5]); Curve(ref s, a[6], a[7], a[8], a[9], a[10], a[11]);
                            break;
                        case 34: // hflex
                            Need(s.Count >= 7, "CFF hflex needs 7 arguments.");
                            Curve(ref s, a[0], 0, a[1], a[2], a[3], 0); Curve(ref s, a[4], 0, a[5], -a[2], a[6], 0);
                            break;
                        case 36: // hflex1
                            Need(s.Count >= 9, "CFF hflex1 needs 9 arguments.");
                            Curve(ref s, a[0], a[1], a[2], a[3], a[4], 0); Curve(ref s, a[5], 0, a[6], a[7], a[8], -(a[1] + a[3] + a[7]));
                            break;
                        case 37: // flex1
                        {
                            Need(s.Count >= 11, "CFF flex1 needs 11 arguments.");
                            var dx = a[0] + a[2] + a[4] + a[6] + a[8]; var dy = a[1] + a[3] + a[5] + a[7] + a[9];
                            var horizontal = Math.Abs(dx) > Math.Abs(dy);
                            Curve(ref s, a[0], a[1], a[2], a[3], a[4], a[5]);
                            Curve(ref s, a[6], a[7], a[8], a[9], horizontal ? a[10] : -dx, horizontal ? -dy : a[10]);
                            break;
                        }
                        default:
                            throw new FactsPdfException("FPDF1502", $"The CFF charstring operator 12 {b1} (arithmetic or storage) is not supported.");
                    }
                    s.Count = 0;
                    break;
                }
                default: Need(false, "Reserved CFF charstring operator."); break;
            }
        }
    }

    // The first stack-clearing operator may carry the glyph's advance before its arguments.
    private static void Width(ref Charstring s, bool present)
    {
        if (s.WidthRead) return;
        s.WidthRead = true;
        if (present) Shift(ref s);
    }

    private static void Shift(ref Charstring s)
    {
        Array.Copy(s.Stack, 1, s.Stack, 0, s.Count - 1);
        s.Count--;
    }

    private static void MoveTo(ref Charstring s, double dx, double dy)
    {
        s.X += dx; s.Y += dy; s.Count = 0; s.Open = false;
    }

    // A contour's first point counts once something is drawn from it.
    private static void Start(ref Charstring s)
    {
        if (s.Open) return;
        s.Open = true; Include(ref s, s.Y);
    }

    private static void Include(ref Charstring s, double y)
    {
        if (y < s.MinY) s.MinY = y;
        if (y > s.MaxY) s.MaxY = y;
    }

    private static void Line(ref Charstring s, double dx, double dy)
    {
        Start(ref s);
        s.X += dx; s.Y += dy;
        Include(ref s, s.Y);
    }

    // A cubic Bézier's vertical extent: its end points and the extrema where dy/dt is zero inside the segment.
    private static void Curve(ref Charstring s, double dx1, double dy1, double dx2, double dy2, double dx3, double dy3)
    {
        Start(ref s);
        var y0 = s.Y; var y1 = y0 + dy1; var y2 = y1 + dy2; var y3 = y2 + dy3;
        s.X += dx1 + dx2 + dx3; s.Y = y3;
        Include(ref s, y3);
        double a = y1 - y0, b = y2 - y1, c = y3 - y2;
        var qa = a - 2 * b + c; var qb = 2 * (b - a); var qc = a;
        if (Math.Abs(qa) < 1e-12)
        {
            if (Math.Abs(qb) > 1e-12) Extremum(ref s, -qc / qb, y0, y1, y2, y3);
            return;
        }
        var discriminant = qb * qb - 4 * qa * qc;
        if (discriminant < 0) return;
        var root = Math.Sqrt(discriminant);
        Extremum(ref s, (-qb + root) / (2 * qa), y0, y1, y2, y3);
        Extremum(ref s, (-qb - root) / (2 * qa), y0, y1, y2, y3);
    }

    private static void Extremum(ref Charstring s, double t, double y0, double y1, double y2, double y3)
    {
        if (t is <= 0 or >= 1) return;
        var u = 1 - t;
        Include(ref s, u * u * u * y0 + 3 * u * u * t * y1 + 3 * u * t * t * y2 + t * t * t * y3);
    }
}
