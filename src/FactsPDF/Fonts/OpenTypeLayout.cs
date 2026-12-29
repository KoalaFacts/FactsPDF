using static FactsPDF.SfntDirectory;

namespace FactsPDF;

/// <summary>One glyph of a text range being shaped: its glyph, advance and kerning in thousandths of an em.</summary>
internal struct ShapeSlot
{
    /// <summary>The glyph was joined into the ligature before it: it shows nothing and advances nothing.</summary>
    internal const byte Tail = 1;
    /// <summary>A default-ignorable character or a zero-width inline box edge: every lookup steps over it.</summary>
    internal const byte Skip = 2;
    /// <summary>U+200C ZERO WIDTH NON-JOINER: kerning steps over it, but it stops a substitution (HarfBuzz's rule).</summary>
    internal const byte NonJoiner = 4;
    internal ushort Glyph;
    internal double Advance1000;
    internal double Kern1000;
    internal byte Flags;
    internal int Scalar;
    internal int Index;
    /// <summary>The positional form of an Arabic letter: one of FontLayout's Isolated, Final, Medial and Initial groups, or 0.</summary>
    internal ushort Form;
}

/// <summary>A GSUB or GPOS lookup: its type (an extension already unwrapped), flags and subtable offsets in its table.</summary>
internal sealed class LayoutLookup(int type, ushort flag, int[] subtables)
{
    internal int Type { get; } = type;
    internal ushort Flag { get; } = flag;
    internal int[] Subtables { get; } = subtables;
}

/// <summary>A lookup a script's default language system enables, with the feature groups that enable it.</summary>
internal readonly record struct PlannedLookup(LayoutLookup Lookup, ushort Features);

/// <summary>What shaping one script with one font runs: its GSUB and GPOS lookups in lookup order.</summary>
internal sealed class ShapingPlan(PlannedLookup[] substitutions, PlannedLookup[] positionings, bool legacyKern)
{
    internal PlannedLookup[] Substitutions { get; } = substitutions;
    internal PlannedLookup[] Positionings { get; } = positionings;
    /// <summary>GPOS has no kern feature for the script, so kerning reads the font's legacy kern table (as HarfBuzz does).</summary>
    internal bool LegacyKern { get; } = legacyKern;
    /// <summary>No lookup can see the space glyph, so text may be shaped a word at a time without changing the result.</summary>
    internal bool SpaceInert { get; set; }
    /// <summary>The feature groups that enable at least one lookup of this script.</summary>
    internal ushort Features { get; init; }
}

/// <summary>
/// The OpenType layout data of one font program and the subset of OpenType shaping Chrome applies to simple
/// horizontal text through HarfBuzz: the script's default language system, the default features (ccmp, locl,
/// rlig, rclt, ltra, ltrm, liga, clig, calt; smcp, c2sc, pcap, c2pc for font-variant-caps; kern, plus the mark features, which act on marks only;
/// isol, fina, medi and init for Arabic, in HarfBuzz's stages), single,
/// ligature and contextual substitutions, pair positioning (formats 1 and 2), and the legacy kern table
/// (format 0) when the font has no GPOS table. Everything else a font asks for fails with FPDF1305 where it
/// would change the text, never silently.
/// </summary>
internal sealed class FontLayout
{
    /// <summary>Feature groups: always on, liga/clig, calt, kern, and the capital variants smcp, c2sc, pcap, c2pc.</summary>
    internal const ushort Required = 1, CommonLigatures = 2, Contextual = 4, Kerning = 8,
        SmallCaps = 16, CapitalsToSmallCaps = 32, PetiteCaps = 64, CapitalsToPetiteCaps = 128;
    /// <summary>The positional forms of Arabic letters (isol, fina, medi, init): each applies to the letters in that form.</summary>
    internal const ushort Isolated = 256, Final = 512, Medial = 1024, Initial = 2048;
    /// <summary>The features of one text direction: ltra and ltrm, or rtla.</summary>
    internal const ushort LeftToRight = 4096, RightToLeft = 8192;
    private const ushort Forms = Isolated | Final | Medial | Initial;
    // HarfBuzz shapes Arabic in stages, each over the whole text before the next: composition, the four forms one
    // after another, required ligatures, contextual alternates, then the rest. Other scripts have one stage.
    private const int ArabicStages = 8;
    private const int MaxContext = 32;
    private readonly PdfFont font;
    private readonly byte[] data;
    private readonly (int Offset, int Length) gsub, gpos, gdef, kern;
    private readonly double scale;
    private readonly int glyphClassDef;
    private readonly ShapingPlan?[] plans = new ShapingPlan?[ShapingScripts.Count];
    private readonly Dictionary<int, LayoutLookup> nested = [];

    private FontLayout(PdfFont font, byte[] data, (int, int) gsub, (int, int) gpos, (int, int) gdef, (int, int) kern, double scale)
    {
        this.font = font; this.data = data; this.gsub = gsub; this.gpos = gpos; this.gdef = gdef; this.kern = kern; this.scale = scale;
        foreach (var table in new[] { gsub, gpos })
        {
            if (table.Item2 == 0) continue;
            var span = data.AsSpan(table.Item1, table.Item2);
            Need(span.Length >= 10 && U16(span, 0) == 1 && U16(span, 2) <= 1, "Unsupported GSUB or GPOS table version.");
        }
        if (gdef.Item2 > 0)
        {
            var span = Gdef;
            Need(span.Length >= 12 && U16(span, 0) == 1, "Unsupported GDEF table version.");
            glyphClassDef = U16(span, 4);
        }
    }

