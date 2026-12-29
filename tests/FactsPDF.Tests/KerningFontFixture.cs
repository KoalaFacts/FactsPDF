using System.Text;

namespace FactsPDF.Tests;

// Original test data builder: rectangular outlines, not a third-party font. The advances (2048 units per em) and
// kerning pairs copy the numbers of the glyphs the Chrome kerning reference uses, so a page laid out with this
// font must land on Chrome's measured positions. No font file is distributed.
internal static class KerningFontFixture
{
    internal enum Kerning { GposClasses, GposPairs, LegacyKernTable, LegacyKernTableBesideGpos, None }

    // Glyph id, character and advance; glyph 0 is .notdef.
    private static readonly (int Scalar, int Advance)[] Glyphs =
    [
        (0, 1000), (' ', 651), ('.', 651), ('A', 1401), ('V', 1401), ('T', 1251), ('o', 1253), ('W', 2025), ('a', 1255),
        ('L', 1141), ('P', 1235), ('F', 1178), ('f', 721), ('i', 569), ('l', 569), ('c', 1126), ('e', 1260), ('y', 1212),
        ('t', 803), ('s', 1067), ('E', 1294), ('|', 690), (0xFB01, 1290), (0xFB03, 1980), (0xFB00, 1411), ('-', 739), (0xDF, 1290),
    ];
    internal const int UnitsPerEm = 2048;
    private const ushort Period = 2, A = 3, V = 4, T = 5, O = 6, W = 7, LowerA = 8, L = 9, P = 10, F = 11, LowerF = 12, LowerI = 13,
        Y = 17, Fi = 22, Ffi = 23, Ff = 24;

    // First glyph, second glyph, kerning in font units: Chrome's DejaVu Sans values for these pairs.
    internal static readonly (ushort First, ushort Second, short Value)[] Pairs =
    [
        (A, V, -131), (A, T, -159), (V, A, -131), (V, Period, -264), (T, O, -348), (T, LowerA, -339), (T, Y, -319), (T, Period, -243),
        (W, LowerA, -131), (W, A, -112), (L, T, -282), (P, Period, -319), (F, LowerA, -188), (LowerF, Period, -149),
    ];

    /// <summary>The advance of a character in thousandths of an em, and a pair's kerning in thousandths.</summary>
    internal static double Advance1000(char c) => Glyphs.First(g => g.Scalar == c).Advance * 1000d / UnitsPerEm;

    internal static byte[] Create(Kerning kerning = Kerning.GposClasses, bool ligatures = true,
        (int Type, byte[] Subtable)[]? contextual = null, string feature = "calt") => Create(Glyphs, kerning,
            contextual is not null ? Layout(feature, contextual) : ligatures ? Layout("liga", LigatureLookup()) : null);

    // Arabic: beh and lam join both ways and alef only the letter before it. The font draws the joined forms with the
    // glyphs of their presentation form characters, so a test can name each glyph by its character.
    private static readonly (int Scalar, int Advance)[] ArabicGlyphs =
    [
        (0, 1000), (' ', 600), ('a', 1200), ('b', 1300), ('1', 1100), ('2', 1100), (',', 500), ('.', 500), ('(', 700), (')', 700), ('-', 700),
        ('$', 1100), ('\u0628', 1900), ('\u0627', 550), ('\u0644', 1500), ('\u0663', 1100), ('\u05D0', 1400), ('\u05D1', 1350),
        ('\uFE90', 1950), ('\uFE91', 800), ('\uFE92', 850), ('\uFE8E', 600), ('\uFEDE', 1550), ('\uFEDF', 650), ('\uFEE0', 700),
        ('\uFEFB', 1200), ('\uFEFC', 1250), ('[', 700), (']', 700), ('%', 1500), ('\u201C', 800), ('\u2045', 800), ('\u2046', 800),
    ];

    internal static char ArabicCharacter(ushort glyph) => (char)ArabicGlyphs[glyph].Scalar;

