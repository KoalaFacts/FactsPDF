namespace FactsPDF;

internal enum TextAlignment { Left, Center, Right, Justify }
internal enum TextJustifyKind : byte { Auto, None, InterWord, InterCharacter }
// Table-cell content placement within a measured whole row; not CSS inline baseline alignment.
// DefaultMiddle is the user-agent sheet's middle: it centres a cell in a row that stays whole and, since a
// split row cannot centre, leaves the cell at the top there; an authored middle fails in a split row.
internal enum CellVerticalAlign { Top, Middle, Bottom, DefaultMiddle }
[Flags]
internal enum TextDecoration { None = 0, Underline = 1, LineThrough = 2, Overline = 4, GrammarError = 8, SpellingError = 16 }

// One text-shadow layer with its resolved colour; offsets are page points (positive x right, positive y down).
internal readonly record struct TextShadow(double X, double Y, Rgb Color);
internal static class TextDecorationCommands
{
    internal static int Count(TextDecoration decoration) =>
        System.Numerics.BitOperations.PopCount((uint)decoration);
}
internal enum TextDecorationPattern { Solid, Dashed, Dotted }
internal enum InlineAlignKind : byte { Baseline, Middle, Top, Bottom, TextTop, TextBottom, Shift, Sub, Super, BaselineMiddle }
// An atomic inline's vertical-align. Shift raises the box's bottom above the baseline by an
// absolute length in points (negative lowers it), or by a percentage of the line-height.
internal readonly record struct InlineVerticalAlign(InlineAlignKind Kind, double Shift = 0, bool IsPercent = false)
{
    internal static bool TryParse(string value, out InlineVerticalAlign result, double? elementFontSize = null,
        double? rootFontSize = null)
    {
        result = value switch
        {
            "baseline" => new(InlineAlignKind.Baseline),
            "middle" => new(InlineAlignKind.Middle),
            "top" => new(InlineAlignKind.Top),
            "bottom" => new(InlineAlignKind.Bottom),
            "text-top" => new(InlineAlignKind.TextTop),
            // The middle of the box on the baseline: what align="middle" and align="center" on img ask for.
            "-webkit-baseline-middle" => new(InlineAlignKind.BaselineMiddle),
            "text-bottom" => new(InlineAlignKind.TextBottom),
            "sub" => new(InlineAlignKind.Sub),
            "super" => new(InlineAlignKind.Super),
            _ => default,
        };
        if (value is "baseline" or "middle" or "top" or "bottom" or "text-top" or "text-bottom" or "sub" or "super" or "-webkit-baseline-middle") return true;
        var negative = value.StartsWith('-');
        var magnitude = negative || value.StartsWith('+') ? value[1..] : value;
        if (magnitude.Length == 0 || magnitude[0] is '-' or '+'
            || !CssBoxValues.TryLength(magnitude, out var length, out _, rootFontSize, allowRem: true,
                elementFontSize, allowEm: true))
            return false;
        result = new(InlineAlignKind.Shift, negative ? -length.Value : length.Value, length.IsPercent);
        return true;
    }
}
internal enum TextTransform { None, Uppercase, Lowercase, Capitalize }

// CSS font-variant-caps: Chrome synthesises small capitals for these faces at 11/16 of the font size.
internal enum FontVariantCaps { Normal, SmallCaps, AllSmallCaps, PetiteCaps, AllPetiteCaps, Unicase, TitlingCaps }
internal enum TextVisibility : byte { Visible, Hidden, Collapse }
/// <summary>
/// The font-size keyword a size derives from (Blink's FontDescription::KeywordSize): an absolute-size
/// keyword set here or inherited, or <see cref="None"/> for a length, percentage, em, rem, smaller or
/// larger. The initial medium is the default value, so every constructed style starts at medium.
/// </summary>
internal enum FontSizeKeyword : byte { Medium, None, XxSmall, XSmall, Small, Large, XLarge, XxLarge, XxxLarge }
internal enum OverflowKind : byte { Visible, Hidden, Clip, Scroll, Auto }
// An intrinsic or extrinsic sizing keyword of width, min-width or max-width (CSS Box Sizing 3/4):
// min-content, max-content, fit-content and stretch (-webkit-fill-available). None: a length, auto or none.
internal enum SizeKeyword : byte { None, MinContent, MaxContent, FitContent, Stretch }
// The width keywords of one box; the matching CssLength property is null while a keyword is set.
internal readonly record struct SizeKeywords(SizeKeyword Width, SizeKeyword MinWidth, SizeKeyword MaxWidth)
{
    internal bool Any => Width != SizeKeyword.None || MinWidth != SizeKeyword.None || MaxWidth != SizeKeyword.None;
}
// overflow-clip-margin (CSS Overflow 3/4): the box edge an overflow:clip box clips to and how far beyond it.
internal enum ClipMarginBox : byte { PaddingBox, ContentBox, BorderBox }
internal readonly record struct OverflowClipMargin(ClipMarginBox Box, double Length);
// The computed list-style-type: a symbol (disc, circle, square), a predefined counter style the marker
// prints its ordinal in (see CounterStyles), a string, or none.
// Disclosure is the first summary of a details element: its user-agent marker, a triangle that
// points right while the details is closed and down while it is open. Author CSS can only replace it
// (list-style-type:none removes it); it is never written as a type name.
internal enum ListMarkerKind
{
    Disc, Circle, Square, Decimal, LowerAlpha, UpperAlpha, LowerRoman, UpperRoman, None, Disclosure,
    DecimalLeadingZero, LowerGreek, Armenian, LowerArmenian, Georgian, CjkDecimal, CjkEarthlyBranch, CjkHeavenlyStem,
    Hiragana, Katakana, HiraganaIroha, KatakanaIroha,
    // A string list-style-type: BoxStyle.MarkerString is the marker's whole text.
    String
}
// Each channel is held as one byte (n/255): every colour CSS gives FactsPDF is a byte per channel,
// and A is the CSS alpha quantised to one byte, as Chrome's PDF backend stores paint alpha. Four
// bytes keep a colour smaller than the three doubles it replaced, so alpha costs no style or
// placed-marker allocation. A of 1 is opaque and paints through the legacy opaque PDF path byte
// for byte; 0 paints nothing.
internal readonly record struct Rgb
{
    private readonly byte r, g, b, a;

    internal Rgb(double r, double g, double b, double a = 1)
    {
        this.r = Quantise(r);
        this.g = Quantise(g);
        this.b = Quantise(b);
        this.a = Quantise(a);
    }

    internal double R => r / 255d;
    internal double G => g / 255d;
    internal double B => b / 255d;
    internal double A => a / 255d;
    internal bool IsInvisible => a == 0;

    private static byte Quantise(double value) =>
        (byte)Math.Round(Math.Clamp(value, 0, 1) * 255, MidpointRounding.AwayFromZero);
}
// Computed text style. Treat every published instance as immutable: the root style, a parent's
// style and any style stored in the document model or a run are shared, and adjacent runs with
// equal styles coalesce by value. The setters exist only so CSS computing can apply all of one
// element's text declarations to a single private copy (HtmlDocumentReader, CssStylesheets.Compute),
// instead of allocating a full copy per declaration. Nothing else may assign these properties.
internal sealed record TextEmphasisPaint(string? Mark, Rgb? Color);

internal sealed record TextStyle
{
    internal TextStyle(double fontSize, double lineHeight, Rgb color, TextAlignment alignment)
    {
        FontSize = fontSize;
        LineHeight = lineHeight;
        Color = color;
        Alignment = alignment;
    }

    /// <summary>
    /// The <see cref="LineHeight"/> of line-height:normal, the CSS initial value and the user-agent
    /// default: the line box takes its height from the first font's metrics (see TextLines).
    /// A specified unitless line-height is from 1 to 10, so a negative multiplier is never authored.
    /// </summary>
    internal const double NormalLineHeight = -1;

    public double FontSize { get; set; }
    public double LineHeight { get; set; }
    /// <summary>Whether line-height computes to normal (neither a multiplier nor a length).</summary>
    internal bool HasNormalLineHeight => AbsoluteLineHeight is null && LineHeight < 0;
    public Rgb Color { get; set; }
    // -webkit-text-fill-color: null is currentColor, otherwise glyphs paint this colour while
    // text decorations and borders keep Color.
    public Rgb? TextFillColor { get; set; }
    public TextAlignment Alignment { get; set; }
    public double MarginBefore { get; set; }
    public double MarginAfter { get; set; }
    // Chrome's quirks mode: the margin is the element's user-agent default, which is dropped at the start
    // (before) or the end (after, a paragraph's only) of the body or of a table cell. Not inherited.
    internal bool QuirkyMarginBefore { get; set; }
    internal bool QuirkyMarginAfter { get; set; }
    public bool BreakBefore { get; set; }
    public bool BreakAfter { get; set; }
    /// <summary>Computed font-weight, 1 to 1000 (CSS Fonts 4); 400 is normal.</summary>
    public float Weight { get; set; } = 400;
    /// <summary>Computed font-style as font matching sees it (oblique 0deg computes upright).</summary>
    public FontSlant Slant { get; set; }
    /// <summary>Computed font-stretch percentage; 100 is normal.</summary>
    public float Stretch { get; set; } = 100;
    /// <summary>The resolved font-family list, or null when no entry names a family this conversion has (the default chains apply).</summary>
    public FontFamilyList? Families { get; set; }
    /// <summary>font-synthesis as font matching reads it: bit 1 forbids a synthesized bold (weight none), bit 2 a synthesized italic (style none).</summary>
    public byte FontSynthesis { get; set; }
    internal bool AllowsSyntheticBold => (FontSynthesis & 1) == 0;
    internal bool AllowsSyntheticItalic => (FontSynthesis & 2) == 0;
    // Shaping switches (TextShaping): bit 1 font-kerning:none, bit 2 text-rendering:optimizeSpeed.
    public byte Shaping { get; set; }
    /// <summary>direction and what text-align:start and end resolve to (see <see cref="TextDirection"/>); inherited.</summary>
    internal byte Direction { get; set; }
    internal bool RightToLeft => (Direction & TextDirection.RightToLeft) != 0;
    /// <summary>Whether the weight selects the bold default chain (above 500); setting it writes 700 or 400.</summary>
    public bool Bold { get => Weight > 500; set => Weight = value ? 700 : 400; }
    /// <summary>Whether the style is italic or oblique; setting it writes italic or normal.</summary>
    public bool Italic { get => Slant != FontSlant.Normal; set => Slant = value ? FontSlant.Italic : FontSlant.Normal; }