    /// <summary>The layout data of a font, or null when it has no GSUB, GPOS or kern table.</summary>
    internal static FontLayout? Create(PdfFont font, byte[] data, SfntDirectory sfnt, double scale)
    {
        var gsub = sfnt.Range("GSUB"); var gpos = sfnt.Range("GPOS"); var kern = sfnt.Range("kern");
        if (gsub.Length == 0 && gpos.Length == 0 && kern.Length == 0) return null;
        return new FontLayout(font, data, gsub, gpos, sfnt.Range("GDEF"), kern, scale);
    }

    private ReadOnlySpan<byte> Gsub => data.AsSpan(gsub.Offset, gsub.Length);
    private ReadOnlySpan<byte> Gpos => data.AsSpan(gpos.Offset, gpos.Length);
    private ReadOnlySpan<byte> Gdef => data.AsSpan(gdef.Offset, gdef.Length);
    private ReadOnlySpan<byte> Kern => data.AsSpan(kern.Offset, kern.Length);

    /// <summary>The lookups shaping text of <paramref name="script"/> runs, built once per script.</summary>
    internal ShapingPlan Plan(ShapingScript script)
    {
        var index = (int)script;
        var plan = Volatile.Read(ref plans[index]);
        if (plan is not null) return plan;
        var substitutions = gsub.Length > 0 ? Planned(Gsub, true, script) : Array.Empty<PlannedLookup>();
        var positionings = gpos.Length > 0 ? Planned(Gpos, false, script) : Array.Empty<PlannedLookup>();
        ushort features = 0;
        foreach (var planned in substitutions) features |= planned.Features;
        plan = new ShapingPlan(substitutions, positionings, kern.Length > 0 && !HasKernFeature(script)) { Features = features };
        var space = font.GlyphFor(' ');
        plan.SpaceInert = space == 0 || !References(plan, space);
        return Interlocked.CompareExchange(ref plans[index], plan, null) ?? plan;
    }

    /// <summary>Shapes one range of a single font, script and style: substitutions, then positioning.</summary>
    internal void Shape(ShapingPlan plan, ushort features, Span<ShapeSlot> slots)
    {
        if (plan.Substitutions.Length > 0)
        {
            var table = Gsub;
            foreach (var planned in plan.Substitutions)
                if ((planned.Features & Forms) is var form and not 0) Substitute(table, planned.Lookup, slots, form);
                else if ((planned.Features & features) != 0) Substitute(table, planned.Lookup, slots, 0);
        }
        if (plan.Positionings.Length > 0)
        {
            var table = Gpos;
            foreach (var planned in plan.Positionings)
                if ((planned.Features & features) != 0) Position(table, planned.Lookup, slots);
        }
        if (plan.LegacyKern && (features & Kerning) != 0) LegacyKern(slots, (features & RightToLeft) != 0);
    }

    /// <summary>Whether one of the given feature groups turns this glyph into several (a multiple substitution).</summary>
    internal bool Splits(ShapingPlan plan, ushort features, ushort glyph)
    {
        var table = Gsub;
        foreach (var planned in plan.Substitutions)
            if ((planned.Features & features) != 0 && planned.Lookup.Type == 2)
                foreach (var subtable in planned.Lookup.Subtables)
                    if (Covered(table, subtable + U16(table, subtable + 2), glyph)) return true;
        return false;
    }

    // ---- Plans ----

    private static uint Tag(string tag) => (uint)(tag[0] << 24 | tag[1] << 16 | tag[2] << 8 | tag[3]);
    private static readonly uint Dflt = Tag("DFLT"), LowerDflt = Tag("dflt"), Latn = Tag("latn");
    private static readonly uint[] RequiredSubstitutions = [Tag("ccmp"), Tag("locl"), Tag("rlig"), Tag("rclt")];
    private static readonly uint Liga = Tag("liga"), Clig = Tag("clig"), Calt = Tag("calt"), KernTag = Tag("kern"),
        Smcp = Tag("smcp"), C2sc = Tag("c2sc"), Pcap = Tag("pcap"), C2pc = Tag("c2pc"),
        Isol = Tag("isol"), Fina = Tag("fina"), Medi = Tag("medi"), Init = Tag("init"),
        Ltra = Tag("ltra"), Ltrm = Tag("ltrm"), Rtla = Tag("rtla"), Rlig = Tag("rlig"), Rclt = Tag("rclt");
    private static readonly uint[] RequiredPositionings = [Tag("mark"), Tag("mkmk"), Tag("curs"), Tag("dist"), Tag("abvm"), Tag("blwm")];

    private static ushort FeatureGroup(uint tag, bool substitution, ShapingScript script)
    {
        if (substitution)
        {
            if (tag == Liga || tag == Clig) return CommonLigatures;
            if (tag == Calt) return Contextual;
            if (tag == Smcp) return SmallCaps;
            if (tag == C2sc) return CapitalsToSmallCaps;
            if (tag == Pcap) return PetiteCaps;
            if (tag == C2pc) return CapitalsToPetiteCaps;
            if (tag == Ltra || tag == Ltrm) return LeftToRight;
            if (tag == Rtla) return RightToLeft;
            if (script == ShapingScript.Arabic)
            {
                if (tag == Isol) return Isolated;
                if (tag == Fina) return Final;
                if (tag == Medi) return Medial;
                if (tag == Init) return Initial;
            }
            return Array.IndexOf(RequiredSubstitutions, tag) >= 0 ? Required : (ushort)0;
        }
        if (tag == KernTag) return Kerning;
        return Array.IndexOf(RequiredPositionings, tag) >= 0 ? Required : (ushort)0;
    }

    private static int ArabicStage(uint tag) =>
        tag == Isol ? 1 : tag == Fina ? 2 : tag == Medi ? 3 : tag == Init ? 4 : tag == Rlig ? 5 : tag == Calt ? 6
        : tag == Rclt || tag == Liga || tag == Clig ? 7 : 0;