    /// <summary>A font for beh, alef, lam, two Hebrew letters and a few signs; without <paramref name="joining"/> it has no Arabic features.
    /// Latin text kerns a space with the b after it, and <paramref name="mark"/> is a letter the font classes as a mark.</summary>
    internal static byte[] CreateArabic(bool joining = true, char? mark = null)
    {
        static ushort At(char c) => (ushort)Array.FindIndex(ArabicGlyphs, g => g.Scalar == c);
        static byte[] Single(params (char From, char To)[] pairs)
        {
            var ordered = pairs.OrderBy(p => At(p.From)).ToArray();
            return Part([2, Coverage([.. ordered.Select(p => At(p.From))]), pairs.Length, .. ordered.Select(p => (object)At(p.To))]);
        }
        static byte[] Ligature(char first, char joined) => Part(1, Coverage(At(first)), 1, Part(1, Part(At(joined), 2, At('\uFE8E'))));
        var kerning = Layout("kern", (2, Part(1, Coverage(At(' ')), 4, 0, 1, Part(1, At('b'), -200))));
        var classes = mark is { } letter ? new Writer().U32(0x00010000).U16(12).U16(0).U16(0).U16(0).U16(1).U16(At(letter)).U16(1).U16(3).ToArray() : null;
        if (!joining) return Create(ArabicGlyphs, Kerning.None, Layout("liga", (1, Single(('a', 'b')))));
        // The ligatures come first in the lookup list: only the order of the shaping stages lets them see the forms.
        (string Feature, int Type, byte[] Subtable)[] lookups =
        [
            ("rlig", 4, Ligature('\uFEDF', '\uFEFB')), ("rlig", 4, Ligature('\uFEE0', '\uFEFC')),
            ("fina", 1, Single(('\u0628', '\uFE90'), ('\u0627', '\uFE8E'), ('\u0644', '\uFEDE'))),
            ("init", 1, Single(('\u0628', '\uFE91'), ('\u0644', '\uFEDF'))),
            ("medi", 1, Single(('\u0628', '\uFE92'), ('\u0644', '\uFEE0'))),
        ];
        string[] features = ["fina", "init", "medi", "rlig"];
        var scriptList = new Writer().U16(1).Tag("arab").U16(8).U16(4).U16(0).U16(0).U16(0xFFFF).U16(4).U16(0).U16(1).U16(2).U16(3).ToArray();
        var featureList = new Writer().U16(features.Length); var featureTables = new Writer();
        foreach (var feature in features)
        {
            featureList.Tag(feature).U16(2 + 6 * features.Length + featureTables.Length);
            int[] used = [.. Enumerable.Range(0, lookups.Length).Where(i => lookups[i].Feature == feature)];
            featureTables.U16(0).U16(used.Length);
            foreach (var index in used) featureTables.U16(index);
        }
        featureList.Bytes(featureTables.ToArray());
        var lookupList = Part([lookups.Length, .. lookups.Select(l => (object)Part(l.Type, 0, 1, l.Subtable))]);
        return Create(ArabicGlyphs, Kerning.None, new Writer().U16(1).U16(0).U16(10).U16(10 + scriptList.Length)
            .U16(10 + scriptList.Length + featureList.Length).Bytes(scriptList).Bytes(featureList.ToArray()).Bytes(lookupList).ToArray(), kerning, classes);
    }