    /// <summary>
    /// Whether glyphs in these styles, drawn with the same font, paint identically and so share one
    /// placed run: the styles are equal, or differ only in the font matching inputs (weight, style,
    /// stretch, family, font-synthesis), the keyword the size came from or the case language, which have already chosen the font, size and glyphs. Weights 600 and 800 both drawn with the
    /// bold chain stay one run, as they did when the style held only a bold flag.
    /// </summary>
    internal static bool PaintsAlike(TextStyle a, TextStyle b)
    {
        if (a == b) return true;
        if (a.Weight == b.Weight && a.Slant == b.Slant && a.Stretch == b.Stretch && ReferenceEquals(a.Families, b.Families) && a.FontSynthesis == b.FontSynthesis
            && a.SizeKeyword == b.SizeKeyword && a.CaseLanguage == b.CaseLanguage) return false;
        return (a with { Weight = b.Weight, Slant = b.Slant, Stretch = b.Stretch, Families = b.Families, FontSynthesis = b.FontSynthesis,
            SizeKeyword = b.SizeKeyword, CaseLanguage = b.CaseLanguage }) == b;
    }
    public bool KeepWithNext { get; set; }
    public TextDecoration Decoration { get; set; }
    public double? AbsoluteLineHeight { get; set; }
    public bool NoWrap { get; set; }
    public CssLength FirstLineIndent { get; set; }
    public double LetterSpacing { get; set; }
    public double WordSpacing { get; set; }
    // text-justify: auto and inter-word justify at spaces; none leaves ragged; inter-character spreads all glyphs.
    public TextJustifyKind TextJustify { get; set; }
    public FontVariantCaps FontVariantCaps { get; set; }
    // -webkit-text-stroke: outline width in points painted over the glyph fill; colour null is currentColor.
    public double TextStrokeWidth { get; set; }
    public Rgb? TextStrokeColor { get; set; }
    // text-emphasis-style/color live in one nullable paint record so an ordinary TextStyle stays small.
    public TextEmphasisPaint? Emphasis { get; set; }
    public TextShadow[]? TextShadows { get; set; }
    // Inline text background rectangle painted behind a run (::first-letter / ::first-line / ::details-content).
    public Rgb? TextBackground { get; set; }
    public TextTransform Transform { get; set; }
    /// <summary>The case rules text-transform follows: the language (lang) of the element, set only on text that transforms.</summary>
    public CaseLanguage CaseLanguage { get; set; }
    public bool BreakWords { get; set; }
    public bool PreserveLineBreaks { get; set; }
    public bool PreserveSpaces { get; set; }
    public Rgb? DecorationColor { get; set; }
    public TextDecorationPattern DecorationPattern { get; set; }
    public bool BreakAll { get; set; }
    /// <summary>word-break:keep-all: no break between letters, ideographs, kana or Hangul syllables.</summary>
    public bool KeepAll { get => (flow & 1) != 0; set => Bit(1, value); }
    /// <summary>hyphens:none: a soft hyphen (U+00AD) is no line break opportunity; manual, the initial value, breaks there and shows a hyphen.</summary>
    public bool NoHyphens { get => (flow & 2) != 0; set => Bit(2, value); }
    /// <summary>white-space:break-spaces (white-space-collapse:break-spaces): preserved spaces never hang and each may wrap.</summary>
    public bool BreakSpaces { get => (flow & 4) != 0; set => Bit(4, value); }
    /// <summary>tab-size: a count of space advances, or, stored negated, a length in points.</summary>
    public float TabSize { get; set; } = 8;
    internal bool TabSizeIsLength => TabSize < 0;
    /// <summary>line-break; Normal is also auto.</summary>
    public LineBreakStrictness LineBreak { get => (LineBreakStrictness)((flow >> 3) & 3); set => flow = (byte)((flow & ~(3 << 3)) | ((int)value << 3)); }
    /// <summary>visibility (inherited): hidden and collapse keep the layout and paint nothing.</summary>
    public TextVisibility Visibility { get => (TextVisibility)((flow >> 5) & 3); set => flow = (byte)((flow & ~(3 << 5)) | ((int)value << 5)); }
    /// <summary>
    /// Blink's "absolute size" flag: font-size came from an absolute length here or on an ancestor,
    /// not from a keyword (the initial medium included). Chrome rescales a keyword-based size when
    /// the family becomes the generic monospace (to its 13px monospace default); an absolute one never.
    /// </summary>
    public bool FontSizeAbsolute { get => (flow & 0x80) != 0; set => Bit(0x80, value); }
    /// <summary>
    /// The absolute-size keyword the font size derives from, which Chrome looks up again in its 13px
    /// monospace table when the family becomes (or stops being) exactly the generic monospace.
    /// </summary>
    public FontSizeKeyword SizeKeyword { get; set; }
    // The line breaking and visibility switches above, packed into one byte: a style is allocated per element.
    private byte flow;
    private void Bit(int bit, bool on) => flow = (byte)(on ? flow | bit : flow & ~bit);
    /// <summary>word-break:break-word, which wraps like overflow-wrap:anywhere whatever overflow-wrap computes to.</summary>
    public bool BreakWordsByWordBreak { get; set; }
    /// <summary>overflow-wrap:anywhere: wraps like break-word, but its breaks also count for min-content.</summary>
    public bool BreakAnywhere { get; set; }
    /// <summary>Whether a token too wide for a fresh line may break between glyphs (overflow-wrap:break-word/anywhere or word-break:break-word).</summary>
    public bool EmergencyBreak => BreakWords || BreakWordsByWordBreak;
    public string? LinkUri { get; set; }
    /// <summary>text-decoration-thickness in points, null for auto, or, stored negated, the font size of the
    /// ancestor whose lines of automatic thickness this text carries.</summary>
    public double? DecorationThickness { get; set; }
    public double? UnderlineOffset { get; set; }
    public TextAlignment? LastLineAlignment { get; set; }
    /// <summary>
    /// Computed CSS orphans and widows, or 0 for the initial value 2 (see
    /// <see cref="LineBreakControl"/>), so the default style needs no assignment.
    /// </summary>
    public ushort Orphans { get; set; }
    public ushort Widows { get; set; }
    // Retain relative outside margins until containing-block content width is known.
    public CssLength? PercentMarginBefore { get; set; }
    public CssLength? PercentMarginAfter { get; set; }
    /// <summary>border-collapse:collapse (inherited); only a table's own computed value is read.</summary>
    public bool CollapseBorders { get; set; }
    /// <summary>border-spacing (whole pixels), caption-side:bottom and empty-cells:hide, all inherited,
    /// packed into one word (see <see cref="TableSpacing"/>); only a table's, caption's or cell's own value is read.</summary>
    public uint TableBits { get; set; }
}
// Diagnostic provenance is separate from TextStyle equality: adjacent identical
// computed styles must still coalesce regardless of their source elements.
internal record TextRun(string Text, TextStyle Style, bool IsBreak = false, int SourceOffset = -1);
// An img or svg with display:inline (the default): an atomic inline box in its paragraph's line
// boxes. Style is the parent inline's style, whose baseline, x-height and link the box aligns to
// and inherits; the image's own box style is on Image.
internal sealed record InlineImageRun(ImageNode Image, TextStyle Style)
    : TextRun("", Style, false, Image.SourceOffset);
// The start or end of an inline element's box (see InlineBox): its padding, border and margin take
// room in the line, its background and borders are painted around the text it holds, and its
// vertical-align shifts the text. Style is the box's own text style.
// Continuation: the start of a box that a block inside it split (CSS 2.1 section 9.2.1.1). It carries
// on the box after the block, so it has no start edge (margin, border and padding) of its own and
// paints no left border, like a fragment that continues from an earlier line.
internal sealed record InlineBoxRun(InlineBox Box, bool IsStart, TextStyle Style, bool Continuation = false)
    : TextRun("", Style, false, Box.SourceOffset);
// An atomic inline-level block (display:inline-block, inline-flex or inline-grid): Node is the block
// box its content is read into, laid out as one block formatting context at its shrink-to-fit width
// (InlineBlocks) and placed in its paragraph's line boxes like an inline image. Style is the parent
// inline's style, whose baseline and link the box aligns to.
internal sealed record InlineBlockRun(BlockNode Node, TextStyle Style)
    : TextRun("", Style, false, Node.SourceOffset)
{
    // The last layout and the intrinsic widths, reused by the several passes line breaking makes.
    internal InlineBlocks.Laid? Laid;
    internal (double Min, double Max)? Intrinsic;
}
internal sealed record Paragraph(TextStyle Style, int SourceOffset = -1) : BlockChild
{
    private const uint AnonymousBit = 0x8000_0000;