    private PlannedLookup[] Planned(ReadOnlySpan<byte> table, bool substitution, ShapingScript script)
    {
        int scriptList = U16(table, 4), featureList = U16(table, 6), lookupList = U16(table, 8);
        var lookupCount = U16(table, lookupList);
        var stages = substitution && script == ShapingScript.Arabic ? ArabicStages : 1;
        var groups = new ushort[stages * lookupCount];
        var scriptTable = FindScript(table, scriptList, ShapingScripts.Tag(script));
        if (scriptTable < 0) return [];
        int langSys = U16(table, scriptTable);
        if (langSys == 0) return [];
        langSys += scriptTable;
        var required = U16(table, langSys + 2);
        var count = U16(table, langSys + 4);
        var featureCount = U16(table, featureList);
        for (var k = -1; k < count; k++)
        {
            var index = k < 0 ? required : U16(table, langSys + 6 + 2 * k);
            if (index == 0xFFFF) continue;
            Need(index < featureCount, "Invalid OpenType feature index.");
            var record = featureList + 2 + 6 * index;
            var tag = U32(table, record);
            var group = k < 0 ? Required : FeatureGroup(tag, substitution, script);
            if (group == 0) continue;
            var stage = stages == 1 || k < 0 ? 0 : ArabicStage(tag);
            var feature = featureList + U16(table, record + 4);
            var lookups = U16(table, feature + 2);
            for (var j = 0; j < lookups; j++)
            {
                var lookup = U16(table, feature + 4 + 2 * j);
                Need(lookup < lookupCount, "Invalid OpenType lookup index.");
                groups[stage * lookupCount + lookup] |= group;
            }
        }
        var planned = new List<PlannedLookup>();
        for (var i = 0; i < groups.Length; i++)
            if (groups[i] != 0) planned.Add(new(LookupAt(substitution, i % lookupCount), groups[i]));
        return [.. planned];
    }

    // Whether GPOS kerns the script itself. Tahoma's kerns only Arabic there, and Latin in its kern table.
    private bool HasKernFeature(ShapingScript script)
    {
        if (gpos.Length == 0) return false;
        var table = Gpos;
        var scriptTable = FindScript(table, U16(table, 4), ShapingScripts.Tag(script));
        int langSys = scriptTable < 0 ? 0 : U16(table, scriptTable);
        if (langSys == 0) return false;
        langSys += scriptTable;
        var featureList = (int)U16(table, 6);
        var count = U16(table, langSys + 4);
        for (var k = -1; k < count; k++)
        {
            var index = U16(table, k < 0 ? langSys + 2 : langSys + 6 + 2 * k);
            // Planned has checked the indexes.
            if (index != 0xFFFF && U32(table, featureList + 2 + 6 * index) == KernTag) return true;
        }
        return false;
    }

    // The script record HarfBuzz picks: the script's own tag, else DFLT, dflt, then latn.
    private static int FindScript(ReadOnlySpan<byte> table, int scriptList, uint wanted)
    {
        var count = U16(table, scriptList);
        foreach (var tag in new[] { wanted, Dflt, LowerDflt, Latn })
            for (var i = 0; i < count; i++)
                if (U32(table, scriptList + 2 + 6 * i) == tag) return scriptList + U16(table, scriptList + 6 + 6 * i);
        return -1;
    }

    private LayoutLookup LookupAt(bool substitution, int index)
    {
        var key = substitution ? index : ~index;
        lock (nested)
        {
            if (nested.TryGetValue(key, out var cached)) return cached;
            var lookup = ReadLookup(substitution ? Gsub : Gpos, substitution, index);
            nested.Add(key, lookup);
            return lookup;
        }
    }

    private static LayoutLookup ReadLookup(ReadOnlySpan<byte> table, bool substitution, int index)
    {
        var lookupList = U16(table, 8);
        Need(index < U16(table, lookupList), "Invalid OpenType lookup index.");
        var at = lookupList + U16(table, lookupList + 2 + 2 * index);
        var type = U16(table, at); var flag = U16(table, at + 2); var count = U16(table, at + 4);
        var extension = substitution ? 7 : 9;
        var subtables = new int[count];
        var actual = (int)type;
        for (var k = 0; k < count; k++)
        {
            var subtable = at + U16(table, at + 6 + 2 * k);
            if (type == extension)
            {
                Need(U16(table, subtable) == 1, "Invalid OpenType extension subtable.");
                var wrapped = U16(table, subtable + 2);
                var offset = U32(table, subtable + 4);
                Need(wrapped != extension && offset < (uint)table.Length && (k == 0 || wrapped == actual), "Invalid OpenType extension subtable.");
                actual = wrapped;
                subtable = checked(subtable + (int)offset);
            }
            Need(subtable + 2 <= table.Length, "OpenType subtable lies outside its table.");
            subtables[k] = subtable;
        }
        return new LayoutLookup(actual, flag, subtables);
    }

    // ---- Shared readers ----

    private static int CoverageIndex(ReadOnlySpan<byte> t, int at, ushort glyph)
    {
        var format = U16(t, at);
        var count = U16(t, at + 2);
        int low = 0, high = count - 1;
        if (format == 1)
        {
            while (low <= high)
            {
                var middle = (low + high) >> 1; var value = U16(t, at + 4 + 2 * middle);
                if (value == glyph) return middle;
                if (value < glyph) low = middle + 1; else high = middle - 1;
            }
            return -1;
        }
        Need(format == 2, "Invalid OpenType coverage format.");
        while (low <= high)
        {
            var middle = (low + high) >> 1; var record = at + 4 + 6 * middle;
            if (glyph < U16(t, record)) high = middle - 1;
            else if (glyph > U16(t, record + 2)) low = middle + 1;
            else return U16(t, record + 4) + glyph - U16(t, record);
        }
        return -1;
    }

    private static bool Covered(ReadOnlySpan<byte> t, int at, ushort glyph) => CoverageIndex(t, at, glyph) >= 0;