    private static byte[] Create((int Scalar, int Advance)[] glyphs, Kerning kerning, byte[]? gsub, byte[]? gpos = null, byte[]? gdef = null)
    {
        var count = glyphs.Length;
        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        // cmap: one format 12 subtable (platform 3, encoding 10).
        var mapped = glyphs.Select((g, id) => (g.Scalar, Id: id)).Where(g => g.Id > 0).OrderBy(g => g.Scalar).ToArray();
        var sub = new Writer().U16(12).U16(0).U32((uint)(16 + mapped.Length * 12)).U32(0).U32((uint)mapped.Length);
        foreach (var (scalar, id) in mapped) sub.U32((uint)scalar).U32((uint)scalar).U32((uint)id);
        tables["cmap"] = new Writer().U16(0).U16(1).U16(3).U16(10).U32(12).Bytes(sub.ToArray()).ToArray();
        tables["head"] = new Writer().U32(0x00010000).U32(0x00010000).U32(0).U32(0x5f0f3cf5).U16(0).U16(UnitsPerEm)
            .U32(0).U32(0).U32(0).U32(0).U16(0).U16(unchecked((ushort)-500)).U16(2000).U16(1800).U16(0).U16(8).U16(2).U16(1).U16(0).ToArray();
        tables["hhea"] = new Writer().U32(0x00010000).U16(1901).U16(unchecked((ushort)-483)).U16(0).U16(2000).U16(0).U16(0).U16(2000)
            .U16(1).U16(0).U16(0).U16(0).U16(0).U16(0).U16(0).U16(0).U16(count).ToArray();
        tables["maxp"] = new Writer().U32(0x00010000).U16(count).U16(4).U16(1).U16(0).U16(0).U16(2).U16(0).U16(0).U16(0).U16(0).U16(0).U16(0).U16(0).U16(0).ToArray();
        var hmtx = new Writer();
        foreach (var (_, advance) in glyphs) hmtx.U16(advance).U16(100);
        tables["hmtx"] = hmtx.ToArray();
        var os2 = new byte[96];
        Put(os2, 0, 4); Put(os2, 2, 1100); Put(os2, 4, 400); Put(os2, 6, 5); Put(os2, 62, 64); Put(os2, 68, 1556); Put(os2, 70, unchecked((ushort)-492));
        Put(os2, 72, 410); Put(os2, 74, 1901); Put(os2, 76, 483); Put(os2, 86, 1120); Put(os2, 88, 1493);
        tables["OS/2"] = os2;
        // A rectangle outline for every glyph but the space. The vertical metrics are DejaVu Sans's (hhea).
        var rectangle = new Writer().U16(1).U16(100).U16(0).U16(900).U16(1400).U16(3).U16(0).U8(1).U8(1).U8(1).U8(1)
            .U16(100).U16(0).U16(800).U16(0).U16(0).U16(1400).U16(0).U16(unchecked((ushort)-1400)).ToArray();
        var glyf = new Writer(); var loca = new Writer();
        for (var i = 0; i < count; i++)
        {
            loca.U32((uint)glyf.Length);
            if (i != 1) { glyf.Bytes(rectangle); while (glyf.Length % 4 != 0) glyf.U8(0); }
        }
        loca.U32((uint)glyf.Length);
        tables["glyf"] = glyf.ToArray(); tables["loca"] = loca.ToArray();
        var label = Encoding.BigEndianUnicode.GetBytes("FactsPDFKernTest");
        tables["name"] = new Writer().U16(0).U16(1).U16(18).U16(3).U16(1).U16(0x409).U16(6).U16(label.Length).U16(0).Bytes(label).ToArray();
        tables["post"] = new Writer().U32(0x00030000).U32(0).U32(0).U32(0).U32(0).U32(0).U32(0).U32(0).ToArray();
        if (gsub is not null) tables["GSUB"] = gsub;
        if (gpos is not null) tables["GPOS"] = gpos;
        if (gdef is not null) tables["GDEF"] = gdef;
        if (kerning is Kerning.GposClasses or Kerning.GposPairs)
            tables["GPOS"] = Layout("kern", kerning == Kerning.GposClasses ? ClassPairLookup() : GlyphPairLookup());
        // Like Tahoma: the font has a GPOS table, and it does not kern Latin.
        if (kerning == Kerning.LegacyKernTableBesideGpos) tables["GPOS"] = Layout("test", ClassPairLookup());
        if (kerning is Kerning.LegacyKernTable or Kerning.LegacyKernTableBesideGpos) tables["kern"] = KernTable();
        return Assemble(tables);
    }