    // SourceOffset + 1 in the low 31 bits (a source offset is a string index, so at most
    // int.MaxValue - 1, and -1 means none) and IsAnonymous in the top bit, kept in the run list's
    // spare four bytes: an int and a bool beside the list cost a paragraph 48 bytes, this 40.
    private TextRunList runs = new() { OwnerBits = checked((uint)(SourceOffset + 1)) };

    public int SourceOffset
    {
        get => (int)(runs.OwnerBits & ~AnonymousBit) - 1;
        init => runs.OwnerBits = (runs.OwnerBits & AnonymousBit) | checked((uint)(value + 1));
    }

    // A paragraph is its own block child: true for text directly inside a block (or a list
    // marker's generated line), false for the one paragraph a p, pre or heading element holds.
    // Set when the reader adds it to its parent, so no wrapper object per paragraph is needed.
    public bool IsAnonymous
    {
        get => (runs.OwnerBits & AnonymousBit) != 0;
        set => runs.OwnerBits = value ? runs.OwnerBits | AnonymousBit : runs.OwnerBits & ~AnonymousBit;
    }

    // Sized exactly when the reader knows how many runs the paragraph element holds; a
    // one-run paragraph keeps its run in the list's inline slot and allocates no array.
    public Paragraph(TextStyle style, int sourceOffset, int runCapacity) : this(style, sourceOffset)
        => runs = new(runCapacity) { OwnerBits = runs.OwnerBits };

    // The runs are stored in the paragraph itself (an array and a count) instead of a separate
    // List object per paragraph; Runs returns them by reference so Add grows this paragraph's copy.
    public ref TextRunList Runs => ref runs;
}

/// <summary>A paragraph's growable run list, stored inline in its <see cref="Paragraph"/>.</summary>
/// <remarks>
/// A lone run is kept in the list's own slot; only a second run allocates an array (2, then
/// doubling), so a one-run paragraph such as <c>&lt;p&gt;text&lt;/p&gt;</c> allocates no array.
/// </remarks>
internal struct TextRunList : IReadOnlyList<TextRun>
{
    // null (no runs), the single TextRun, or a TextRun[] holding every run.
    private object? items;
    private int count;

    // Not part of the list: four bytes the owning Paragraph keeps here (its source offset and
    // anonymous flag) because the struct pads an object and an int to 16 bytes anyway.
    internal uint OwnerBits;

    internal TextRunList(int capacity) => items = capacity > 1 ? new TextRun[capacity] : null;

    public readonly int Count => count;

    /// <summary>How many runs fit before the list grows (0 before the first run, 1 for the inline slot).</summary>
    public readonly int Capacity => items is TextRun[] array ? array.Length : items is null ? 0 : 1;

    public readonly TextRun this[int index]
        => (uint)index < (uint)count ? At(items, index) : throw new ArgumentOutOfRangeException(nameof(index));

    private static TextRun At(object? items, int index)
        => items is TextRun[] array ? array[index] : (TextRun)items!;

    internal void Add(TextRun run)
    {
        if (items is TextRun[] array)
        {
            if (count == array.Length) Array.Resize(ref array, checked(array.Length * 2));
            array[count++] = run;
            items = array;
        }
        else if (count == 0)
        {
            items = run;
            count = 1;
        }
        else
        {
            items = new TextRun[] { (TextRun)items!, run };
            count = 2;
        }
    }

    /// <summary>Removes the last run, which must exist.</summary>
    internal void RemoveLast()
    {
        if (count == 0) throw new InvalidOperationException("The run list is empty.");
        if (items is TextRun[] array) array[count - 1] = null!;
        else items = null;
        count--;
    }

    internal readonly bool HasBreak()
    {
        for (var i = 0; i < count; i++)
            if (At(items, i).IsBreak) return true;
        return false;
    }

    public readonly Enumerator GetEnumerator() => new(items, count);
    readonly IEnumerator<TextRun> IEnumerable<TextRun>.GetEnumerator() => GetEnumerator();
    readonly System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    internal struct Enumerator(object? items, int count) : IEnumerator<TextRun>
    {
        private int index = -1;
        public readonly TextRun Current => At(items, index);
        readonly object System.Collections.IEnumerator.Current => Current;
        public bool MoveNext() => ++index < count;
        public void Reset() => index = -1;
        public readonly void Dispose() { }
    }
}
internal record PlacedText(string Text, double X, double Baseline, TextStyle Style, PdfFont? Font = null, double Width = 0)
{
    // -1: plain runs keep no offset, so they stay 64 bytes; see LocatedText.
    internal virtual int SourceOffset => -1;
    // Which element's content the run is, for Tagged PDF: the start offset of the innermost element holding
    // its first glyph, RunOwner.Unowned, RunOwner.Artifact (page furniture) or a list marker (RunOwner.Marker).
    // Only OwnedText and LocatedText store it, so an untagged plain run stays 64 bytes.
    internal virtual int Owner => RunOwner.Unowned;
    // Settable for LineSnapping, which moves the finished runs of a page in place.
    public double Baseline { get; set; } = Baseline;
    // The part of the distance from the line box's top down to the baseline that is not whole CSS pixels
    // (LineSnapping): zero for most lines, so a plain run does not store it.
    internal virtual float LineFraction => 0;
}
// A run of a tagged document: the owner packs into the padding a plain run's object has no use for.
internal sealed record OwnedText(string Text, double X, double Baseline, TextStyle Style, PdfFont? Font, double Width,
    int OwnerValue, float Fraction = 0) : PlacedText(Text, X, Baseline, Style, Font, Width)
{
    internal override int Owner => OwnerValue;
    internal override float LineFraction => Fraction;
}

// How a placed run names the element that owns it. Non-negative values are element start offsets.
internal static class RunOwner
{
    internal const int Unowned = -1;
    internal const int Artifact = -2;
    internal static int Marker(int itemOffset) => -(itemOffset + 3);
    internal static bool IsMarker(int owner) => owner <= -3;
    internal static int MarkerItem(int owner) => -owner - 3;
}
// A decorated or linked run keeps its paragraph's source offset for the paint-stage
// failures only such runs can raise; `with` copies keep the derived type and offset.
internal sealed record LocatedText(string Text, double X, double Baseline, TextStyle Style, PdfFont? Font, double Width,
    int Offset, int OwnerValue = RunOwner.Unowned, float Fraction = 0) : PlacedText(Text, X, Baseline, Style, Font, Width)
{
    internal override int SourceOffset => Offset;
    internal override int Owner => OwnerValue;
    internal override float LineFraction => Fraction;
}
// SourceOffset is the list item's; it packs beside Kind, so a disc stays 56 bytes.
internal sealed record PlacedDisc(double X, double Y, double Radius, Rgb Color, ListMarkerKind Kind = ListMarkerKind.Disc,
    int SourceOffset = -1);
// LinkUri: an inline image inside a link, whose box becomes the link annotation's rectangle.
// Decoration: an inline image's own padding, border and background, painted just before it, with
// X and Top relative to the image's (so moving the image moves it too).
internal sealed record PlacedImage(PdfImage? Image, double X, double Top, double Width, double Height,
    SvgGraphic? Vector = null, string? LinkUri = null, int SourceOffset = -1, PaintedBox? Decoration = null,
    ObjectPlacement? Placement = null)
{
    /// <summary>The rounded corners of the content box, which cut the picture (CSS Backgrounds 3, section 4.3).</summary>
    internal CornerRadii Radii { get; init; }

    /// <summary>The opacity of the picture, which is the whole element's: one with paint of its own takes none.</summary>
    internal double Opacity { get; init; } = 1;

    /// <summary>An inline box's outline, which paints above the page's text as Chrome paints outlines.</summary>
    internal bool IsOutline { get; init; }

    /// <summary>This picture with the corners and opacity its box gives it; the lengths are of the content in the border box.</summary>
    internal PlacedImage In(BoxStyle style, double left, double top, double outerWidth, double outerHeight) => this with
    {
        Radii = ImageLayout.ContentRadii(style, left, top, Width, Height, outerWidth, outerHeight),
        Opacity = style.Effects.Opacity
    };

    internal int CommandCount => Vector?.CommandCount ?? (Image is null ? 0 : 1);
}
/// <summary>
/// A rectangle (the padding box of an overflow:hidden, clip, scroll or auto box, in top-origin page points)
/// that clips what it holds: the page's runs, list markers and images in the given index ranges and the
/// paint boxes that name it. Parent is the enclosing region's number plus one, or 0.
/// </summary>
// Radii: the rounded corners of a box that clips both axes and has border-radius (default: a rectangle).
internal sealed record ClipRegion(double X, double Top, double Width, double Height, bool ClipX, bool ClipY,
    int RunStart, int RunEnd, int DiscStart, int DiscEnd, int ImageStart, int ImageEnd, CornerRadii Radii = default,
    ClipOutline? Outline = null)
{
    public int Parent { get; set; }
}