    private static int ClassOf(ReadOnlySpan<byte> t, int at, ushort glyph)
    {
        var format = U16(t, at);
        if (format == 1)
        {
            var start = U16(t, at + 2); var count = U16(t, at + 4);
            return glyph >= start && glyph < start + count ? U16(t, at + 6 + 2 * (glyph - start)) : 0;
        }
        Need(format == 2, "Invalid OpenType class definition format.");
        int low = 0, high = U16(t, at + 2) - 1;
        while (low <= high)
        {
            var middle = (low + high) >> 1; var record = at + 4 + 6 * middle;
            if (glyph < U16(t, record)) high = middle - 1;
            else if (glyph > U16(t, record + 2)) low = middle + 1;
            else return U16(t, record + 4);
        }
        return 0;
    }

    private int GlyphClass(ushort glyph) => glyphClassDef == 0 ? 0 : ClassOf(Gdef, glyphClassDef, glyph);

    /// <summary>Whether the font classes a glyph as a mark (GDEF).</summary>
    internal bool IsMark(ushort glyph) => GlyphClass(glyph) == 3;

    // Whether a lookup's flags make it step over a glyph: tails and default-ignorables always, and the
    // GDEF base, ligature and mark classes the flags name.
    private bool Skipped(ReadOnlySpan<ShapeSlot> slots, int k, ushort flag)
    {
        var flags = slots[k].Flags;
        if ((flags & (ShapeSlot.Tail | ShapeSlot.Skip)) != 0) return true;
        if ((flag & 0xE) == 0 || (flags & ShapeSlot.NonJoiner) != 0) return false;
        var glyphClass = GlyphClass(slots[k].Glyph);
        return glyphClass == 1 && (flag & 2) != 0 || glyphClass == 2 && (flag & 4) != 0 || glyphClass == 3 && (flag & 8) != 0;
    }

    // The next glyph a substitution sees: a non-joiner is seen (and matches nothing, so it blocks).
    private int NextSubstitution(ReadOnlySpan<ShapeSlot> slots, int from, ushort flag)
    {
        for (var k = from + 1; k < slots.Length; k++) if (!Skipped(slots, k, flag)) return k;
        return -1;
    }

    private int PreviousSubstitution(ReadOnlySpan<ShapeSlot> slots, int from, ushort flag)
    {
        for (var k = from - 1; k >= 0; k--) if (!Skipped(slots, k, flag)) return k;
        return -1;
    }

    // The next glyph a positioning sees: kerning steps over a non-joiner.
    private int NextPosition(ReadOnlySpan<ShapeSlot> slots, int from, ushort flag)
    {
        for (var k = from + 1; k < slots.Length; k++)
            if (!Skipped(slots, k, flag) && (slots[k].Flags & ShapeSlot.NonJoiner) == 0) return k;
        return -1;
    }

    private FactsPdfException Unsupported(string what, int type, int scalar) => new("FPDF1305",
        $"U+{scalar:X4} needs OpenType {what} (lookup type {type}) from font {font.PostScriptName}, which FactsPDF does not implement; Chrome applies it. Supply a font without it, or set font-kerning:none where it is a kerning lookup.");

    // ---- Substitution ----

    // With a positional form, the lookup starts only at letters in that form.
    private void Substitute(ReadOnlySpan<byte> t, LayoutLookup lookup, Span<ShapeSlot> slots, int form)
    {
        for (var i = 0; i < slots.Length; i++)
        {
            if (Skipped(slots, i, lookup.Flag) || (slots[i].Flags & ShapeSlot.NonJoiner) != 0) continue;
            if (form != 0 && slots[i].Form != form) continue;
            SubstituteAt(t, lookup, slots, i, 0);
        }
    }

    private void Replace(ref ShapeSlot slot, ushort glyph)
    {
        slot.Glyph = glyph;
        slot.Advance1000 = font.Width1000(glyph);
    }

    // Applies a substitution lookup at glyph i: 0 when nothing applies, 1 when a glyph changed, 2 when a
    // ligature joined following glyphs into it.
    private int SubstituteAt(ReadOnlySpan<byte> t, LayoutLookup lookup, Span<ShapeSlot> slots, int i, int depth)
    {
        var glyph = slots[i].Glyph;
        Span<int> matched = stackalloc int[MaxContext];
        foreach (var subtable in lookup.Subtables)
        {
            switch (lookup.Type)
            {
                case 1:
                {
                    var format = U16(t, subtable);
                    var index = CoverageIndex(t, subtable + U16(t, subtable + 2), glyph);
                    if (index < 0) continue;
                    ushort replacement;
                    if (format == 1) replacement = unchecked((ushort)(glyph + S16(t, subtable + 4)));
                    else
                    {
                        Need(format == 2 && index < U16(t, subtable + 4), "Invalid single substitution subtable.");
                        replacement = U16(t, subtable + 6 + 2 * index);
                    }
                    Replace(ref slots[i], replacement);
                    return 1;
                }
                case 3:
                {
                    // An enabled feature has the value 1, which picks the first alternate.
                    Need(U16(t, subtable) == 1, "Invalid alternate substitution subtable.");
                    var index = CoverageIndex(t, subtable + U16(t, subtable + 2), glyph);
                    if (index < 0) continue;
                    Need(index < U16(t, subtable + 4), "Invalid alternate substitution subtable.");
                    var alternates = subtable + U16(t, subtable + 6 + 2 * index);
                    if (U16(t, alternates) == 0) continue;
                    Replace(ref slots[i], U16(t, alternates + 2));
                    return 1;
                }
                case 4:
                {
                    Need(U16(t, subtable) == 1, "Invalid ligature substitution subtable.");
                    var index = CoverageIndex(t, subtable + U16(t, subtable + 2), glyph);
                    if (index < 0) continue;
                    Need(index < U16(t, subtable + 4), "Invalid ligature substitution subtable.");
                    var set = subtable + U16(t, subtable + 6 + 2 * index);
                    var count = U16(t, set);
                    for (var k = 0; k < count; k++)
                    {
                        var ligature = set + U16(t, set + 2 + 2 * k);
                        var components = U16(t, ligature + 2);
                        Need(components >= 1, "Invalid ligature.");
                        if (components > MaxContext) throw Unsupported("ligatures of more than 32 glyphs", 4, slots[i].Scalar);
                        var j = i; var matches = true;
                        for (var c = 1; c < components && matches; c++)
                        {
                            j = NextSubstitution(slots, j, lookup.Flag);
                            matches = j >= 0 && slots[j].Glyph == U16(t, ligature + 2 + 2 * c);
                            if (matches) matched[c - 1] = j;
                        }
                        if (!matches) continue;
                        Replace(ref slots[i], U16(t, ligature));
                        for (var c = 0; c < components - 1; c++)
                        {
                            ref var tail = ref slots[matched[c]];
                            tail.Flags |= ShapeSlot.Tail; tail.Advance1000 = 0; tail.Kern1000 = 0;
                        }
                        return components > 1 ? 2 : 1;
                    }
                    continue;
                }
                case 5 or 6:
                {
                    var applied = Context(t, lookup, subtable, slots, i, depth);
                    if (applied != 0) return applied;
                    continue;
                }
                default:
                    // Multiple (2) and reverse chaining (8) substitutions change the glyph count or run backwards;
                    // fail only where one would act.
                    if (Covered(t, subtable + U16(t, subtable + 2), glyph))
                        throw Unsupported(lookup.Type == 2 ? "multiple substitution" : "reverse chaining substitution", lookup.Type, slots[i].Scalar);
                    continue;
            }
        }
        return 0;
    }