    private static void Put(byte[] bytes, int at, int value) => FontFixture.U16(bytes, at, value);

    internal static ushort Glyph(char c) => (ushort)Array.FindIndex(Glyphs, g => g.Scalar == c);

    /// <summary>An OpenType table part: numbers are 16-bit fields, and a byte array is an offset to that child, which follows.</summary>
    internal static byte[] Part(params object[] fields)
    {
        var writer = new Writer(); var children = new Writer();
        foreach (var field in fields)
        {
            if (field is byte[] child) { writer.U16(2 * fields.Length + children.Length); children.Bytes(child); }
            else writer.U16(Convert.ToInt32(field, System.Globalization.CultureInfo.InvariantCulture));
        }
        return writer.Bytes(children.ToArray()).ToArray();
    }

    // A GSUB or GPOS table whose DFLT and latn scripts enable one feature with the first lookup; the feature does
    // not name the others, so only a contextual lookup can run them. Each lookup has one subtable.
    private static byte[] Layout(string feature, params (int Type, byte[] Subtable)[] lookups)
    {
        var scriptList = new Writer().U16(2).Tag("DFLT").U16(14).Tag("latn").U16(14)
            .U16(4).U16(0).U16(0).U16(0xFFFF).U16(1).U16(0).ToArray();
        var featureList = new Writer().U16(1).Tag(feature).U16(8).U16(0).U16(1).U16(0).ToArray();
        var lookupList = Part([lookups.Length, .. lookups.Select(lookup => (object)Part(lookup.Type, 0, 1, lookup.Subtable))]);
        var scriptAt = 10; var featureAt = scriptAt + scriptList.Length; var lookupAt = featureAt + featureList.Length;
        return new Writer().U16(1).U16(0).U16(scriptAt).U16(featureAt).U16(lookupAt)
            .Bytes(scriptList).Bytes(featureList).Bytes(lookupList).ToArray();
    }

    // liga: f f i -> ffi, f f -> ff, f i -> fi (the longest first, as fonts order them).
    private static (int, byte[]) LigatureLookup()
    {
        var set = new Writer().U16(3).U16(8).U16(16).U16(22)
            .U16(Ffi).U16(3).U16(LowerF).U16(LowerI)
            .U16(Ff).U16(2).U16(LowerF)
            .U16(Fi).U16(2).U16(LowerI).ToArray();
        var subtable = new Writer().U16(1).U16(8).U16(1).U16(14).U16(1).U16(1).U16(LowerF).Bytes(set).ToArray();
        return (4, subtable);
    }

    private static ushort[] FirstGlyphs() => [.. Pairs.Select(p => p.First).Distinct().Order()];

    internal static byte[] Coverage(params ushort[] glyphs)
    {
        var writer = new Writer().U16(1).U16(glyphs.Length);
        foreach (var glyph in glyphs) writer.U16(glyph);
        return writer.ToArray();
    }

    // PairPos format 2: one class per first glyph and per second glyph.
    private static (int, byte[]) ClassPairLookup()
    {
        var firsts = FirstGlyphs();
        var seconds = Pairs.Select(p => p.Second).Distinct().Order().ToArray();
        int class1Count = firsts.Length + 1, class2Count = seconds.Length + 1;
        var records = new Writer();
        for (var c1 = 0; c1 < class1Count; c1++)
            for (var c2 = 0; c2 < class2Count; c2++)
            {
                var value = c1 == 0 || c2 == 0 ? (short)0
                    : Pairs.FirstOrDefault(p => p.First == firsts[c1 - 1] && p.Second == seconds[c2 - 1]).Value;
                records.U16(unchecked((ushort)value));
            }
        var coverage = Coverage(firsts);
        byte[] ClassDef(ushort[] glyphs)
        {
            var writer = new Writer().U16(2).U16(glyphs.Length);
            for (var i = 0; i < glyphs.Length; i++) writer.U16(glyphs[i]).U16(glyphs[i]).U16(i + 1);
            return writer.ToArray();
        }
        var class1 = ClassDef(firsts); var class2 = ClassDef(seconds);
        var recordBytes = records.ToArray();
        var coverageAt = 16 + recordBytes.Length; var class1At = coverageAt + coverage.Length; var class2At = class1At + class1.Length;
        var subtable = new Writer().U16(2).U16(coverageAt).U16(4).U16(0).U16(class1At).U16(class2At).U16(class1Count).U16(class2Count)
            .Bytes(recordBytes).Bytes(coverage).Bytes(class1).Bytes(class2).ToArray();
        return (2, subtable);
    }