internal sealed class LayoutPage
{
    // Created by the first clipped box, so a page without one allocates no list.
    private List<ClipRegion>? clips;
    private static readonly List<ClipRegion> NoClips = [];
    public List<ClipRegion> Clips => clips ?? NoClips;
    internal List<ClipRegion> WritableClips => clips ??= [];
    /// <summary>The document's element structure, shared by every page; null for an untagged document.</summary>
    internal DocumentStructure? Structure { get; set; }
    /// <summary>The targets of the document's in-document links, shared by every page; null when it has none.</summary>
    internal LinkTargets? LinkTargets { get; set; }
    public List<PlacedText> Runs { get; } = [];
    public List<PaintedBox> PaintBoxes { get; } = [];
    public List<PlacedDisc> Discs { get; } = [];
    public List<PlacedImage> Images { get; } = [];
    /// <summary>The right-most border-box edge of the blocks laid out on the page, painted or not (print shrink).</summary>
    internal double LayoutRight { get; set; } = double.NegativeInfinity;
    /// <summary>What a separately laid out part leaves to the page it lands on.</summary>
    internal Holds? Holds { get; set; }
    /// <summary>Set on the view of a transformed box, whose coordinates are not the page's.</summary>
    internal bool IsTransformed { get; set; }
    // Created by the first box with opacity below 1 or a transform, so a page without one allocates no list.
    private List<EffectRegion>? effects;
    private static readonly List<EffectRegion> NoEffects = [];
    public List<EffectRegion> Effects => effects ?? NoEffects;
    internal List<EffectRegion> WritableEffects => effects ??= [];
    /// <summary>The regions of absolutely positioned boxes, in the order they were placed; set once the page is complete.</summary>
    internal EffectRegion[]? AbsoluteRegions { get; set; }

    /// <summary>Puts a box under everything else on the page (the canvas), keeping the effect regions' box ranges.</summary>
    internal void InsertBackdrop(PaintedBox box)
    {
        PaintBoxes.Insert(0, box);
        if (effects is null) return;
        for (var i = 0; i < effects.Count; i++)
            effects[i] = effects[i].ShiftBoxes(1);
    }
}

/// <summary>
/// The page fragment of a box that creates a stacking context through a paint effect: opacity below 1
/// (Alpha, the opacity quantised to a byte as Chrome's PDF backend stores it) and/or a transform
/// (Transform: the PDF cm operands in page coordinates, the transform-origin already folded in). It holds
/// the page's runs, list markers, images and paint boxes in the given index ranges. Like every stacking
/// context with z-index:auto (CSS 2 Appendix E, step 8) it paints after all the in-flow content around it,
/// in tree order (Order is the box's paint order). Parent is the enclosing region's number plus one, or 0;
/// ClipCount is how many clip regions the page held when the region was made, which tells the clips inside
/// it (made before it) from the ones around it (made after it); the clips before ClipStart belong to earlier content.
/// A region without an effect only puts content in order: the items of a flex container, a grid or a row of
/// floats that overlap (FlexLayout.PaintLayers).
/// </summary>
internal sealed record EffectRegion(byte Alpha, PdfMatrix? Transform, int Order, int SourceOffset,
    int RunStart, int RunEnd, int DiscStart, int DiscEnd, int ImageStart, int ImageEnd, int BoxStart, int BoxEnd,
    int ClipCount)
{
    public int Parent { get; set; }
    internal int ClipStart { get; init; }
    /// <summary>All the items of one container. In Chrome they are painted where they stand in the page's
    /// content, not after all of it, so nothing later may overlap them (TextLayout.CheckItemsLast).</summary>
    internal bool HoldsItems { get; init; }
    internal bool IsEffect => Alpha < 255 || Transform is not null;
    /// <summary>The absolutely positioned box the region holds, painted above all the in-flow content.</summary>
    internal AbsoluteBox? Absolute { get; init; }

    internal EffectRegion ShiftBoxes(int by) => this with { BoxStart = BoxStart + by, BoxEnd = BoxEnd + by, Parent = Parent };
}

/// <summary>A 2D affine matrix with the PDF cm operand order: x' = A x + C y + E, y' = B x + D y + F.</summary>
internal readonly record struct PdfMatrix(double A, double B, double C, double D, double E, double F)
{
    internal static PdfMatrix Identity => new(1, 0, 0, 1, 0, 0);
    internal bool IsSingular => Math.Abs(A * D - B * C) < 1e-12;
    internal (double X, double Y) Apply(double x, double y) => (A * x + C * y + E, B * x + D * y + F);
}

// OmitLeftEdge and OmitRightEdge: a fragment of an inline box that continues from an earlier line or
// onto a later one (box-decoration-break:slice) has no left or right border there.
internal sealed record PaintedBox(double X, double Top, double Width, double Height,
    BoxStyle Style, Rgb TextColor, int Order,
    bool IsFirstFragment = true, bool IsLastFragment = true, int SourceOffset = -1, int Clip = 0,
    bool OmitLeftEdge = false, bool OmitRightEdge = false)
{
    // One byte for the flags below, so that a box stays as small as its numbers.
    private readonly byte marks = (byte)((OmitLeftEdge ? 1 : 0) | (OmitRightEdge ? 2 : 0));
    private byte With(byte mark, bool set) => (byte)(set ? marks | mark : marks & ~mark);
    public bool OmitLeftEdge { get => (marks & 1) != 0; init => marks = With(1, value); }
    public bool OmitRightEdge { get => (marks & 2) != 0; init => marks = With(2, value); }

    /// <summary>A line of a border-collapse grid that <see cref="CollapsedPaintOrder"/> has yet to order.</summary>
    internal bool IsGridLine { get => (marks & 4) != 0; init => marks = With(4, value); }

    /// <summary>Part of a flex or grid item, which paints above the grid lines of the table around it.</summary>
    internal bool InItem { get => (marks & 8) != 0; init => marks = With(8, value); }

    /// <summary>Part of the content of a table cell, not the cell's own box.</summary>
    internal bool InCell { get => (marks & 16) != 0; init => marks = With(16, value); }

    internal double LeftBorderWidth => OmitLeftEdge ? 0 : Style.BorderLeft.EffectiveWidth;
    internal double RightBorderWidth => OmitRightEdge ? 0 : Style.BorderRight.EffectiveWidth;

    // A page fragment can be shorter than its specified border. Use the same
    // clipped geometry for serialization and display-command accounting.
    internal double TopBorderHeight => IsFirstFragment
        ? Math.Min(Math.Max(0, Height), Style.BorderTop.EffectiveWidth) : 0;
    internal double BottomBorderHeight => IsLastFragment
        ? Math.Min(Math.Max(0, Height), Style.BorderBottom.EffectiveWidth) : 0;

    // Counts the optional outline as a single PDF stroke command.
    // Exactly the nonzero rectangles emitted by PdfPaintSerializer.Rect.
    // An empty background or vertical edge of a zero-height box costs 0.
    public int CommandCount => CountCommands(Width, Height, Style, IsFirstFragment, IsLastFragment, OmitLeftEdge, OmitRightEdge);

    // The same count for a box that has not been allocated, so a caller can charge a
    // paint-free box and skip creating it.
    internal static int CountCommands(double width, double height, BoxStyle style,
        bool isFirstFragment = true, bool isLastFragment = true, bool omitLeftEdge = false, bool omitRightEdge = false)
    {
        if (style.HasRoundedCorners)
            return width > 0 && height > 0
                ? (style.BackgroundColor.HasValue ? 1 : 0) + PdfGradients.Count(style) + (style.BackgroundImage is null ? 0 : 1) + (style.Effects.Shadows?.Length ?? 0) + (int)style.ControlMark
                  + BorderBands.CountRoundedCommands(width, height, style, isFirstFragment, isLastFragment, omitLeftEdge, omitRightEdge)
                : 0;
        // Each box-shadow layer is one filled path (see PdfPaintSerializer.Shadows).
        var outline = BorderBands.OutlineCommandCount(style, width, height, isFirstFragment, isLastFragment)
            + (width > 0 && height > 0 ? (style.Effects.Shadows?.Length ?? 0) + PdfGradients.Count(style) + (style.BackgroundImage is null ? 0 : 1) + (int)style.ControlMark : 0);
        // A box with a double, groove, ridge, inset, outset, dashed or dotted side, or sides of different colours,
        // paints every side as a mitred polygon.
        if (BorderBands.Applies(style))
            return outline + (width > 0 && height > 0 && style.BackgroundColor.HasValue ? 1 : 0)
                + BorderBands.CountCommands(width, height, style, isFirstFragment, isLastFragment, omitLeftEdge, omitRightEdge);
        var top = isFirstFragment ? Math.Min(Math.Max(0, height), style.BorderTop.EffectiveWidth) : 0;
        var bottom = isLastFragment ? Math.Min(Math.Max(0, height), style.BorderBottom.EffectiveWidth) : 0;
        var middleHeight = Math.Max(0, height - top - bottom);
        return outline + (width > 0 && height > 0 && style.BackgroundColor.HasValue ? 1 : 0)
            + (width > 0 && top > 0 && !style.BorderTop.Transparent ? 1 : 0)
            + (width > 0 && bottom > 0 && !style.BorderBottom.Transparent ? 1 : 0)
            + (middleHeight > 0 && !omitLeftEdge && style.BorderLeft.EffectiveWidth > 0 && !style.BorderLeft.Transparent ? 1 : 0)
            + (middleHeight > 0 && !omitRightEdge && style.BorderRight.EffectiveWidth > 0 && !style.BorderRight.Transparent ? 1 : 0);
    }
}