    // Contextual (5) and chaining contextual (6) substitution, formats 1 (glyphs), 2 (classes) and 3 (coverages).
    private int Context(ReadOnlySpan<byte> t, LayoutLookup lookup, int st, Span<ShapeSlot> slots, int i, int depth)
    {
        var glyph = slots[i].Glyph;
        var format = U16(t, st);
        var chain = lookup.Type == 6;
        if (format == 3)
        {
            if (chain)
            {
                var p = st + 2;
                var backCount = U16(t, p); var backAt = p + 2; p = backAt + 2 * backCount;
                var inCount = U16(t, p); var inAt = p + 2; p = inAt + 2 * inCount;
                var aheadCount = U16(t, p); var aheadAt = p + 2; p = aheadAt + 2 * aheadCount;
                var records = U16(t, p);
                if (inCount == 0 || !Covered(t, st + U16(t, inAt), glyph)) return 0;
                return Rule(t, lookup, slots, i, depth, backAt, backCount, 2, 0, inAt + 2, inCount - 1, 2, 0,
                    aheadAt, aheadCount, 2, 0, p + 2, records, st);
            }
            var glyphCount = U16(t, st + 2); var substCount = U16(t, st + 4);
            if (glyphCount == 0 || !Covered(t, st + U16(t, st + 6), glyph)) return 0;
            return Rule(t, lookup, slots, i, depth, 0, 0, 2, 0, st + 8, glyphCount - 1, 2, 0, 0, 0, 2, 0,
                st + 6 + 2 * glyphCount, substCount, st);
        }
        if (!Covered(t, st + U16(t, st + 2), glyph)) return 0;
        int setCount, setsAt, backClass = 0, inClass = 0, aheadClass = 0, setIndex;
        if (format == 1)
        {
            setIndex = CoverageIndex(t, st + U16(t, st + 2), glyph);
            setCount = U16(t, st + 4); setsAt = st + 6;
        }
        else
        {
            Need(format == 2, "Invalid contextual substitution format.");
            if (chain)
            {
                backClass = st + U16(t, st + 4); inClass = st + U16(t, st + 6); aheadClass = st + U16(t, st + 8);
                setCount = U16(t, st + 10); setsAt = st + 12;
            }
            else
            {
                inClass = st + U16(t, st + 4);
                setCount = U16(t, st + 6); setsAt = st + 8;
            }
            setIndex = ClassOf(t, inClass, glyph);
        }
        if (setIndex >= setCount) return 0;
        var setOffset = U16(t, setsAt + 2 * setIndex);
        if (setOffset == 0) return 0;
        var set = st + setOffset;
        var kind = format == 1 ? 0 : 1;
        var rules = U16(t, set);
        for (var r = 0; r < rules; r++)
        {
            var rule = set + U16(t, set + 2 + 2 * r);
            int applied;
            if (chain)
            {
                var p = rule;
                var backCount = U16(t, p); var backAt = p + 2; p = backAt + 2 * backCount;
                var inCount = U16(t, p); var inAt = p + 2; Need(inCount >= 1, "Invalid chaining rule."); p = inAt + 2 * (inCount - 1);
                var aheadCount = U16(t, p); var aheadAt = p + 2; p = aheadAt + 2 * aheadCount;
                var records = U16(t, p);
                applied = Rule(t, lookup, slots, i, depth, backAt, backCount, kind, backClass, inAt, inCount - 1, kind, inClass,
                    aheadAt, aheadCount, kind, aheadClass, p + 2, records, st);
            }
            else
            {
                var glyphCount = U16(t, rule); var substCount = U16(t, rule + 2);
                Need(glyphCount >= 1, "Invalid contextual rule.");
                applied = Rule(t, lookup, slots, i, depth, 0, 0, kind, 0, rule + 4, glyphCount - 1, kind, inClass, 0, 0, kind, 0,
                    rule + 4 + 2 * (glyphCount - 1), substCount, st);
            }
            if (applied != 0) return applied;
        }
        return 0;
    }