    // PairPos format 1: a pair set per first glyph, sorted by second glyph.
    private static (int, byte[]) GlyphPairLookup()
    {
        var firsts = FirstGlyphs();
        var sets = firsts.Select(first =>
        {
            var pairs = Pairs.Where(p => p.First == first).OrderBy(p => p.Second).ToArray();
            var writer = new Writer().U16(pairs.Length);
            foreach (var pair in pairs) writer.U16(pair.Second).U16(unchecked((ushort)pair.Value));
            return writer.ToArray();
        }).ToArray();
        var header = 10 + 2 * firsts.Length;
        var coverage = Coverage(firsts);
        var writer = new Writer().U16(1).U16(header).U16(4).U16(0).U16(firsts.Length);
        var at = header + coverage.Length;
        foreach (var set in sets) { writer.U16(at); at += set.Length; }
        writer.Bytes(coverage);
        foreach (var set in sets) writer.Bytes(set);
        return (2, writer.ToArray());
    }

    // A Microsoft kern table: one horizontal format 0 subtable with the pairs sorted by (left, right).
    private static byte[] KernTable()
    {
        var pairs = Pairs.OrderBy(p => p.First).ThenBy(p => p.Second).ToArray();
        var power = 1; var log = 0;
        while (power * 2 <= pairs.Length) { power *= 2; log++; }
        var sub = new Writer().U16(0).U16(14 + 6 * pairs.Length).U16(1).U16(pairs.Length).U16(power * 6).U16(log).U16((pairs.Length - power) * 6);
        foreach (var pair in pairs) sub.U16(pair.First).U16(pair.Second).U16(unchecked((ushort)pair.Value));
        return new Writer().U16(0).U16(1).Bytes(sub.ToArray()).ToArray();
    }

    private static byte[] Assemble(SortedDictionary<string, byte[]> tables)
    {
        var size = 12 + tables.Count * 16 + tables.Values.Sum(t => (t.Length + 3) & ~3);
        var font = new byte[size];
        FontFixture.U32(font, 0, 0x00010000); FontFixture.U16(font, 4, tables.Count);
        var record = 12; var offset = 12 + tables.Count * 16;
        foreach (var (tag, bytes) in tables)
        {
            Encoding.ASCII.GetBytes(tag).CopyTo(font, record);
            FontFixture.U32(font, record + 8, (uint)offset); FontFixture.U32(font, record + 12, (uint)bytes.Length);
            bytes.CopyTo(font, offset); record += 16; offset += (bytes.Length + 3) & ~3;
        }
        return font;
    }

    private sealed class Writer
    {
        private readonly List<byte> bytes = [];
        internal int Length => bytes.Count;
        internal Writer U8(int value) { bytes.Add((byte)value); return this; }
        internal Writer U16(int value) { bytes.Add((byte)(value >> 8)); bytes.Add((byte)value); return this; }
        internal Writer U32(uint value) => U16((int)(value >> 16)).U16((int)(value & 0xFFFF));
        internal Writer Tag(string tag) { foreach (var c in tag) bytes.Add((byte)c); return this; }
        internal Writer Bytes(byte[] value) { bytes.AddRange(value); return this; }
        internal byte[] ToArray() => [.. bytes];
    }
}