// M5 retains the box tree; M6 computes geometry; M7 paints single-page
// borders/backgrounds; M8 slices continued decorations across page fragments.
// A length in points, or (IsPercent) a percentage of the containing block plus Fixed points, which only
// a calc() sum of a percentage and a length produces.
internal readonly record struct CssLength
{
    // Null for a plain length. It stands for IsPercent as well, so a length stays three words.
    private readonly CssPercentage? percentage;

    internal CssLength(double Value, bool IsPercent = false, double Fixed = 0)
    {
        this.Value = Value;
        this.Fixed = Fixed;
        percentage = IsPercent ? CssPercentage.Unbounded : null;
    }

    /// <summary>A percentage kept between two bounds: what min(), max() and clamp() leave to layout.</summary>
    internal CssLength(CssLength value, CssLength? low, CssLength? high)
    {
        Value = value.Value;
        Fixed = value.Fixed;
        percentage = new(low, high);
    }

    public double Value { get; init; }
    public double Fixed { get; init; }
    public bool IsPercent => percentage is not null;

    internal double Resolve(double containingWidth)
    {
        if (percentage is null) return Value;
        var length = containingWidth * Value / 100 + Fixed;
        if (percentage.High is { } high) length = Math.Min(length, high.Resolve(containingWidth));
        if (percentage.Low is { } low) length = Math.Max(length, low.Resolve(containingWidth));
        return length;
    }

    /// <summary>Whether the length is more than one percentage: with a fixed length (see calc()) or bounds.</summary>
    internal bool IsMixed => IsPercent && (Fixed != 0 || IsBounded);

    internal bool IsBounded => percentage is { } bounds && bounds != CssPercentage.Unbounded;
}

internal sealed record CssPercentage(CssLength? Low, CssLength? High)
{
    internal static readonly CssPercentage Unbounded = new(null, null);
}

// Specified values are retained until the containing block's content width is known.
// All properties in BoxStyle are non-inherited by default.
// The pattern affects PDF strokes, while the existing Solid bit continues to
// distinguish painted borders from CSS none without changing legacy boxes.
internal enum BackgroundClip { BorderBox, PaddingBox, ContentBox }
// Double, Groove, Ridge, Inset and Outset are painted as Chrome paints them: filled bands with
// mitred corners in the border colour or its two shades (BorderBands). The fieldset's user-agent
// 2px groove is a Groove too.
// The drop-down chevron of a select and the resize grip of a textarea; the value is its number of strokes.
internal enum ControlMark : byte { None, Chevron, Grip }
internal enum BorderPattern { Solid, Dashed, Dotted, Groove, Double, Ridge, Inset, Outset, Auto }
internal readonly record struct BorderEdge(double Width, bool Solid, Rgb? Color)
{
    internal BorderPattern Pattern { get; init; } = BorderPattern.Solid;
    // border-color: transparent keeps the edge's width in layout but paints
    // nothing; the background (painted to the border box) shows through.
    internal bool Transparent { get; init; }
    // border-style:hidden paints nothing like none, but in the collapsing border model it
    // suppresses every other border on the same edge.
    internal bool Hidden { get; init; }
    internal static BorderEdge Initial => new(2.25, false, null); // CSS medium=3px
    internal double EffectiveWidth => Solid ? Width : 0;
    // A style painted as filled bands with mitred corners (BorderBands), not a rectangle or a stroke.
    internal bool Banded => Pattern is BorderPattern.Double or BorderPattern.Groove or BorderPattern.Ridge
        or BorderPattern.Inset or BorderPattern.Outset;
}

// Computed box style. Treat every published instance as immutable: Initial, a parent's box and any
// box stored in the document model are shared. The setters exist only so CSS computing can apply
// all of one element's declarations to a single private copy (CssStylesheets.Compute), instead of
// allocating a full copy per declaration. Nothing else may assign these properties.
internal sealed record BoxStyle
{
    // The CSS initial box, shared by every element without box declarations and by every
    // CSS-wide initial/unset keyword. Never mutate it.
    internal static readonly BoxStyle Initial = new();

    public CssLength? Width { get; set; }
    public CssLength PaddingTop { get; set; }
    public CssLength PaddingRight { get; set; }
    public CssLength PaddingBottom { get; set; }
    public CssLength PaddingLeft { get; set; }