    private static bool Matches(ReadOnlySpan<byte> t, ushort glyph, ushort value, int kind, int classDef, int coverageBase) => kind switch
    {
        0 => glyph == value,
        1 => ClassOf(t, classDef, glyph) == value,
        _ => Covered(t, coverageBase + value, glyph),
    };

    // One contextual rule at glyph i: the input after the first glyph, the backtrack before it and the lookahead
    // after the input must match; then the rule's lookups apply at their input positions.
    private int Rule(ReadOnlySpan<byte> t, LayoutLookup lookup, Span<ShapeSlot> slots, int i, int depth,
        int backAt, int backCount, int backKind, int backClass,
        int inAt, int inCount, int inKind, int inClass,
        int aheadAt, int aheadCount, int aheadKind, int aheadClass,
        int recordsAt, int records, int coverageBase)
    {
        if (inCount + 1 > MaxContext) throw Unsupported("contextual input longer than 32 glyphs", lookup.Type, slots[i].Scalar);
        Span<int> positions = stackalloc int[MaxContext];
        positions[0] = i;
        var j = i;
        for (var k = 0; k < inCount; k++)
        {
            j = NextSubstitution(slots, j, lookup.Flag);
            if (j < 0 || !Matches(t, slots[j].Glyph, U16(t, inAt + 2 * k), inKind, inClass, coverageBase)) return 0;
            positions[k + 1] = j;
        }
        var back = i;
        for (var k = 0; k < backCount; k++)
        {
            back = PreviousSubstitution(slots, back, lookup.Flag);
            if (back < 0 || !Matches(t, slots[back].Glyph, U16(t, backAt + 2 * k), backKind, backClass, coverageBase)) return 0;
        }
        var ahead = j;
        for (var k = 0; k < aheadCount; k++)
        {
            ahead = NextSubstitution(slots, ahead, lookup.Flag);
            if (ahead < 0 || !Matches(t, slots[ahead].Glyph, U16(t, aheadAt + 2 * k), aheadKind, aheadClass, coverageBase)) return 0;
        }
        for (var r = 0; r < records; r++)
        {
            var sequence = U16(t, recordsAt + 4 * r);
            Need(sequence <= inCount, "Invalid contextual lookup record.");
            if (depth > 0) throw Unsupported("nested contextual substitution", lookup.Type, slots[i].Scalar);
            var inner = LookupAt(true, U16(t, recordsAt + 4 * r + 2));
            if (inner.Type is not (1 or 4)) throw Unsupported("contextual substitution through this lookup type", inner.Type, slots[i].Scalar);
            var position = positions[sequence];
            if ((slots[position].Flags & ShapeSlot.Tail) != 0) continue;
            var applied = SubstituteAt(t, inner, slots, position, depth + 1);
            if (applied == 2 && r + 1 < records) throw Unsupported("a ligature inside a contextual substitution", lookup.Type, slots[i].Scalar);
        }
        return 1;
    }

    // ---- Positioning ----

    private void Position(ReadOnlySpan<byte> t, LayoutLookup lookup, Span<ShapeSlot> slots)
    {
        // Mark attachment (4, 5, 6) moves marks only, and no mark reaches shaping (combining marks fail FPDF1305).
        if (lookup.Type is 4 or 5 or 6) return;
        for (var i = 0; i < slots.Length; i++)
        {
            if (Skipped(slots, i, lookup.Flag) || (slots[i].Flags & ShapeSlot.NonJoiner) != 0) continue;
            if (lookup.Type == 2) i = Pair(t, lookup, slots, i);
            else
                foreach (var subtable in lookup.Subtables)
                    if (FirstCoverage(t, lookup.Type, subtable) is var coverage && coverage > 0 && Covered(t, coverage, slots[i].Glyph))
                        throw Unsupported(lookup.Type switch { 1 => "single adjustment", 3 => "cursive attachment", _ => "contextual positioning" }, lookup.Type, slots[i].Scalar);
        }
    }

    // The coverage that decides whether a positioning lookup of an unsupported type would act at a glyph.
    private static int FirstCoverage(ReadOnlySpan<byte> t, int type, int st)
    {
        var format = U16(t, st);
        if (type is 7 or 8 && format == 3)
        {
            if (type == 7) return U16(t, st + 2) == 0 ? 0 : st + U16(t, st + 6);
            var p = st + 2 + 2 + 2 * U16(t, st + 2);
            return U16(t, p) == 0 ? 0 : st + U16(t, p + 2);
        }
        return st + U16(t, st + 2);
    }

    private static int ValueSize(ushort format) => 2 * System.Numerics.BitOperations.PopCount((uint)(format & 0xFF));

    // Pair adjustment at glyph i: the next glyph it can see is the second of the pair. Returns where the scan
    // continues: past the second glyph when the pair adjusts it too (HarfBuzz), else at i.
    private int Pair(ReadOnlySpan<byte> t, LayoutLookup lookup, Span<ShapeSlot> slots, int i)
    {
        var j = NextPosition(slots, i, lookup.Flag);
        if (j < 0) return i;
        var first = slots[i].Glyph; var second = slots[j].Glyph;
        foreach (var st in lookup.Subtables)
        {
            var format = U16(t, st);
            var coverage = CoverageIndex(t, st + U16(t, st + 2), first);
            if (coverage < 0) continue;
            var format1 = U16(t, st + 4); var format2 = U16(t, st + 6);
            int size1 = ValueSize(format1), size2 = ValueSize(format2);
            int record1, record2;
            if (format == 1)
            {
                Need(coverage < U16(t, st + 8), "Invalid pair adjustment subtable.");
                var set = st + U16(t, st + 10 + 2 * coverage);
                var recordSize = 2 + size1 + size2;
                int low = 0, high = U16(t, set) - 1, found = -1;
                while (low <= high)
                {
                    var middle = (low + high) >> 1; var at = set + 2 + middle * recordSize; var value = U16(t, at);
                    if (value == second) { found = at; break; }
                    if (value < second) low = middle + 1; else high = middle - 1;
                }
                if (found < 0) continue;
                record1 = found + 2; record2 = found + 2 + size1;
            }
            else
            {
                Need(format == 2, "Invalid pair adjustment format.");
                var class1 = ClassOf(t, st + U16(t, st + 8), first);
                var class2 = ClassOf(t, st + U16(t, st + 10), second);
                var count1 = U16(t, st + 12); var count2 = U16(t, st + 14);
                if (class1 >= count1 || class2 >= count2) continue;
                record1 = st + 16 + (class1 * count2 + class2) * (size1 + size2);
                record2 = record1 + size1;
            }
            ApplyValue(t, format1, record1, ref slots[i], lookup.Type);
            ApplyValue(t, format2, record2, ref slots[j], lookup.Type);
            return format2 != 0 ? j : i;
        }
        return i;
    }