    // Report panel vertical margins are outside paint and have no general CSS
    // collapsing behaviour. Existing paragraph/heading vertical margins remain
    // in TextStyle, where their historical overlap rules are preserved.
    public CssLength MarginTop { get; set; }
    public CssLength MarginBottom { get; set; }
    // Outside the paragraph/heading border box; percentages use the containing width.
    public CssLength MarginLeft { get; set; }
    public CssLength MarginRight { get; set; }
    // Auto is distinguished from an explicit zero without changing legacy lengths.
    public bool MarginLeftAuto { get; set; }
    public bool MarginRightAuto { get; set; }
    // An svg with only a ratio fills its container: Width is still automatic and follows a height limit.
    public bool FillsWidth { get; set; }
    // Explicit width includes padding/borders when requested; defaults unchanged.
    public bool BorderBoxSizing { get; set; }
    // Only ordinary block display:none is modelled. The parser removes the
    // complete validated subtree before any PDF layout or paint commands.
    public bool DisplayNone { get; set; }
    // Only img and svg consume it: display:block lays them out as block boxes; the initial
    // inline (and inline-block, identical for a replaced element) puts them in line boxes.
    public bool DisplayBlock { get; set; }
    // Only td/th cells consume this property; rows needing fragmentation reject middle/bottom.
    public CellVerticalAlign VerticalAlign { get; set; } = CellVerticalAlign.Top;
    // vertical-align is top, middle or bottom on a report panel, where it counts once the panel is a display:table-cell.
    public bool VerticalAlignSet { get; set; }
    // vertical-align of an inline img or svg within its line box.
    public InlineVerticalAlign InlineAlign { get; set; }
    // Unlike painted box sides, list-style-type is inherited through li and
    // other containers. The ol/ul HTML defaults are applied in CSS computing.
    public ListMarkerKind MarkerKind { get; set; } = ListMarkerKind.Disc;
    // Inherited list marker placement. Outside retains all previous PDF geometry;
    // inside reserves inline advance on the first text line only.
    public bool MarkerInside { get; set; }
    // Opt-in width constraints. Percentages resolve against the containing
    // content width; the constrained measure follows box-sizing.
    public CssLength? MinWidth { get; set; }
    public CssLength? MaxWidth { get; set; }
    // Nonnegative minimum content-box height, or border-box with box-sizing. A percentage refers to the
    // containing block's definite height and computes to zero without one (BlockLayout).
    public CssLength? MinHeight { get; set; }
    // Maximum height of block boxes and images; a percentage of an indefinite height is none.
    public CssLength? MaxHeight { get; set; }
    // Fixed block height; a percentage of an indefinite containing block height is auto.
    public CssLength? Height { get; set; }
    // aspect-ratio width / height ratio; both zero is auto. It is not inherited.
    // A will-change on the element names a property that makes its box the containing block of the positioned
    // boxes inside it. It is not inherited.
    public bool ContainsHint { get; set; }
    public double AspectRatioWidth { get; set; }
    public double AspectRatioHeight { get; set; }
    // CSS page: the named page this block starts and ends; null is auto.
    public string? PageName { get; set; }
    // Explicit before/after page boundaries for ordinary report panels.
    // These never inherit unless the winning CSS keyword is inherit.
    public bool BreakBefore { get; set; }
    public bool BreakAfter { get; set; }
    // overflow-x and overflow-y as declared; see ClipsX and ClipsY for what they compute to.
    public OverflowKind OverflowX { get; set; }
    public OverflowKind OverflowY { get; set; }
    // text-overflow:ellipsis (the initial clip ends a line of overflowing text at the box edge).
    public bool TextOverflowEllipsis { get; set; }
    // A visible axis computes to auto beside a scrolling or hidden one, and a clip axis to hidden, so only
    // clip beside visible leaves the other axis alone (CSS Overflow 3, section 3).
    public bool ClipsX => OverflowX != OverflowKind.Visible || OverflowY is OverflowKind.Hidden or OverflowKind.Scroll or OverflowKind.Auto;
    // Hidden, scroll and auto (not clip) make a scroll container: it starts a block formatting context, which keeps its
    // floats and its children's margins inside, and it has a zero automatic minimum size as a flex or grid item.
    public bool IsScrollContainer => OverflowX is OverflowKind.Hidden or OverflowKind.Scroll or OverflowKind.Auto
        || OverflowY is OverflowKind.Hidden or OverflowKind.Scroll or OverflowKind.Auto;
    // An axis that computes to auto draws a scrollbar when its content overflows, which is not supported.
    public bool AutoX => OverflowX == OverflowKind.Auto || OverflowX == OverflowKind.Visible && OverflowY is OverflowKind.Hidden or OverflowKind.Auto;
    public bool AutoY => OverflowY == OverflowKind.Auto || OverflowY == OverflowKind.Visible && OverflowX is OverflowKind.Hidden or OverflowKind.Auto;
    public bool Radius => HasRoundedCorners;
    public bool ClipsY => OverflowY != OverflowKind.Visible || OverflowX is OverflowKind.Hidden or OverflowKind.Scroll or OverflowKind.Auto;
    // A bounded, top-level flat report card can be preflighted and moved
    // intact rather than letting its paragraphs split between PDF pages.
    public bool AvoidBreakInside { get; set; }
    public Rgb? BackgroundColor { get; set; } // null: transparent
    // clip-path basic shape resolved against this box's border-box geometry; null: no clipping.
    public ClipPathSpec? ClipPath { get; set; }
    // The box edge the background colour is painted to (background-clip); not inherited.
    // The rarely set properties share one lazily created reference, so a box that sets none of them costs
    // eight bytes: background-clip, object-fit and object-position, table-layout and the counter lists.
    private sealed record Rare(BackgroundClip Clip, ObjectPlacement Placement, bool FixedTable, CounterOps Counters,
        PaintEffects Effects, BoxOffsets Offsets, bool RowGroupFooter = false, string? Quotes = null, string? MarkerString = null,
        SizeKeywords Sizing = default, OverflowClipMargin ClipMargin = default, bool AvoidBefore = false, bool AvoidAfter = false,
        bool ColumnBreak = false, LinearGradient? Gradient = null, BackgroundImage? Image = null, ControlMark Mark = ControlMark.None, bool QuirkyTop = false,
        bool QuirkContainer = false, BoxFloat Float = BoxFloat.None, BoxClear Clear = BoxClear.None, FloatRole Floats = FloatRole.None, int[]? FloatRunStarts = null)
    {
        internal static readonly Rare Default = new(BackgroundClip.BorderBox, ObjectPlacement.Initial, false, CounterOps.None,
            PaintEffects.None, BoxOffsets.Initial);
    }
    // quotes (inherited): null for auto, the empty string for none, else the open and close strings of
    // each nesting level joined by NUL (see QuoteMarks).
    // Assigned only on a change, so resetting an unset value keeps the box equal to one that never had it.
    public string? Quotes { get => (rare ?? Rare.Default).Quotes; set { if (value != Quotes) rare = (rare ?? Rare.Default) with { Quotes = value }; } }
    // The text of a string list-style-type (MarkerKind String); inherited with the marker kind.
    public string? MarkerString { get => (rare ?? Rare.Default).MarkerString; set { if (value != MarkerString) rare = (rare ?? Rare.Default) with { MarkerString = value }; } }
    // min-content, max-content, fit-content or stretch on width, min-width and max-width; not inherited.
    public SizeKeywords SizeKeywords { get => (rare ?? Rare.Default).Sizing; set => rare = (rare ?? Rare.Default) with { Sizing = value }; }
    // overflow-clip-margin; consumed only where an axis computes to clip; not inherited.
    public OverflowClipMargin OverflowClipMargin { get => (rare ?? Rare.Default).ClipMargin; set => rare = (rare ?? Rare.Default) with { ClipMargin = value }; }
    // break-before:avoid and break-after:avoid (with avoid-page, which is the same on paged media); not inherited.
    // A forced break-before/break-after:page is BreakBefore/BreakAfter.
    public bool AvoidBreakBefore { get => (rare ?? Rare.Default).AvoidBefore; set => rare = (rare ?? Rare.Default) with { AvoidBefore = value }; }
    public bool AvoidBreakAfter { get => (rare ?? Rare.Default).AvoidAfter; set => rare = (rare ?? Rare.Default) with { AvoidAfter = value }; }
    // Column breaks (column, avoid-column) or break-inside:avoid-page: no-ops in normal flow, rejected inside multi-column.
    internal bool HasColumnBreak { get => (rare ?? Rare.Default).ColumnBreak; set { if (value != HasColumnBreak) rare = (rare ?? Rare.Default) with { ColumnBreak = value }; } }
    // Chrome's quirks mode: the top margin is the user-agent default of a paragraph, heading, list or quote,
    // which is dropped at the start of the body or of a table cell.
    internal bool QuirkyMarginTop { get => (rare ?? Rare.Default).QuirkyTop; set { if (value != QuirkyMarginTop) rare = (rare ?? Rare.Default) with { QuirkyTop = value }; } }
    // Chrome's quirks mode: the body, where default margins are dropped at the start.
    internal bool QuirkContainer { get => (rare ?? Rare.Default).QuirkContainer; set { if (value != QuirkContainer) rare = (rare ?? Rare.Default) with { QuirkContainer = value }; } }
    // opacity, transform, transform-origin and box-shadow; not inherited.
    public PaintEffects Effects { get => (rare ?? Rare.Default).Effects; set => rare = (rare ?? Rare.Default) with { Effects = value }; }
    // The background-image: a linear gradient over the background colour, or null; not inherited.
    public LinearGradient? Gradient { get => (rare ?? Rare.Default).Gradient; set { if (value != Gradient) rare = (rare ?? Rare.Default) with { Gradient = value }; } }
    // The background-image of a url(), placed and repeated over the background colour, or null; not inherited.
    public BackgroundImage? BackgroundImage { get => (rare ?? Rare.Default).Image; set { if (value != BackgroundImage) rare = (rare ?? Rare.Default) with { Image = value }; } }
    internal bool HasBackgroundImage => rare is { } own && (own.Gradient is not null || own.Image is not null);
    // What Chrome draws on a styled select or textarea besides its CSS boxes (StyledControls); no property sets it.
    public ControlMark ControlMark { get => (rare ?? Rare.Default).Mark; set { if (value != ControlMark) rare = (rare ?? Rare.Default) with { Mark = value }; } }
    private Rare? rare;
    public BackgroundClip BackgroundClip { get => (rare ?? Rare.Default).Clip; set => rare = (rare ?? Rare.Default) with { Clip = value }; }
    // object-fit and object-position of an img; not inherited.
    public ObjectPlacement ObjectPlacement { get => (rare ?? Rare.Default).Placement; set => rare = (rare ?? Rare.Default) with { Placement = value }; }
    // float and clear; neither is inherited. A float is laid out in a row of floats (FloatRole.Row).
    public BoxFloat Float { get => (rare ?? Rare.Default).Float; set { if (value != Float) rare = (rare ?? Rare.Default) with { Float = value }; } }
    public BoxClear Clear { get => (rare ?? Rare.Default).Clear; set { if (value != Clear) rare = (rare ?? Rare.Default) with { Clear = value }; } }
    // What the reader made of this box for float layout: the anonymous row that holds a run of
    // floats, or the empty table box of a clearfix, which only keeps margins apart.
    // On a row of floats gathered from several boxes without height (HtmlDocumentReader.FloatShell): the index
    // of the first float of each box after the first. Sized from its content the row is as wide as the widest
    // of those boxes, not as all the floats side by side.
    public int[]? FloatRunStarts { get => rare?.FloatRunStarts; set => rare = (rare ?? Rare.Default) with { FloatRunStarts = value }; }
    public FloatRole Floats { get => (rare ?? Rare.Default).Floats; set { if (value != Floats) rare = (rare ?? Rare.Default) with { Floats = value }; } }
    // table-layout:fixed on a table: columns come from the table width, the col widths and the first row.
    public bool FixedTableLayout { get => (rare ?? Rare.Default).FixedTable; set => rare = (rare ?? Rare.Default) with { FixedTable = value }; }
    // display:table-row-group on a tfoot: its rows are laid out once instead of repeating per page fragment.
    public bool RowGroupFooter { get => (rare ?? Rare.Default).RowGroupFooter; set => rare = (rare ?? Rare.Default) with { RowGroupFooter = value }; }
    // counter-reset, counter-increment and counter-set; not inherited.
    public CounterOps Counters { get => (rare ?? Rare.Default).Counters; set => rare = (rare ?? Rare.Default) with { Counters = value }; }
    // position, the box offsets (top, right, bottom, left; null is auto) and z-index (null is auto);
    // none is inherited. position:sticky fails when parsed.
    internal BoxOffsets Offsets { get => (rare ?? Rare.Default).Offsets; set => rare = (rare ?? Rare.Default) with { Offsets = value }; }
    public bool RelativePosition { get => Offsets.Relative; set => Offsets = Offsets with { Relative = value }; }
    // position:absolute or fixed: the reader takes the box out of the flow (AbsoluteBox).
    public bool AbsolutePosition { get => Offsets.Absolute; set { if (value != Offsets.Absolute) Offsets = Offsets with { Absolute = value }; } }
    public bool FixedPosition { get => Offsets.Fixed; set { if (value != Offsets.Fixed) Offsets = Offsets with { Fixed = value }; } }
    public CssLength? InsetTop { get => Offsets.Top; set => Offsets = Offsets with { Top = value }; }
    public CssLength? InsetRight { get => Offsets.Right; set => Offsets = Offsets with { Right = value }; }
    public CssLength? InsetBottom { get => Offsets.Bottom; set => Offsets = Offsets with { Bottom = value }; }
    public CssLength? InsetLeft { get => Offsets.Left; set => Offsets = Offsets with { Left = value }; }
    public int? ZIndex { get => Offsets.ZIndex; set => Offsets = Offsets with { ZIndex = value }; }
    // Retain the currentColor token when background:inherit is authored on a
    // child: its actual ink resolves against the receiving element's colour.
    // The renderer still consumes only the final BackgroundColor RGB value.
    public bool BackgroundUsesCurrentColor { get; set; }
    // border-radius; null when the four corners are square. Not inherited.
    public BoxCorners? Corners { get; set; }
    public bool HasRoundedCorners => Corners is not null;
    // This non-inherited outline is painted outside the border box.
    public BorderEdge Outline { get; set; } = BorderEdge.Initial;
    public double OutlineOffset { get; set; }
    public BorderEdge BorderTop { get; set; } = BorderEdge.Initial;
    public BorderEdge BorderRight { get; set; } = BorderEdge.Initial;
    public BorderEdge BorderBottom { get; set; } = BorderEdge.Initial;
    public BorderEdge BorderLeft { get; set; } = BorderEdge.Initial;
    // Ordinary fill and border paint can anchor a box's leading layout across
    // page breaks. An outside outline is ink only: it must not consume padding
    // or change the page on which a panel's first text is placed.
    // display:flex and the flex container and item properties, one shared reference so a box
    // without any of them keeps the initial instance and costs no extra object.
    public FlexStyle Flex { get; set; } = FlexStyle.Initial;
    public bool IsFlexContainer => Flex.Display == BoxDisplay.Flex;
    public bool IsGridContainer => Flex.Display == BoxDisplay.Grid;
    // A flex or grid container: its children (inline ones and text runs too) are items.
    public bool HasItems => Flex.Display != BoxDisplay.Block;

    /// <summary>Whether an li with this box is a list item, with a marker and a place in the count.</summary>
    public bool IsListItem => !HasItems && !Flex.PlainItem;
    public bool HasLayoutPaint => BackgroundColor.HasValue || HasBackgroundImage || HasBorder;
    public bool HasBorder =>
        BorderTop.EffectiveWidth > 0 || BorderRight.EffectiveWidth > 0 ||
        BorderBottom.EffectiveWidth > 0 || BorderLeft.EffectiveWidth > 0;
    // A box shadow is ink like an outline: it never anchors layout.
    public bool HasPaint => HasLayoutPaint || Outline.EffectiveWidth > 0 || Effects.Shadows is not null || ControlMark != ControlMark.None;
}

// The computed position, box offsets and z-index of one box (see BoxStyle). Fixed is set together with Absolute.
internal sealed record BoxOffsets(bool Relative, CssLength? Top, CssLength? Right, CssLength? Bottom, CssLength? Left, int? ZIndex,
    bool Absolute = false, bool Fixed = false)
{
    internal static readonly BoxOffsets Initial = new(false, null, null, null, null, null);
}

internal enum BoxDisplay { Block, Flex, Grid }
// display:table, table-row and table-cell on a report panel (CssTable).
internal enum TablePart : byte { None, Table, Row, Cell }
internal enum BoxFloat : byte { None, Left, Right }
internal enum BoxClear : byte { None, Left, Right, Both }
// Row: the anonymous box around a run of floated siblings, laid out by FlexLayout as floats.
// Barrier: an empty box that is not collapsed through (the blank display:table box of a clearfix).
internal enum FloatRole : byte { None, Row, Barrier }
// Main-axis distribution of a flex line or of grid columns. Normal (also stretch) packs flex items
// at the main start and stretches auto grid tracks. Start and End are the writing-mode start and end
// (the left or top edge, whatever the flex direction), FlexStart and FlexEnd the main start and end
// of the flex direction, Left and Right the physical edges (start in a column container). safe and
// unsafe change nothing that is laid out: a line whose items overflow fails instead.
internal enum FlexJustify { Normal, Start, End, Center, SpaceBetween, SpaceAround, SpaceEvenly, FlexStart, FlexEnd, Left, Right }
// Cross-axis placement of a flex item; Stretch is also the computed normal. Start and End are the
// writing-mode top and bottom (left and right in a column container), FlexStart and FlexEnd the
// cross start and end of the line (swapped by wrap-reverse); Baseline is first baseline. The Safe
// values fall back to Start when the item overflows its line.
internal enum FlexAlign { Stretch, Start, End, Center, Baseline, FlexStart, FlexEnd, LastBaseline, SafeCenter, SafeEnd, SafeFlexStart, SafeFlexEnd }
// flex-direction.
internal enum FlexFlowDirection { Row, RowReverse, Column, ColumnReverse }
// flex-wrap.
internal enum FlexWrapMode { NoWrap, Wrap, WrapReverse }
// align-content in a flex container; normal behaves as stretch.
internal enum FlexLineAlign { Stretch, FlexStart, FlexEnd, Start, End, Center, SpaceBetween, SpaceAround, SpaceEvenly }

// Computed display, flex and grid properties. None is inherited. Treat every published instance as
// immutable, like BoxStyle: CSS computing assigns only its own private copy.
internal sealed record FlexStyle
{
    internal static readonly FlexStyle Initial = new();

    public BoxDisplay Display { get; set; }
    // display:inline-table on a table: the block table layout is used, but the parent's first-line
    // text-indent moves the inline-level table box (Chrome can overflow the page and print-shrink).
    public bool InlineTable { get; set; }
    public CssLength? InlineTableIndent { get; set; }
    public TextAlignment InlineTableAlign { get; set; }
    public FlexFlowDirection Direction { get; set; }
    /// <summary>The column the reader makes of a fieldset with a legend: its legend, then its body (FieldsetLegend).</summary>
    public bool LegendFirst { get; set; }
    public TablePart TablePart { get; set; }
    /// <summary>An li with an author display:block: a plain block without a marker, which does not count.</summary>
    public bool PlainItem { get; set; }
    public FlexWrapMode Wrap { get; set; }
    public FlexLineAlign AlignContent { get; set; }
    public FlexJustify JustifyContent { get; set; }
    // justify-content with the safe keyword: an overflowing line falls back to start.
    public bool JustifySafe { get; set; }
    public FlexAlign AlignItems { get; set; }
    // null is align-self:auto, which takes the container's align-items.
    public FlexAlign? AlignSelf { get; set; }
    public double Grow { get; set; }
    public double Shrink { get; set; } = 1;
    // null is flex-basis:auto; BasisContent is flex-basis:content.
    public CssLength? Basis { get; set; }
    public bool BasisContent { get; set; }
    // null is gap normal, which is zero in a flex container.
    public CssLength? ColumnGap { get; set; }
    public CssLength? RowGap { get; set; }
    public int Order { get; set; }
    // The explicit grid: grid-template-columns and -rows (null is none) and grid-template-areas.
    public GridTrackList? GridColumns { get; set; }
    public GridTrackList? GridRows { get; set; }
    public GridAreas? GridAreas { get; set; }
    // grid-auto-columns and -rows (null is auto) and grid-auto-flow.
    public GridTrackSize[]? GridAutoColumns { get; set; }
    public GridTrackSize[]? GridAutoRows { get; set; }
    public bool GridFlowColumn { get; set; }
    public bool GridFlowDense { get; set; }
    // A grid item's placement (grid-row-start/-end, grid-column-start/-end).
    public GridLine RowStart { get; set; }
    public GridLine RowEnd { get; set; }
    public GridLine ColumnStart { get; set; }
    public GridLine ColumnEnd { get; set; }
    // Multi-column layout: column-count and column-width (null is auto), column-rule, column-span
    // all and column-fill auto. The gap is ColumnGap (normal is 1em here).
    public int? ColumnCount { get; set; }
    public CssLength? ColumnWidth { get; set; }
    public BorderEdge ColumnRule { get; set; } = BorderEdge.Initial;
    public bool ColumnSpanAll { get; set; }
    public bool ColumnFillAuto { get; set; }
    // A multi-column container: a block container (not flex or grid) with a column count or width.
    public bool IsMultiColumn => Display == BoxDisplay.Block && (ColumnCount is not null || ColumnWidth is not null);
    public FlexAlign JustifyItems { get; set; }
    // null is justify-self:auto, which takes the grid container's justify-items.
    public FlexAlign? JustifySelf { get; set; }
}

internal abstract record BlockChild;

// The flex lines of a flex container, standing in for the container's children in block
// layout. Never part of the parsed tree.
internal sealed record FlexLine(BlockNode Container, double VerticalEdges) : BlockChild;

// The rows of a grid container, standing in for the container's children in block layout.
internal sealed record GridRows(BlockNode Container, double VerticalEdges) : BlockChild;

// The column content of a multi-column container, standing in for its children in block layout.
internal sealed record ColumnRows(BlockNode Container, double VerticalEdges) : BlockChild;

/// <summary>
/// A styled form control whose text does not decide where it sits on a line: InlineBaseline is that place below its
/// top margin edge, infinity its bottom margin edge. A type of its own keeps every other block node at 64 bytes.
/// </summary>
internal sealed record ControlNode(string Name, TextStyle Style, BoxStyle BoxStyle, int SourceOffset, double InlineBaseline)
    : BlockNode(Name, Style, BoxStyle, SourceOffset);

/// <summary>
/// A block that positioned boxes inside it refer to (position:relative, absolute or a transform), with the
/// absolutely positioned boxes placed in it. A type of its own keeps every other block node at 64 bytes.
/// </summary>
internal sealed record ContainingBlock(string Name, TextStyle Style, BoxStyle BoxStyle, int SourceOffset)
    : BlockNode(Name, Style, BoxStyle, SourceOffset)
{
    internal List<AbsoluteBox>? Absolutes { get; set; }

    /// <summary>The block's own place in Chrome's paint order, when Chrome paints it in a layer of its own and the
    /// document has absolutely positioned boxes to compare it with (AbsoluteBoxes.Layers).</summary>
    internal List<(StackPlace Stack, int Offset)>? Layers { get; set; }
}

internal record BlockNode(string Name, TextStyle Style, BoxStyle BoxStyle, int SourceOffset) : BlockChildList
{
    public string Name { get; internal set; } = Name;
    public TextStyle Style { get; internal set; } = Style;
    public BoxStyle BoxStyle { get; internal set; } = BoxStyle;

    /// <summary>Makes the block of a paragraph element a panel around the blocks it turned out to hold. The node stays
    /// the same object: positioned boxes and paint layers may refer to it already.</summary>
    internal void BecomePanel(TextStyle style, BoxStyle boxStyle) => (Name, Style, BoxStyle) = ("div", style, boxStyle);

    /// <summary>The node's children: the node is its own child list, so no separate list object.</summary>
    public BlockChildList Children => this;

    /// <summary>A box that ends with floats it does not contain: they reach below it (CSS 2 section 10.6.3).</summary>
    internal bool LeaksFloats { get; set; }

    /// <summary>On a row of floats: the boxes it ends show where they end, so the row takes no room in them and is
    /// placed once they are closed, from where it started (BlockLayout).</summary>
    internal bool FloatsBelow { get; set; }