    // A value record's horizontal advance goes to the glyph's kerning. Placements and vertical advances would
    // move a glyph off its pen position, which this renderer does not draw, so a non-zero one fails. Device
    // tables are ignored: Chrome shapes print text unhinted.
    private void ApplyValue(ReadOnlySpan<byte> t, ushort format, int at, ref ShapeSlot slot, int type)
    {
        if (format == 0) return;
        var p = at;
        if ((format & 1) != 0) { if (S16(t, p) != 0) throw Unsupported("glyph placement", type, slot.Scalar); p += 2; }
        if ((format & 2) != 0) { if (S16(t, p) != 0) throw Unsupported("glyph placement", type, slot.Scalar); p += 2; }
        if ((format & 4) != 0) { slot.Kern1000 += S16(t, p) * scale; p += 2; }
        if ((format & 8) != 0 && S16(t, p) != 0) throw Unsupported("vertical advance adjustment", type, slot.Scalar);
    }

    // ---- Legacy kern table ----

    private void LegacyKern(Span<ShapeSlot> slots, bool rightToLeft)
    {
        for (var i = 0; i < slots.Length; i++)
        {
            if (Skipped(slots, i, 0) || (slots[i].Flags & ShapeSlot.NonJoiner) != 0) continue;
            var j = NextPosition(slots, i, 0);
            if (j < 0) return;
            ref var slot = ref slots[i];
            if (rightToLeft)
            {
                // A legacy pair is in painting order, and its adjustment would go to the other glyph.
                if (LegacyPair(slots[j].Glyph, slot.Glyph, slot.Scalar) != 0) throw Unsupported("legacy kerning of right-to-left text", 0, slot.Scalar);
                continue;
            }
            var value = LegacyPair(slot.Glyph, slots[j].Glyph, slot.Scalar);
            if (value != 0) slot.Kern1000 += value * scale;
        }
    }

    // The kerning of a pair in a Microsoft kern table: format 0 horizontal subtables add up (an override
    // subtable replaces the sum); minimum subtables are ignored as HarfBuzz does.
    private int LegacyPair(ushort left, ushort right, int scalar)
    {
        var t = Kern;
        if (U16(t, 0) != 0) throw new FactsPdfException("FPDF1502", $"Font {font.PostScriptName} has an Apple kern table and no GPOS table, which FactsPDF does not read; Chrome kerns with it. Supply a font with GPOS kerning, or set font-kerning:none.");
        var tables = U16(t, 2);
        var p = 4; var total = 0;
        for (var s = 0; s < tables; s++)
        {
            var length = U16(t, p + 2); var coverage = U16(t, p + 4);
            var format = coverage >> 8;
            var horizontal = (coverage & 1) != 0; var minimum = (coverage & 2) != 0; var cross = (coverage & 4) != 0; var replace = (coverage & 8) != 0;
            if (horizontal && !minimum)
            {
                if (format != 0) throw new FactsPdfException("FPDF1502", $"Font {font.PostScriptName} has a kern table subtable of format {format}, which FactsPDF does not read; Chrome kerns with it. Set font-kerning:none or supply a font with GPOS kerning.");
                var pairs = U16(t, p + 6);
                var key = (uint)left << 16 | right;
                int low = 0, high = pairs - 1;
                while (low <= high)
                {
                    var middle = (low + high) >> 1; var at = p + 14 + 6 * middle; var value = U32(t, at);
                    if (value == key)
                    {
                        if (cross) throw Unsupported("cross-stream kerning", 0, scalar);
                        var kerning = S16(t, at + 4);
                        total = replace ? kerning : total + kerning;
                        break;
                    }
                    if (value < key) low = middle + 1; else high = middle - 1;
                }
            }
            // A single subtable may be longer than its 16-bit length field can say.
            if (tables == 1) break;
            Need(length >= 6, "Invalid kern subtable.");
            p += length;
        }
        return total;
    }

    // ---- Whether the space glyph is inert ----

    // Conservative: true whenever a lookup of the plan might see the glyph, so word-at-a-time shaping is used
    // only where it gives exactly what whole-text shaping gives.
    private bool References(ShapingPlan plan, ushort glyph)
    {
        foreach (var planned in plan.Substitutions)
            if (References(Gsub, planned.Lookup, true, glyph)) return true;
        foreach (var planned in plan.Positionings)
            if (References(Gpos, planned.Lookup, false, glyph)) return true;
        return plan.LegacyKern && LegacyReferences(glyph);
    }

    private bool References(ReadOnlySpan<byte> t, LayoutLookup lookup, bool substitution, ushort glyph)
    {
        if (!substitution && lookup.Type is 4 or 5 or 6) return false;
        if ((lookup.Flag & 0xE) != 0)
        {
            var glyphClass = GlyphClass(glyph);
            if (glyphClass == 1 && (lookup.Flag & 2) != 0 || glyphClass == 2 && (lookup.Flag & 4) != 0 || glyphClass == 3 && (lookup.Flag & 8) != 0) return true;
        }
        foreach (var st in lookup.Subtables)
        {
            var format = U16(t, st);
            if (substitution)
            {
                switch (lookup.Type)
                {
                    case 1 or 2 or 3:
                        if (Covered(t, st + U16(t, st + 2), glyph)) return true;
                        break;
                    case 4:
                    {
                        if (Covered(t, st + U16(t, st + 2), glyph)) return true;
                        var sets = U16(t, st + 4);
                        for (var s = 0; s < sets; s++)
                        {
                            var set = st + U16(t, st + 6 + 2 * s);
                            var ligatures = U16(t, set);
                            for (var k = 0; k < ligatures; k++)
                            {
                                var ligature = set + U16(t, set + 2 + 2 * k);
                                var components = U16(t, ligature + 2);
                                for (var c = 1; c < components; c++) if (U16(t, ligature + 2 + 2 * c) == glyph) return true;
                            }
                        }
                        break;
                    }
                    case 5 or 6:
                        if (ContextReferences(t, lookup.Type == 6, st, glyph)) return true;
                        break;
                    default:
                        return true;
                }
            }
            else
            {
                if (lookup.Type != 2) return true;
                if (Covered(t, st + U16(t, st + 2), glyph)) return true;
                var format1 = U16(t, st + 4); var format2 = U16(t, st + 6);
                int size1 = ValueSize(format1), size2 = ValueSize(format2);
                if (format == 1)
                {
                    var sets = U16(t, st + 8);
                    for (var s = 0; s < sets; s++)
                    {
                        var set = st + U16(t, st + 10 + 2 * s);
                        var count = U16(t, set);
                        for (var k = 0; k < count; k++) if (U16(t, set + 2 + k * (2 + size1 + size2)) == glyph) return true;
                    }
                }
                else
                {
                    var class2 = ClassOf(t, st + U16(t, st + 10), glyph);
                    var count1 = U16(t, st + 12); var count2 = U16(t, st + 14);
                    if (class2 >= count2) continue;
                    for (var c1 = 0; c1 < count1; c1++)
                    {
                        var record = st + 16 + (c1 * count2 + class2) * (size1 + size2);
                        for (var b = 0; b < size1 + size2; b += 2) if (S16(t, record + b) != 0) return true;
                    }
                }
            }
        }
        return false;
    }

    private static bool ContextReferences(ReadOnlySpan<byte> t, bool chain, int st, ushort glyph)
    {
        var format = U16(t, st);
        if (format == 3)
        {
            if (chain)
            {
                var p = st + 2;
                for (var sequence = 0; sequence < 3; sequence++)
                {
                    var count = U16(t, p);
                    for (var k = 0; k < count; k++) if (Covered(t, st + U16(t, p + 2 + 2 * k), glyph)) return true;
                    p += 2 + 2 * count;
                }
                return false;
            }
            var glyphs = U16(t, st + 2);
            for (var k = 0; k < glyphs; k++) if (Covered(t, st + U16(t, st + 6 + 2 * k), glyph)) return true;
            return false;
        }
        if (Covered(t, st + U16(t, st + 2), glyph)) return true;
        int setCount, setsAt, back = glyph, input = glyph, ahead = glyph;
        if (format == 1) { setCount = U16(t, st + 4); setsAt = st + 6; }
        else if (chain)
        {
            back = ClassOf(t, st + U16(t, st + 4), glyph); input = ClassOf(t, st + U16(t, st + 6), glyph); ahead = ClassOf(t, st + U16(t, st + 8), glyph);
            setCount = U16(t, st + 10); setsAt = st + 12;
        }
        else { input = ClassOf(t, st + U16(t, st + 4), glyph); setCount = U16(t, st + 6); setsAt = st + 8; }
        for (var s = 0; s < setCount; s++)
        {
            var offset = U16(t, setsAt + 2 * s);
            if (offset == 0) continue;
            var set = st + offset;
            var rules = U16(t, set);
            for (var r = 0; r < rules; r++)
            {
                var rule = set + U16(t, set + 2 + 2 * r);
                if (chain)
                {
                    var p = rule;
                    var count = U16(t, p);
                    for (var k = 0; k < count; k++) if (U16(t, p + 2 + 2 * k) == back) return true;
                    p += 2 + 2 * count;
                    count = U16(t, p);
                    for (var k = 0; k < count - 1; k++) if (U16(t, p + 2 + 2 * k) == input) return true;
                    p += 2 + 2 * Math.Max(0, count - 1);
                    count = U16(t, p);
                    for (var k = 0; k < count; k++) if (U16(t, p + 2 + 2 * k) == ahead) return true;
                }
                else
                {
                    var count = U16(t, rule);
                    for (var k = 0; k < count - 1; k++) if (U16(t, rule + 4 + 2 * k) == input) return true;
                }
            }
        }
        return false;
    }

    private bool LegacyReferences(ushort glyph)
    {
        var t = Kern;
        if (U16(t, 0) != 0) return true;
        var tables = U16(t, 2);
        var p = 4;
        for (var s = 0; s < tables; s++)
        {
            var length = U16(t, p + 2); var coverage = U16(t, p + 4);
            if (coverage >> 8 != 0) return true;
            var pairs = U16(t, p + 6);
            for (var k = 0; k < pairs; k++)
            {
                var at = p + 14 + 6 * k;
                if (U16(t, at) == glyph || U16(t, at + 2) == glyph) return true;
            }
            if (tables == 1) break;
            Need(length >= 6, "Invalid kern subtable.");
            p += length;
        }
        return false;
    }
}