    // The synthesized PrintMembers would print Children, which is this node, and recurse forever.
    protected override bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append("Name = ").Append(Name).Append(", SourceOffset = ").Append(SourceOffset)
            .Append(", Count = ").Append(Count);
        return true;
    }
    // Bounded HTML ordered-list sequence metadata. These are parsed values,
    // never generated child nodes; a tree may be laid out repeatedly.
    // Packed into one int, so a block node is 56 bytes instead of 64: the reader sets a start
    // only on an ol and a value only on an li, ordinals are within +-ListMarkerTypes.MaxOrdinal
    // (stored shifted by MaxOrdinal, below 2^21), and the reversed flag is one more bit.
    private int list;
    private const int OrdinalMask = (1 << 21) - 1, StartFlag = 1 << 21, ValueFlag = 1 << 22, ReversedFlag = 1 << 23,
        PositionedInlineFlag = 1 << 24;
    public int? ListStart { get => Ordinal(StartFlag); init => list = WithOrdinal(StartFlag, value); }
    public int? ListValue { get => Ordinal(ValueFlag); init => list = WithOrdinal(ValueFlag, value); }
    public bool ListReversed { get => (list & ReversedFlag) != 0; init => list = value ? list | ReversedFlag : list & ~ReversedFlag; }

    /// <summary>Whether a relatively positioned inline element lies in this block and in no block inside it. Layout
    /// moves such text without a box for it, but Chrome paints it above the items of a flex container.</summary>
    internal bool HoldsPositionedInline { get => (list & PositionedInlineFlag) != 0; set => list = value ? list | PositionedInlineFlag : list & ~PositionedInlineFlag; }

    private int? Ordinal(int flag) => (list & flag) != 0 ? (list & OrdinalMask) - ListMarkerTypes.MaxOrdinal : null;

    private int WithOrdinal(int flag, int? ordinal)
    {
        if (ordinal is null) return (list & flag) != 0 ? list & (ReversedFlag | PositionedInlineFlag) : list;
        if (ordinal is < -ListMarkerTypes.MaxOrdinal or > ListMarkerTypes.MaxOrdinal)
            throw new ArgumentOutOfRangeException(nameof(ordinal));
        if ((list & (StartFlag | ValueFlag) & ~flag) != 0)
            throw new InvalidOperationException("A block node holds either a list start or a list item value, not both.");
        return (list & (ReversedFlag | PositionedInlineFlag)) | flag | (ordinal.Value + ListMarkerTypes.MaxOrdinal);
    }
}


/// <summary>
/// The children of a block or of the document root. A lone child is kept in the list's own field
/// and only a second child allocates an array (4, then doubling, like List), so a paragraph element
/// (which holds just its own paragraph) allocates no array. One field for both shapes keeps the
/// list at 32 bytes instead of 40. A <see cref="BlockNode"/> derives from this list, so a block
/// owns its children's fields instead of pointing at a separate 32-byte list object (a block node
/// is 64 bytes instead of 56 + 32). Equality stays by reference: block trees are compared and
/// hashed by identity, never structurally.
/// </summary>
internal record BlockChildList : BlockChild, IReadOnlyList<BlockChild>
{
    // null (no children), the lone BlockChild, or a BlockChild[] once a second child arrived.
    private object? items;
    private int count;

    // Identity equality: the synthesized record members would compare and hash the children,
    // walking a whole subtree (and two distinct blocks could compare equal).
    public virtual bool Equals(BlockChildList? other) => ReferenceEquals(this, other);
    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);

    public int Count => count;

    /// <summary>1 for the lone-child field, otherwise the length of the children array.</summary>
    public int Capacity => items is BlockChild[] array ? array.Length : 1;

    public BlockChild this[int index]
        => (uint)index < (uint)count
            ? (items is BlockChild[] array ? array[index] : (BlockChild)items!)
            : throw new ArgumentOutOfRangeException(nameof(index));

    internal void Add(BlockChild child)
    {
        if (items is BlockChild[] array)
        {
            if (count == array.Length)
            {
                Array.Resize(ref array, checked(array.Length * 2));
                items = array;
            }
            array[count] = child;
        }
        else if (count == 0) items = child;
        else items = new BlockChild[4] { (BlockChild)items!, child, null!, null! };
        count++;
    }

    /// <summary>
    /// Moves <paramref name="source"/>'s tail from <paramref name="start"/> into this empty list:
    /// one child into the lone-child slot, more into one array of exactly their count.
    /// </summary>
    internal void TakeChildren(List<BlockChild> source, int start)
    {
        if (count != 0) throw new InvalidOperationException("Children are taken only into an empty list.");
        var taken = source.Count - start;
        if (taken == 1) items = source[start];
        else if (taken > 1)
        {
            var array = new BlockChild[taken];
            source.CopyTo(start, array, 0, taken);
            items = array;
        }
        count = taken;
        source.RemoveRange(start, taken);
    }

    internal void RemoveAt(int index)
    {
        if ((uint)index >= (uint)count) throw new ArgumentOutOfRangeException(nameof(index));
        if (items is BlockChild[] array)
        {
            // Shift the later children down over the removed one and clear the vacated slot.
            for (var i = index; i < count - 1; i++) array[i] = array[i + 1];
            array[count - 1] = null!;
        }
        else items = null;
        count--;
    }

    /// <summary>
    /// Whether every child matches, by index: LINQ's <c>All</c> takes a span path over a
    /// <c>List</c> but would box this list's enumerator, once per block laid out.
    /// </summary>
    internal bool All(Func<BlockChild, bool> predicate)
    {
        for (var i = 0; i < count; i++)
            if (!predicate(this[i])) return false;
        return true;
    }

    public Enumerator GetEnumerator() => new(this);
    IEnumerator<BlockChild> IEnumerable<BlockChild>.GetEnumerator() => GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    internal struct Enumerator(BlockChildList list) : IEnumerator<BlockChild>
    {
        private int index = -1;
        public readonly BlockChild Current => list[index];
        readonly object System.Collections.IEnumerator.Current => Current;
        public bool MoveNext() => ++index < list.count;
        public void Reset() => index = -1;
        public readonly void Dispose() { }
    }
}

// A line of text a form control prints inside its box: the resolved glyphs, their total advance
// and the position of the line's start and baseline from the control's border box top-left, in points.
internal sealed record ControlText(List<TextLines.Glyph> Glyphs, double Width, double X, double Baseline);

// A replaced element: a bound image, or an inline svg read into vector shapes (Vector); an SVG image has both.
internal sealed record ImageNode(PdfImage? Image, TextStyle Style, BoxStyle BoxStyle,
    int SourceOffset, string? Alt, SvgGraphic? Vector = null, ControlText[]? Texts = null, double? Baseline = null) : BlockChild
{
    // The intrinsic aspect ratio's terms: the pixel size, or the svg's viewBox size.
    internal double RatioWidth => Image?.Width ?? Vector!.RatioWidth;
    internal double RatioHeight => Image?.Height ?? Vector!.RatioHeight;
    // The natural width in points (one CSS px is 0.75pt); an svg's default is 300px.
    internal double NaturalWidth => Image is null or { Svg.Size: SvgFileSize.Ratio } ? 225 : Image.Width * 0.75;
    internal int CommandCount => Vector?.CommandCount ?? 1;
    // object-fit and object-position of an image; null for fill at zero offset, which stretches without translating or clipping.
    internal ObjectPlacement? Placement => Image is null || (BoxStyle.ObjectPlacement.Fit == ObjectFit.Fill
        && BoxStyle.ObjectPlacement.X.Offset == 0 && BoxStyle.ObjectPlacement.Y.Offset == 0) ? null : BoxStyle.ObjectPlacement;
}

internal sealed class DocumentRoot
{
    public BlockChildList Children { get; } = new();
    /// <summary>The element structure Tagged PDF output is built from; null when tagging is off.</summary>
    internal DocumentStructure? Structure { get; set; }
    public bool HasLists { get; set; }
    /// <summary>The ::marker of each list item that ::marker rules style, or null when no rule matched one.</summary>
    internal Dictionary<BlockNode, MarkerOverride>? MarkerStyles { get; set; }
    /// <summary>Whether a box has break-before:avoid or break-after:avoid, so layout watches its breaks.</summary>
    internal bool HasBreakAvoid { get; set; }
    /// <summary>The compiled <c>@page</c> rules, or null when the stylesheets have none.</summary>
    public CssPageRules? PageRules { get; set; }
    /// <summary>The first title element's text as a browser reports it (<c>document.title</c>), or null.</summary>
    public string? Title { get; set; }
    /// <summary>Whether the document prints on the dark colour scheme (a #121212 canvas unless the root paints its own).</summary>
    public bool Dark { get; set; }
    /// <summary>Whether a media query read the page area (width, height, aspect-ratio or orientation).</summary>
    public bool UsesPageAreaMedia { get; set; }
    /// <summary>The page area (width, height in points) the media queries were evaluated against when
    /// one read it; layout must print on a page that leaves the same area.</summary>
    internal (double Width, double Height)? MediaPageArea { get; set; }
    /// <summary>The absolutely positioned boxes of the document, or null when it has none.</summary>
    internal AbsoluteBoxes? Absolutes { get; set; }
    /// <summary>The targets of in-document links (href="#name"), or null when no link names one.</summary>
    internal LinkTargets? LinkTargets { get; set; }
    /// <summary>The html element's computed text style, which the page context inherits; null without an html element.</summary>
    public TextStyle? RootStyle { get; set; }
    /// <summary>The html element's computed box; its heights are the basis of body's percentage heights. Null without an html element.</summary>
    internal BoxStyle? RootBox { get; set; }
    /// <summary>The html element's background-color, which a browser prints over each whole sheet; null without one.</summary>
    public Rgb? CanvasColor { get; set; }
    // Source offset of an html element computed as display:flex, or -1. Layout accepts it only
    // where its single body item fills the page width, which makes it a block layout no-op.
    public int FlexRootOffset { get; set; } = -1;
    // The body of an html flex container whose specified width exceeds the page content width:
    // as a flex item (flex-shrink 1) it shrinks to that width, so layout ignores its width.
    public BlockNode? ShrunkBody { get; set; }
}
