using System.Buffers;
using System.Collections;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace FactsPDF;

/// <summary>What a placed line is for Tagged PDF: body content, a list marker or page furniture.</summary>
internal enum RunKind : byte { Content, Marker, Artifact }

internal static class TextLines
{
    // An inline img or svg is one atomic glyph: its Scalar is -(run index + 2) in its paragraph
    // (-1 stays "no glyph" for the break scans) and Width1000 holds its outer width in points;
    // letter- and word-spacing never apply to it.
    // An inline box's start or end (see InlineBox) is a glyph too: its Scalar is -(run index + 2)
    // like an atom's and Width1000 holds the width of its edges in points, but line breaking sees
    // through it (the break analysis runs over the text and atoms alone).
    internal enum GlyphKind : byte { Text, Atom, BoxStart, BoxEnd }
    // Shaping (ShapingChunker) fills GlyphId with the glyph drawn, Width1000 with its advance (zero for a
    // LigatureTail, a character joined into the ligature glyph before it) and Kern1000 with the kerning
    // Chrome adds after it (HarfBuzz puts a pair's adjustment on the first glyph's advance). ShapeBreak
    // marks a glyph inserted after shaping (a soft hyphen's hyphen, an ellipsis), shaped on its own. The
    // kerning is a float and the two marks share a byte with the bidi level, so a glyph stays 40 bytes.
    internal readonly record struct Glyph(int Scalar, TextStyle Style, PdfFont? Font, double Width1000, int SourceOffset = -1,
        GlyphKind Kind = GlyphKind.Text, ushort GlyphId = 0, float Kern1000 = 0, byte Shaping = 0)
    {
        internal const byte TailMark = 1, BreakMark = 2, LevelMask = 12, ScriptMark = 16;
        private const int LevelShift = 2;
        /// <summary>The bidi embedding level (Bidi.ResolveLevels): odd for right-to-left text.</summary>
        internal byte Level => (byte)((Shaping & LevelMask) >> LevelShift);
        internal Glyph AtLevel(byte level) => this with { Shaping = (byte)(Shaping & ~LevelMask | level << LevelShift) };
        internal bool LigatureTail => (Shaping & TailMark) != 0;
        internal bool ShapeBreak => (Shaping & BreakMark) != 0;
        /// <summary>The script changes here from or to a right-to-left one: the space before kerns with no letter after it.</summary>
        internal bool ScriptBreak => (Shaping & ScriptMark) != 0;
        internal bool IsAtom => Kind == GlyphKind.Atom;
        internal bool IsBoxEdge => Kind >= GlyphKind.BoxStart;
        internal bool IsFixedWidth => Kind != GlyphKind.Text;
        internal int AtomRun => -Scalar - 2;
        // PDF Tc adds fixed character spacing after each shown glyph, across
        // ASCII and embedded CID TrueType font runs. Layout must count the
        // identical advance before wrapping, centring or underlining.
        public double Width => IsFixedWidth ? Width1000 : Style.FontSize * (Width1000 + Kern1000) / 1000 + Style.LetterSpacing
            + (Scalar == 32 ? Style.WordSpacing : 0);
        /// <summary>The kerning after this glyph in points.</summary>
        internal double Kern => Style.FontSize * Kern1000 / 1000;
    }
    // An inline image placed on a line: its geometry and the height of its margin box's top above
    // the line's baseline, in the line's glyph order.
    // An inline-block's atom has no image node: Block holds its laid-out content and Geometry its margin box.
    internal readonly record struct InlineAtom(ImageNode? Node, ImageLayout.Geometry Geometry, double Top, string? LinkUri,
        InlineBlocks.Laid? Block = null)
    {
        internal int SourceOffset => Node?.SourceOffset ?? Block!.SourceOffset;
        internal InlineVerticalAlign Align => Node?.BoxStyle.InlineAlign ?? Block!.Align;
    }
    // Glyph and atom storage is borrowed until the next MoveNext. Each consumer copies
    // every placed text run before advancing; the iterator reuses its glyph storage.
    // One line's piece of an inline box: its baseline Shift above the line's baseline (negative lowers
    // it), the font box (Ascent and Descent in points) its background and borders surround, the edges
    // that lie above and below that box and whether it continues from an earlier line. The remaining
    // fields are the wrapper's working state while it places the line.
    internal struct InlineFragment
    {
        internal InlineBox Box;
        internal double Shift, Ascent, Descent, MarginLeft, MarginRight, PaddingTop, PaddingBottom;
        internal bool Continued;
        // The piece starts a box that a block split earlier in the paragraph flow (an InlineBoxRun
        // continuation): like a continued piece it has no left margin, border or padding.
        internal bool Continuation;
        // Set where right-to-left text is put in painting order: the right edge belongs to another line's piece,
        // and the box began on an earlier line.
        internal bool OmitRight, Carried;
        internal double Relative, SubAscent, SubDescent;
        internal int Parent, Root;
        internal bool Deferred;
    }
    internal readonly record struct Line(List<Glyph> Glyphs, double Width, double Height, double Ascent, double Descent,
        double FirstLineIndent = 0, TextAlignment? AlignmentOverride = null, List<InlineAtom>? Atoms = null,
        List<InlineFragment>? Fragments = null);

    // A mark reaches 1.3 times the font size above the baseline, in whole CSS pixels (measured in Chrome's
    // printed PDF for 12 to 32px text; within a pixel for Arial, Verdana and Georgia).
    private const double EmphasisReach = 1.3;

    /// <summary>How far the emphasis marks of a line rise above its line box, in points; not positive when they fit.</summary>
    internal static double EmphasisOverflow(in Line line)
    {
        var reach = 0d;
        foreach (var glyph in line.Glyphs)
            if (glyph.Kind == GlyphKind.Text && glyph.Scalar != 32 && glyph.Style.Emphasis?.Mark is not null)
                reach = Math.Max(reach, glyph.Style.FontSize);
        return reach == 0 ? 0
            : Math.Round(reach * PixelsPerPoint * EmphasisReach, MidpointRounding.AwayFromZero) / PixelsPerPoint - line.Ascent;
    }

    /// <summary>
    /// The used box of an inline img or svg in a line whose containing block is
    /// <paramref name="containingWidth"/> wide; NaN measures it for automatic table layout, where a
    /// percentage size has nothing to resolve against.
    /// </summary>
    internal static ImageLayout.Geometry AtomGeometry(ImageNode image, double containingWidth)
    {
        if (!double.IsNaN(containingWidth)) return ImageLayout.ResolveInline(image, containingWidth);
        // The max-content contribution; Measure takes the min-content one from ImageLayout.InlineIntrinsicWidths.
        var width = ImageLayout.InlineIntrinsicWidths(image).Max;
        return new(0, 0, width, 0, width, 0);
    }

    /// <summary>
    /// Appends a line's text runs and inline images. Images go to <paramref name="images"/> with
    /// their top measured downward from <paramref name="topOrigin"/> (the page height for page
    /// coordinates, 0 for a table's relative ones), as the baseline is measured upward from it.
    /// </summary>
    internal static void AppendLine(Line line, double x, double baseline, List<PlacedText> target,
        Action<int, int> charge, CancellationToken cancellation, int sourceOffset = -1,
        List<PlacedImage>? images = null, double topOrigin = 0, RunKind kind = RunKind.Content,
        List<PlacedDisc>? discs = null, LayoutPage? effectPage = null, Func<int>? nextPaintOrder = null,
        LinkTargets? targets = null, int pageIndex = 0)
    {
        // Tagged PDF: a run ends where the structural owner of its glyphs changes, so every run belongs to
        // one structure element. Without a structure runs coalesce by style and font alone.
        var structure = DocumentStructure.Active;
        line = VisualOrder(line, structure);
        var atom = 0;
        // The glyph the walk below is at.
        var start = 0;
        var nextFragment = 0;
        // The boxes open at this point, innermost last: the fragment, where its box began and where its
        // paint goes among the line's images (a box paints under everything inside it).
        var open = line.Fragments is null ? null : OpenFragments ??= [];
        open?.Clear();
        if (line.Fragments is { } continued)
            while (nextFragment < continued.Count && continued[nextFragment].Continued)
                open!.Add((nextFragment++, x, images?.Count ?? 0, 0, 0));
        var shift = open is { Count: > 0 } ? line.Fragments![open[^1].Fragment].Shift : 0;
        void Close(bool continues, double right)
        {
            var (index, left, imageIndex, firstGlyph, firstAtom) = open![^1];
            continues |= line.Fragments![index].OmitRight;
            open.RemoveAt(open.Count - 1);
            shift = open.Count > 0 ? line.Fragments![open[^1].Fragment].Shift : 0;
            var fragment = line.Fragments![index];
            var box = fragment.Box;
            if (box.Style.Visibility != TextVisibility.Visible) return;
            var omitLeft = fragment.Continued || fragment.Continuation;
            var boxLeft = omitLeft ? left : left + fragment.MarginLeft;
            var boxRight = continues ? right : right - fragment.MarginRight;
            var baselineY = baseline + fragment.Shift;
            var top = baselineY + fragment.Ascent + fragment.PaddingTop + box.Box.BorderTop.EffectiveWidth;
            var height = fragment.Ascent + fragment.Descent + fragment.PaddingTop + fragment.PaddingBottom
                + box.Box.BorderTop.EffectiveWidth + box.Box.BorderBottom.EffectiveWidth;
            var width = Math.Max(0, boxRight - boxLeft);
            var outlined = InlineBox.HasOutline(box.Box);
            Place(box.Box.Outline.EffectiveWidth > 0 ? box.Box with { Outline = BorderEdge.Initial } : box.Box, imageIndex);
            if (!outlined) return;
            // Chrome joins the outlines of a box's lines, and of the images in it, into one contour.
            if (omitLeft || continues || width <= 0 || box.Box.HasRoundedCorners
                || HoldsTallerAtom(topOrigin - top, height, firstGlyph, firstAtom))
                throw new FactsPdfException("FPDF1201",
                    "An outline on an inline element is supported around text on one line, without rounded corners or a taller image or inline-block inside.", box.SourceOffset);
            // Chrome draws the focus ring of an inline box one CSS pixel further out than that of a block.
            var ring = box.Box.Outline.Pattern == BorderPattern.Auto ? 0.75 : 0;
            Place(BoxStyle.Initial with { Outline = box.Box.Outline, OutlineOffset = box.Box.OutlineOffset }, int.MaxValue, ring);

            void Place(BoxStyle style, int at, double grow = 0)
            {
                var painted = new PaintedBox(0, 0, width + 2 * grow, height + 2 * grow, style, box.Style.Color, 0, SourceOffset: box.SourceOffset,
                    OmitLeftEdge: omitLeft, OmitRightEdge: continues);
                var commands = painted.CommandCount;
                if (commands == 0) return;
                charge(commands, box.SourceOffset);
                if (images is null)
                    throw new FactsPdfException("FPDF1201", "A background, border or outline on an inline element is not supported here (table captions and page headers and footers).", box.SourceOffset);
                images.Insert(Math.Min(at, images.Count),
                    new PlacedImage(null, boxLeft - grow, topOrigin - top - grow, painted.Width, painted.Height, SourceOffset: box.SourceOffset, Decoration: painted) { IsOutline = at == int.MaxValue });
            }
        }
        // Whether an image or inline-block in the box that closes here reaches above or below it: the atoms
        // since the glyph the box opened at, so a line costs its length times the nesting of its boxes.
        bool HoldsTallerAtom(double top, double height, int firstGlyph, int firstAtom)
        {
            if (firstAtom == atom) return false;
            for (var index = firstGlyph; index < start; index++)
            {
                if ((index & 1023) == 0) cancellation.ThrowIfCancellationRequested();
                if (!line.Glyphs[index].IsAtom) continue;
                var held = line.Atoms![firstAtom++];
                var heldTop = topOrigin - baseline - held.Top + (held.Block is null ? held.Geometry.Margin.Top : 0);
                var heldHeight = held.Block?.OuterHeight ?? held.Geometry.OuterHeight;
                if (heldTop < top - 0.01 || heldTop + heldHeight > top + height + 0.01) return true;
            }
            return false;
        }
        while (start < line.Glyphs.Count)
        {
            var first = line.Glyphs[start];
            if (first.Kind == GlyphKind.BoxStart)
            {
                if (line.Fragments is not null && nextFragment < line.Fragments.Count)
                {
                    // An inline element can be the target of an in-document link: jump to the top-left
                    // corner of its first border box, as for a block target.
                    var fragment = line.Fragments[nextFragment];
                    if (targets is not null && !fragment.Carried && targets.IsTarget(fragment.Box.SourceOffset))
                    {
                        var left = fragment.Continued || fragment.Continuation ? x : x + fragment.MarginLeft;
                        var top = baseline + fragment.Shift + fragment.Ascent + fragment.PaddingTop
                            + fragment.Box.Box.BorderTop.EffectiveWidth;
                        targets.Place(fragment.Box.SourceOffset, pageIndex, left, topOrigin - top);
                    }
                    open!.Add((nextFragment, x, images?.Count ?? 0, start, atom));
                    shift = fragment.Shift;
                    nextFragment++;
                }
                x += first.Width; start++;
                continue;
            }
            if (first.Kind == GlyphKind.BoxEnd)
            {
                if (open is { Count: > 0 }) Close(false, x + first.Width);
                x += first.Width; start++;
                continue;
            }
            if (!first.IsAtom && PaintsNothing(first.Style))
            {
                // visibility:hidden keeps the text's room and paints nothing, and so does font-size:0.
                var hidden = 0d;
                var stop = start;
                while (stop < line.Glyphs.Count && line.Glyphs[stop].Kind == GlyphKind.Text && PaintsNothing(line.Glyphs[stop].Style))
                    hidden += line.Glyphs[stop++].Width;
                x += hidden; start = stop;
                continue;
            }
            if (first.IsAtom && line.Atoms![atom].Block is { } block)
            {
                var placedBlock = line.Atoms[atom++];
                InlineBlocks.Place(block, x, baseline + placedBlock.Top, topOrigin, target, images, discs, charge, cancellation, effectPage, nextPaintOrder);
                x += first.Width;
                start++;
                continue;
            }
            if (first.IsAtom)
            {
                var placed = line.Atoms![atom++];
                var node = placed.Node!;
                if (node.Style.Visibility != TextVisibility.Visible) { x += first.Width; start++; continue; }
                if (images is null) throw new InvalidOperationException("A line with inline images needs an image target.");
                var geometry = placed.Geometry;
                var outerTop = topOrigin - baseline - placed.Top + geometry.Margin.Top;
                var outerLeft = x + geometry.Margin.Left;
                // The image's own padding, border and background travel with it and paint just
                // before it, above the block backgrounds (inline content is above them).
                var commands = PaintedBox.CountCommands(geometry.OuterWidth, geometry.OuterHeight, node.BoxStyle);
                charge(commands, node.SourceOffset);
                var decoration = commands == 0 ? null : new PaintedBox(-geometry.Left, -geometry.Top,
                    geometry.OuterWidth, geometry.OuterHeight, node.BoxStyle, node.Style.Color, 0, SourceOffset: node.SourceOffset);
                var hasContent = geometry.Width > 0 && geometry.Height > 0;
                charge((hasContent ? node.CommandCount : 0) + (placed.LinkUri is null ? 0 : 1), node.SourceOffset);
                if (hasContent || decoration is not null)
                    images.Add(new PlacedImage(hasContent ? node.Image : null, outerLeft + geometry.Left, outerTop + geometry.Top,
                        geometry.Width, geometry.Height, hasContent ? node.Vector : null, placed.LinkUri, node.SourceOffset, decoration,
                        hasContent ? node.Placement : null)
                        .In(node.BoxStyle, geometry.Left, geometry.Top, geometry.OuterWidth, geometry.OuterHeight));
                // A form control's text lines (label, value, placeholder) are ordinary text runs on top of its vector box.
                if (node.Texts is { } controlTexts)
                    foreach (var controlText in controlTexts)
                        AppendLine(new Line(controlText.Glyphs, controlText.Width, 0, 0, 0), outerLeft + geometry.Left + controlText.X,
                            topOrigin - (outerTop + geometry.Top + controlText.Baseline), target, charge, cancellation, node.SourceOffset);
                x += first.Width;
                start++;
                continue;
            }
            // A word break opportunity has no ink and no advance: it only ended the line segment. A zero width
            // non-joiner ends a run too, so the run's text, shaped on its own when it is written, cannot form the
            // ligature it prevents.
            if (first.Scalar is WordBreakOpportunity or ZeroWidthNonJoiner) { start++; continue; }
            // Charge each real decoration path before retaining the run;
            // a combined underline/strike/overline uses up to three commands.
            charge(1 + TextDecorationCommands.Count(first.Style.Decoration)
                + (first.Style.LinkUri is null ? 0 : 1), sourceOffset); var width = 0d; var end = start; var utf16Length = 0;
            // A tab is a space glyph of its own whose advance reaches the next tab stop.
            if (first.Scalar == 9)
            {
                utf16Length = 1; width = first.Width; end = start + 1;
            }
            while (first.Scalar != 9 && end < line.Glyphs.Count && (end == start || SharesRun(first, line.Glyphs[end], structure)))
            {
                if ((end & 255) == 0) cancellation.ThrowIfCancellationRequested();
                var glyph = line.Glyphs[end++];
                if (!IsInvisible(glyph.Scalar)) utf16Length = checked(utf16Length + (glyph.Scalar <= 65535 ? 1 : 2));
                width += glyph.Width;
            }
            var text = first.Scalar == 9 ? " " : string.Create(utf16Length,
                (Glyphs: line.Glyphs, Start: start, End: end, Cancellation: cancellation),
                static (destination, state) =>
                {
                    var offset = 0;
                    for (var i = state.Start; i < state.End; i++)
                    {
                        if ((i & 255) == 0) state.Cancellation.ThrowIfCancellationRequested();
                        if (!IsInvisible(state.Glyphs[i].Scalar)) offset += new Rune(state.Glyphs[i].Scalar).EncodeToUtf16(destination[offset..]);
                    }
                });
            // Only default-ignorable characters: nothing to paint, just their (zero) advance.
            if (text.Length == 0) { x += width; start = end; continue; }
            if (first.Scalar != 9 && first.Font?.Layout is not null) CheckShapedRun(line.Glyphs, start, end, text, first, sourceOffset);
            // A run shows its direction by its letters; one without any is written as it is painted, from the left.
            if ((first.Level & 1) != 0 && !Bidi.IsRightToLeft(text)) text = Bidi.Visual(text);
            // Page furniture is appended after layout, when no structure is active, and is an artifact all the same.
            var runBaseline = baseline + shift;
            var owner = kind == RunKind.Artifact ? RunOwner.Artifact : structure is null ? RunOwner.Unowned : kind switch
            {
                RunKind.Marker => RunOwner.Marker(first.SourceOffset),
                _ => first.SourceOffset,
            };
            // The built-in font does not snap, so its runs carry nothing.
            var fraction = first.Font is null ? 0 : LineSnapping.Fraction(line.Ascent - shift);
            if (first.Style.TextShadows is { Length: > 0 } textShadows)
            {
                // Shadows paint behind the glyphs at their offset; CSS y grows downward while PDF baselines grow upward.
                // The first shadow of the list lies on top, so the last one is painted first.
                for (var layer = textShadows.Length - 1; layer >= 0; layer--)
                {
                    var shadow = textShadows[layer];
                    var shadowStyle = first.Style with
                    {
                        Color = shadow.Color, TextFillColor = null, Decoration = TextDecoration.None,
                        DecorationColor = null, LinkUri = null, TextShadows = null, TextBackground = null
                    };
                    // The shadow follows its text to the whole pixel.
                    target.Add(new OwnedText(text, x + shadow.X, runBaseline - shadow.Y, shadowStyle, first.Font, width,
                        RunOwner.Unowned, LineSnapping.Fraction(line.Ascent - shift + shadow.Y)));
                }
            }
            target.Add(sourceOffset >= 0 && (first.Style.Decoration != TextDecoration.None || first.Style.LinkUri is not null)
                ? new LocatedText(text, x, runBaseline, first.Style, first.Font, width, sourceOffset, owner, fraction)
                : owner == RunOwner.Unowned && fraction == 0 ? new PlacedText(text, x, runBaseline, first.Style, first.Font, width)
                : new OwnedText(text, x, runBaseline, first.Style, first.Font, width, owner, fraction));
            x += width; start = end;
        }
        // Boxes still open end with the line and continue on the next one.
        while (open is { Count: > 0 }) Close(true, x);
    }

    private static bool PaintsNothing(TextStyle style) => style.Visibility != TextVisibility.Visible || style.FontSize == 0;

    // Whether a glyph continues the run `first` begins: one style, font, direction and structure element.
    private static bool SharesRun(in Glyph first, in Glyph glyph, DocumentStructure? structure) =>
        glyph.Kind == GlyphKind.Text && TextStyle.PaintsAlike(glyph.Style, first.Style)
        && ReferenceEquals(glyph.Font, first.Font) && glyph.Level == first.Level && !glyph.ScriptBreak && glyph.Scalar != 9
        && glyph.Scalar != WordBreakOpportunity && glyph.Scalar != ZeroWidthNonJoiner
        // A glyph inserted after shaping (a soft hyphen's hyphen, an ellipsis) starts a run of its own, so no
        // kerning or ligature forms across it; a font without layout tables needs no boundary (same bytes as
        // before shaping existed), and the run's own first glyph may start one.
        && (!glyph.ShapeBreak || first.Font?.Layout is null)
        && (structure is null || structure.HolderAt(glyph.SourceOffset) == structure.HolderAt(first.SourceOffset));

    /// <summary>
    /// The line with its runs in painting order (rule L2 of UAX #9): each stretch of right-to-left text and the
    /// numbers in it turns around run by run, and each inline box surrounds what it holds. The glyphs of a run stay
    /// in reading order, which is how its text is shaped; the PDF writer shows a right-to-left run from its last glyph.
    /// </summary>
    private static Line VisualOrder(in Line line, DocumentStructure? structure)
    {
        foreach (var glyph in line.Glyphs)
            if (!glyph.IsBoxEdge && glyph.Level != 0) return Reorder(line, structure);
        return line;
    }

    // Apart from VisualOrder, so that a line without right-to-left text allocates nothing.
    private static Line Reorder(Line line, DocumentStructure? structure)
    {
        var source = line.Glyphs;
        var glyphs = new List<Glyph>(source.Count);
        // The content a box holds, in glyphs without the edges, which cut the runs they lie between.
        var spans = line.Fragments is { Count: > 0 } fragments ? new BoxSpan[fragments.Count] : [];
        HashSet<int>? cuts = null;
        if (spans.Length == 0) glyphs.AddRange(source);
        else ReadSpans(line, glyphs, spans, cuts = []);
        // L1: white space that ends the line keeps the paragraph's direction.
        for (var i = glyphs.Count - 1; i >= 0; i--)
        {
            if (glyphs[i].Kind != GlyphKind.Text || glyphs[i].Scalar != 32 && !IsInvisible(glyphs[i].Scalar)) break;
            glyphs[i] = glyphs[i].AtLevel(0);
        }
        var runs = new List<(int Start, int End, byte Level)>();
        for (var i = 0; i < glyphs.Count;)
        {
            var start = i++;
            var first = glyphs[start];
            if (first.Level == 0)
                while (i < glyphs.Count && glyphs[i].Level == 0 && cuts?.Contains(i) != true) i++;
            else if (first.Kind == GlyphKind.Text && first.Scalar is not (WordBreakOpportunity or ZeroWidthNonJoiner))
                while (i < glyphs.Count && cuts?.Contains(i) != true && SharesRun(first, glyphs[i], structure)) i++;
            runs.Add((start, i, first.Level));
        }
        // The runs from the left, as their places in reading order.
        var visual = new List<int>(runs.Count);
        for (var r = 0; r < runs.Count; r++) visual.Add(r);
        for (var a = 0; a < runs.Count; a++)
        {
            if (runs[a].Level == 0) continue;
            var b = a;
            while (b < runs.Count && runs[b].Level > 0) b++;
            visual.Reverse(a, b - a);
            // Numbers read left to right, so their runs turn around twice.
            for (var c = a; c < b; c++)
            {
                if (runs[visual[c]].Level != 2) continue;
                var d = c;
                while (d < b && runs[visual[d]].Level == 2) d++;
                visual.Reverse(c, d - c);
                c = d;
            }
            a = b;
        }
        var ordered = new List<Glyph>(source.Count + spans.Length);
        void Emit(int at)
        {
            var (start, end, level) = runs[visual[at]];
            for (var g = start; g < end; g++)
                // Turned around, two runs that alike glyphs would join stay two.
                ordered.Add(g == start && level > 0 && at > 0 && runs[visual[at - 1]].Level == level && !glyphs[g].IsAtom
                    ? glyphs[g] with { Shaping = (byte)(glyphs[g].Shaping | Glyph.ScriptMark) } : glyphs[g]);
        }
        if (spans.Length == 0)
        {
            for (var r = 0; r < runs.Count; r++) Emit(r);
            return line with { Glyphs = ordered, Atoms = VisualAtoms(line.Atoms, glyphs, ordered) };
        }
        var placed = PlaceSpans(line.Fragments!, spans, runs, visual, ordered, Emit);
        return line with { Glyphs = ordered, Atoms = VisualAtoms(line.Atoms, glyphs, ordered), Fragments = placed };
    }

    // What an inline box holds on one line: glyphs [Start, End) in reading order, then the places [Left, Right) of
    // its runs from the left. Opens and Closes: the box's own start or end lies on this line, taking the given room.
    private struct BoxSpan
    {
        internal int Fragment, Parent, Start, End, Left, Right;
        internal bool Opens, Closes;
        internal double StartWidth, EndWidth;
    }

    // Splits a line into its glyphs without the box edges, what each box holds and where edges cut the text.
    private static void ReadSpans(in Line line, List<Glyph> glyphs, BoxSpan[] spans, HashSet<int> cuts)
    {
        var fragments = line.Fragments!;
        var open = new Stack<int>();
        var next = 0;
        void Open(bool opens, double width)
        {
            spans[next] = new() { Fragment = next, Parent = open.Count > 0 ? open.Peek() : -1, Start = glyphs.Count, Opens = opens, StartWidth = width };
            open.Push(next++);
        }
        while (next < fragments.Count && fragments[next].Continued) Open(false, 0);
        foreach (var glyph in line.Glyphs)
        {
            if (!glyph.IsBoxEdge) { glyphs.Add(glyph); continue; }
            cuts.Add(glyphs.Count);
            if (glyph.Kind == GlyphKind.BoxStart) Open(!fragments[next].Continuation, glyph.Width);
            else if (open.TryPop(out var closed))
                spans[closed] = spans[closed] with { End = glyphs.Count, Closes = true, EndWidth = glyph.Width };
        }
        while (open.TryPop(out var rest)) spans[rest].End = glyphs.Count;
    }

    // Puts the runs and the box edges in painting order and returns the boxes in the order they open from the left.
    private static List<InlineFragment> PlaceSpans(List<InlineFragment> fragments, BoxSpan[] spans,
        List<(int Start, int End, byte Level)> runs, List<int> visual, List<Glyph> ordered, Action<int> emit)
    {
        var places = new int[runs.Count];
        for (var at = 0; at < visual.Count; at++) places[visual[at]] = at;
        // The first run at or after a glyph: every edge lies between two runs.
        int RunAt(int glyph)
        {
            int low = 0, high = runs.Count;
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (runs[middle].Start < glyph) low = middle + 1; else high = middle;
            }
            return low;
        }
        for (var s = 0; s < spans.Length; s++)
        {
            ref var span = ref spans[s];
            var box = fragments[span.Fragment].Box;
            int first = RunAt(span.Start), end = RunAt(span.End);
            if (first == end)
            {
                // An empty box stands between the runs before and after it.
                var before = first > 0 ? places[first - 1] : box.Style.RightToLeft ? runs.Count : -1;
                var after = first < runs.Count ? places[first] : box.Style.RightToLeft ? -1 : runs.Count;
                if (Math.Abs(before - after) != 1) throw Split(box);
                span.Left = span.Right = Math.Max(before, after);
                continue;
            }
            int left = int.MaxValue, right = -1;
            for (var r = first; r < end; r++) { left = Math.Min(left, places[r]); right = Math.Max(right, places[r]); }
            if (right - left + 1 != end - first) throw Split(box);
            span.Left = left; span.Right = right + 1;
        }
        // Boxes that stand in one box follow each other from the left; empty ones at one place keep their reading order.
        Array.Sort(spans, (a, b) =>
        {
            if (a.Parent != b.Parent) return a.Parent.CompareTo(b.Parent);
            if (a.Left != b.Left) return a.Left.CompareTo(b.Left);
            if (a.Right != b.Right) return a.Right.CompareTo(b.Right);
            return fragments[a.Fragment].Box.Style.RightToLeft ? b.Fragment.CompareTo(a.Fragment) : a.Fragment.CompareTo(b.Fragment);
        });
        var children = new int[spans.Length + 1];
        for (var s = spans.Length - 1; s >= 0; s--) children[spans[s].Parent + 1] = s + 1;
        var placed = new List<InlineFragment>(spans.Length);
        void Fill(int parent, int left, int right)
        {
            var at = left;
            for (var s = children[parent + 1] - 1; s >= 0 && s < spans.Length && spans[s].Parent == parent; s++)
            {
                var span = spans[s];
                while (at < span.Left) emit(at++);
                var fragment = fragments[span.Fragment];
                var rightToLeft = fragment.Box.Style.RightToLeft;
                fragment.Carried = !span.Opens;
                fragment.Continued = false;
                fragment.Continuation = rightToLeft ? !span.Closes : !span.Opens;
                fragment.OmitRight = rightToLeft ? !span.Opens : !span.Closes;
                placed.Add(fragment);
                ordered.Add(new Glyph(-2, fragment.Box.Style, null, rightToLeft ? span.EndWidth : span.StartWidth, fragment.Box.SourceOffset, GlyphKind.BoxStart));
                Fill(span.Fragment, span.Left, span.Right);
                at = span.Right;
                ordered.Add(new Glyph(-2, fragment.Box.Style, null, rightToLeft ? span.StartWidth : span.EndWidth, fragment.Box.SourceOffset, GlyphKind.BoxEnd));
            }
            while (at < right) emit(at++);
        }
        Fill(-1, 0, runs.Count);
        return placed;

        static FactsPdfException Split(InlineBox box) => new("FPDF1305",
            "An inline element with a background, border, padding or margin whose text the writing direction takes apart is not supported.", box.SourceOffset);
    }

    // The line's inline images in painting order: the painter takes the next one at each image's glyph. Glyphs
    // have no identity, so the order is replayed on their source positions, which are the images' own.
    private static List<InlineAtom>? VisualAtoms(List<InlineAtom>? atoms, List<Glyph> glyphs, List<Glyph> ordered)
    {
        if (atoms is not { Count: > 1 }) return atoms;
        var places = new Dictionary<int, Queue<InlineAtom>>(atoms.Count);
        var next = 0;
        foreach (var glyph in glyphs)
        {
            if (!glyph.IsAtom) continue;
            if (!places.TryGetValue(glyph.SourceOffset, out var queue)) places[glyph.SourceOffset] = queue = new();
            queue.Enqueue(atoms[next++]);
        }
        var visual = new List<InlineAtom>(atoms.Count);
        foreach (var glyph in ordered) if (glyph.IsAtom) visual.Add(places[glyph.SourceOffset].Dequeue());
        return visual;
    }

    [ThreadStatic] private static List<(int Fragment, double Left, int ImageIndex, int FirstGlyph, int FirstAtom)>? OpenFragments;

    internal const int ZeroWidthNonJoiner = 0x200C;

    /// <summary>
    /// Where a line starts, from the left edge of its paragraph's content box: its text-indent and alignment. The
    /// indent of a right-to-left paragraph lies on the right, where a line wider than its block also starts,
    /// whatever its alignment: it overflows to the left, so the result is negative (measured in Chrome 158).
    /// </summary>
    internal static double LineStart(in Line line, Paragraph paragraph, double contentWidth)
    {
        var room = contentWidth - line.FirstLineIndent - line.Width;
        var alignment = line.AlignmentOverride ?? paragraph.Style.Alignment;
        if (!paragraph.Style.RightToLeft)
            return line.FirstLineIndent + alignment switch
            {
                TextAlignment.Center => Math.Max(0, room) / 2,
                TextAlignment.Right => Math.Max(0, room),
                _ => 0
            };
        if (room < -0.01) return room;
        return alignment switch { TextAlignment.Left => 0, TextAlignment.Center => Math.Max(0, room) / 2, _ => Math.Max(0, room) };
    }

    // The PDF writer shapes each run's text on its own (TextShaping.ShapeRun), so the run must shape alone exactly as
    // it did in the paragraph: the same glyphs, ligatures and kerning between its glyphs (the last glyph's kerning
    // reaches the next run, whose position already holds it). They differ only where Chrome shapes across an
    // element boundary that paints differently, most often a ligature such as "fi" whose letters have different
    // colours or links: Chrome draws the joined glyph in the first element's style, which a run cannot express.
    private static void CheckShapedRun(List<Glyph> glyphs, int start, int end, string text, Glyph first, int sourceOffset)
    {
        // A right-to-left run without letters is written in painting order (Bidi.Visual), so it is compared from its end.
        var rightToLeft = (first.Level & 1) != 0;
        var reversed = rightToLeft && !Bidi.IsRightToLeft(text);
        var alone = TextShaping.ShapeRun(first.Font!, first.Style, reversed ? Bidi.Visual(text) : text);
        if (reversed) alone.Reverse();
        var k = 0;
        var previous = -1;
        var matches = true;
        for (var i = start; i < end && matches; i++)
        {
            var glyph = glyphs[i];
            if (IsInvisible(glyph.Scalar)) continue;
            if (k >= alone.Count) { matches = false; break; }
            var shaped = alone[k];
            matches = (glyph.GlyphId == 0 || glyph.GlyphId == shaped.GlyphId) && glyph.LigatureTail == shaped.LigatureTail
                && (previous < 0 || glyphs[previous].Kern1000 == alone[k - 1].Kern1000);
            previous = i; k++;
        }
        // A ligature that the next run's first letter joins ends this run with a glyph the run cannot show alone.
        for (var i = end; matches && i < glyphs.Count; i++)
        {
            if (glyphs[i].Kind == GlyphKind.Text && IsInvisible(glyphs[i].Scalar)) continue;
            if (glyphs[i].IsBoxEdge && glyphs[i].Width1000 == 0) continue;
            matches = !(glyphs[i].Kind == GlyphKind.Text && glyphs[i].LigatureTail);
            break;
        }
        // The kerning after a right-to-left run's last glyph lies inside the run, not after it, and painting order
        // pairs each glyph with its other neighbour, so neither may kern.
        if (rightToLeft)
        {
            matches &= previous < 0 || glyphs[previous].Kern1000 == 0;
            if (reversed) foreach (var glyph in alone) matches &= glyph.Kern1000 == 0;
        }
        if (matches) return;
        throw new FactsPdfException("FPDF1305",
            $"Chrome shapes \"{text}\" together with the text next to it across an element boundary that paints differently (a ligature such as \"fi\" whose letters have different styles or links, or kerning that differs alone); FactsPDF cannot draw that glyph in two styles. Put U+200C ZERO WIDTH NON-JOINER (&zwnj;) between the letters, or give both sides the same style.",
            first.SourceOffset >= 0 ? first.SourceOffset : sourceOffset);
    }

    /// <summary>
    /// Ends a line that overflows its box (text-overflow:ellipsis) with an ellipsis: the glyphs that fit beside
    /// it stay. Chrome draws U+2026 where the font has it and three full stops otherwise.
    /// </summary>
    internal static Line Ellipsize(Line line, double available, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved, int sourceOffset)
    {
        var glyphs = line.Glyphs;
        if (glyphs.Count == 0) return line;
        foreach (var glyph in glyphs)
            if (!glyph.IsBoxEdge && glyph.Level > 0) throw new FactsPdfException("FPDF1305", "text-overflow:ellipsis on a line with right-to-left text is not supported.", sourceOffset);
        var style = glyphs[^1].Style;
        Glyph[] ellipsis;
        // Chrome shapes the ellipsis on its own, after the text it ends.
        try { ellipsis = [Resolve(0x2026, style, sourceOffset, options, resolved) with { Shaping = Glyph.BreakMark }]; }
        catch (FactsPdfException failure) when (failure.Code is "FPDF1504" or "FPDF1301")
        {
            var stop = Resolve('.', style, sourceOffset, options, resolved) with { Shaping = Glyph.BreakMark };
            ellipsis = [stop, stop, stop];
        }
        var ellipsisWidth = ellipsis.Sum(glyph => glyph.Width);
        var width = 0d;
        foreach (var glyph in glyphs) width += glyph.Width;
        while (glyphs.Count > 0 && (width + ellipsisWidth > available + 0.000001 || glyphs[^1].Scalar == 32 && !glyphs[^1].Style.PreserveSpaces))
        {
            width -= glyphs[^1].Width;
            glyphs.RemoveAt(glyphs.Count - 1);
        }
        // The text now ends before the ellipsis, so its last glyph loses the kerning to what followed it.
        for (var g = glyphs.Count - 1; g >= 0; g--)
        {
            if (glyphs[g].IsBoxEdge || glyphs[g].Kind == GlyphKind.Text && IsInvisible(glyphs[g].Scalar)) continue;
            if (glyphs[g].Kind == GlyphKind.Text && glyphs[g].Kern1000 != 0)
            {
                width -= glyphs[g].Kern;
                glyphs[g] = glyphs[g] with { Kern1000 = 0 };
            }
            break;
        }
        glyphs.AddRange(ellipsis);
        return line with { Width = width + ellipsisWidth };
    }

    internal static bool HasTextContent(Paragraph paragraph, CancellationToken cancellation)
    {
        // Match Wrap's HTML whitespace and explicit-break rules without
        // resolving glyphs or building any temporary text representation.
        foreach (var run in paragraph.Runs)
        {
            cancellation.ThrowIfCancellationRequested();
            if (run is InlineImageRun or InlineBlockRun) return true;
            // A continuation start has no start edge; the end of a split box has only its end edge.
            if (run is InlineBoxRun { IsStart: true, Continuation: false } boxRun && boxRun.Box.HasHorizontalEdge) return true;
            if (run is InlineBoxRun { IsStart: false } endRun && endRun.Box.HasEndEdge) return true;
            if (run.IsBreak) continue;
            foreach (var character in run.Text)
            {
                cancellation.ThrowIfCancellationRequested();
                if (!HtmlTokens.Space(character) || run.Style.PreserveSpaces && (character == ' ' || character == '\t')) return true;
            }
        }
        return false;
    }

    /// <summary>
    /// The paragraph's min-content and max-content widths, measured with the glyph advances, break
    /// opportunities and first-line indent that <see cref="Wrap"/> uses, so wrapping at either width
    /// never overflows. The indent must be an absolute length.
    /// </summary>
    /// <remarks>
    /// Max-content is the widest line between forced breaks (<c>br</c> and preserved newlines).
    /// Min-content is the widest unbreakable segment between soft wrap opportunities: a word, a CJK
    /// character, a single glyph under <c>word-break:break-all</c>, <c>word-break:break-word</c> or
    /// <c>overflow-wrap:anywhere</c> (whose emergency breaks count for min-content) and a whole
    /// line under <c>white-space:nowrap</c>. Spaces that hang at the end of a line add nothing.
    /// <c>overflow-wrap:break-word</c> leaves both unchanged, as in CSS. The first-line indent is added to the first line and to its first segment.
    /// </remarks>
    internal static (double Min, double Max) IntrinsicWidths(Paragraph paragraph, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved, CancellationToken cancellation)
    {
        using var lines = LineWrapper.Rent(paragraph, double.NaN, options, resolved, null, 0, cancellation).GetEnumerator();
        return lines.MeasureIntrinsic();
    }

    internal static WrappedLines Wrap(Paragraph paragraph, double available, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved, CancellationToken cancellation,
        ListMarker? firstMarker = null, double firstLineMarkerInset = 0) =>
        LineWrapper.Rent(paragraph, available, options, resolved, firstMarker, firstLineMarkerInset, cancellation);

    // The lines of one Wrap call: a value that names the pooled wrapper and the rental it was
    // handed out for. Once that rental is disposed the wrapper may serve another Wrap, so a stale
    // handle's MoveNext returns false and its Dispose does nothing instead of touching that Wrap.
    // foreach and GetEnumerator use the struct enumerator without allocating; the interface is for
    // LINQ in tests and boxes.
    internal readonly struct WrappedLines(LineWrapper wrapper, int rental) : IEnumerable<Line>
    {
        public Enumerator GetEnumerator() => new(wrapper, rental);
        IEnumerator<Line> IEnumerable<Line>.GetEnumerator() => GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        internal readonly struct Enumerator(LineWrapper wrapper, int rental) : IEnumerator<Line>
        {
            public Line Current => wrapper.CurrentFor(rental);
            object IEnumerator.Current => Current;
            public bool MoveNext() => wrapper.MoveNextFor(rental);
            internal (double Min, double Max) MeasureIntrinsic() => wrapper.MeasureFor(rental);
            public void Dispose() => wrapper.DisposeFor(rental);
            public void Reset() => throw new NotSupportedException();
        }
    }

    // Breaks one paragraph into lines, one line per MoveNext. The paragraph's glyphs are read once into a
    // pooled list and their soft wrap opportunities worked out over the whole text (see
    // LineBreakAnalyzer), then each MoveNext fills one line greedily, as Chrome does: a line ends at
    // the last opportunity before the glyph that no longer fits, a glyph that fits nowhere breaks
    // the word only when overflow-wrap or word-break allows it, and otherwise the line overflows its
    // box to the next opportunity. One wrapper per thread is reused across paragraphs (taken out of
    // its slot while in use, so a Wrap opened inside another gets its own); Dispose clears the lists
    // and returns it. Callers reach it only through WrappedLines, whose rental number keeps a stale
    // handle away from a later Wrap; every enumerator of one WrappedLines shares the wrapper.
    internal sealed class LineWrapper
    {
        private const int MaxPooledGlyphs = 4096;
        [ThreadStatic] private static LineWrapper? pooled;

        // The glyphs kept before the next line for the rules that read behind, and how many are read at a time.
        private const int Overlap = 16, ReadChunk = 256;

        // The window of the paragraph being wrapped: from a little before the next line to a little past it.
        private readonly List<Glyph> all = [];
        private readonly List<Glyph> current = [];
        private readonly LineBreakAnalyzer analyzer = new();
        // The analyzer sees text and atoms only: each window glyph's index in it, or -1 for an inline box edge.
        private readonly List<int> analyzed = [];
        private int analyzedCount;
        // The inline boxes open at the start of the next line, and one line's boxes with their shifts.
        private readonly List<InlineBox> openBoxes = [];
        private readonly List<InlineFragment> fragments = [];
        private readonly List<int> boxStack = [];
        private readonly List<double> atomShifts = [];
        // Created by the first line with an inline image, so text-only wrapping allocates nothing more.
        private List<InlineAtom>? atoms;
        private bool rented;
        private int rental;
        private bool started, done;
        private Paragraph paragraph = null!;
        private double available;
        private PdfOptions options = null!;
        private Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved = null!;
        private CancellationToken cancellation;
        private ListMarker? firstMarker;
        private double firstLineMarkerInset;
        private double firstIndent;
        private double width;
        private int next;
        private bool firstLine;
        // The paragraph has text-emphasis somewhere, and the space the last line left under its text.
        private bool hasEmphasis;
        private double roomBelow;
        private GlyphReader reader;
        private bool readerDone;
        // Kerning and ligatures (TextShaping), and whether the current line began at a safe break (one that
        // split no kerned pair or ligature), which decides whether Chrome may move an overflowing break back.
        private ShapingChunker chunker;
        // The paragraph has right-to-left letters: the order of its text depends on all of it, so it is read whole.
        private bool hasRightToLeft;
        private bool lineStartSafe;

        private Line Current { get; set; }

        internal Line CurrentFor(int handle) => handle == rental && rented ? Current : default;
        internal bool MoveNextFor(int handle) => handle == rental && rented && MoveNext();
        internal (double Min, double Max) MeasureFor(int handle) => handle == rental && rented ? Measure() : default;
        internal void DisposeFor(int handle)
        {
            if (handle == rental) Dispose();
        }

        // The lines built so far, counted only for a form control's text (FieldTextRun).
        private int fieldLines;

        internal static WrappedLines Rent(Paragraph paragraph, double available, PdfOptions options,
            Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved,
            ListMarker? firstMarker, double firstLineMarkerInset, CancellationToken cancellation)
        {
            var wrapper = pooled ?? new LineWrapper();
            pooled = null;
            wrapper.rented = true;
            wrapper.started = wrapper.done = wrapper.readerDone = false;
            wrapper.next = 0;
            wrapper.fieldLines = 0;
            wrapper.openBoxes.Clear();
            wrapper.paragraph = paragraph;
            wrapper.available = available;
            wrapper.options = options;
            wrapper.resolved = resolved;
            wrapper.cancellation = cancellation;
            wrapper.firstMarker = firstMarker;
            wrapper.firstLineMarkerInset = firstLineMarkerInset;
            return new WrappedLines(wrapper, wrapper.rental);
        }

        private void Dispose()
        {
            // A second Dispose must not pool the wrapper again while another Wrap uses it.
            if (!rented) return;
            rented = false;
            unchecked { rental++; }
            done = true;
            all.Clear();
            analyzed.Clear();
            current.Clear();
            atoms?.Clear();
            fragments.Clear(); openBoxes.Clear(); boxStack.Clear(); atomShifts.Clear();
            paragraph = null!; options = null!; resolved = null!; firstMarker = null;
            Current = default; cancellation = default; reader = default; chunker = default;
            if (all.Capacity <= MaxPooledGlyphs && current.Capacity <= MaxPooledGlyphs) pooled = this;
        }

        private bool MoveNext()
        {
            if (done) return false;
            if (!started)
            {
                Start();
                started = true;
            }
            Trim();
            if (!Has(next))
            {
                done = true;
                if (!(firstLine && firstMarker is not null)) return false;
                current.Clear();
                width = 0;
                Current = CurrentLine();
                return true;
            }
            cancellation.ThrowIfCancellationRequested();
            var soft = BuildLine();
            Current = CurrentLine(soft);
            firstLine = false;
            return true;
        }

        // Validates the whole paragraph (so a missing glyph is reported before any width or page problem,
        // in glyph order), then reads its glyphs line by line. The first-line inset is relative to the
        // paragraph's resolved content width, not to the page or its painted border box, and belongs
        // only to the first logical line; continuation pages never re-indent.
        private void Start()
        {
            var check = new GlyphReader(paragraph, options, resolved, available, cancellation);
            while (check.MoveNext()) { }
            Open(available);
            firstLine = true;
            roomBelow = 0;
            hasEmphasis = false;
            foreach (var run in paragraph.Runs) hasEmphasis |= run.Style.Emphasis?.Mark is not null;
            firstIndent = paragraph.Style.FirstLineIndent.Resolve(available) + firstLineMarkerInset;
            if (!double.IsFinite(firstIndent)) firstIndent = 0;
        }

        private void Open(double containingWidth)
        {
            all.Clear();
            analyzed.Clear();
            analyzedCount = 0;
            next = 0;
            readerDone = false;
            chunker = default;
            lineStartSafe = true;
            reader = new GlyphReader(paragraph, options, resolved, containingWidth, cancellation);
            hasRightToLeft = paragraph.Style.RightToLeft;
            for (var r = 0; r < paragraph.Runs.Count && !hasRightToLeft; r++) hasRightToLeft = Bidi.MayHoldRightToLeft(paragraph.Runs[r].Text);
            var style = paragraph.Style;
            analyzer.Reset(style.LineBreak,
                style.KeepAll ? WordBreakMode.KeepAll : style.BreakAll ? WordBreakMode.BreakAll : WordBreakMode.Normal);
        }

        // Reads more glyphs into the window and hands only those to the analyzer, which decides the
        // boundaries that now have the units they read ahead; earlier decisions are kept.
        private void Fill()
        {
            Span<int> chunk = stackalloc int[ReadChunk];
            Span<byte> styles = stackalloc byte[ReadChunk];
            var added = 0;
            while (added < ReadChunk && !readerDone)
            {
                if (reader.MoveNext())
                {
                    all.Add(reader.Current);
                    if (reader.Current.IsBoxEdge) analyzed.Add(-1);
                    else
                    {
                        var glyphStyle = reader.Current.Style;
                        analyzed.Add(analyzedCount++);
                        chunk[added] = reader.Current.Scalar;
                        styles[added] = LineBreakAnalyzer.PackStyle(glyphStyle.LineBreak,
                            glyphStyle.KeepAll ? WordBreakMode.KeepAll : glyphStyle.BreakAll ? WordBreakMode.BreakAll : WordBreakMode.Normal);
                        added++;
                    }
                }
                else readerDone = true;
            }
            analyzer.Append(chunk[..added], styles[..added], readerDone, cancellation);
            if (hasRightToLeft)
            {
                if (!readerDone) return;
                Bidi.ResolveLevels(all, cancellation, paragraph.Style.RightToLeft);
            }
            chunker.Advance(all, readerDone);
        }

        // The opportunity before glyph i: the analyzer's, except that break-spaces gives one after every preserved
        // space and a soft hyphen breaks only where hyphens is manual (the initial value).
        private byte Opportunity(int i)
        {
            // Inline box edges are invisible to the analysis. A break between two texts falls before the first
            // start edge between them (start edges begin the next line) and never before an end edge (end edges
            // finish the line before).
            var glyph = all[i];
            if (glyph.Kind == GlyphKind.BoxEnd) return LineBreakAnalyzer.No;
            var previous = PrevText(i);
            if (previous < 0) return LineBreakAnalyzer.No;
            for (var j = previous + 1; j < i; j++)
                if (all[j].Kind == GlyphKind.BoxStart) return LineBreakAnalyzer.No;
            var text = glyph.Kind == GlyphKind.BoxStart ? NextText(i) : i;
            if (text < 0) return LineBreakAnalyzer.No;
            var before = all[previous];
            // break-spaces: a soft wrap opportunity follows every preserved space, even before another one.
            if (before.Scalar == 32 && before.Style.BreakSpaces && all[text].Scalar != 10) return LineBreakAnalyzer.Allowed;
            // A soft hyphen breaks only where hyphens is manual (the initial value).
            if (before.Scalar == 0xAD && before.Style.NoHyphens) return LineBreakAnalyzer.No;
            return analyzer.Breaks[analyzed[text]];
        }

        // The nearest text or atom before window position i, or -1.
        private int PrevText(int i)
        {
            for (var j = i - 1; j >= 0; j--) if (!all[j].IsBoxEdge) return j;
            return -1;
        }

        // The next text or atom at or after window position i (reading on as needed), or -1.
        private int NextText(int i)
        {
            for (; Has(i); i++) if (!all[i].IsBoxEdge) return i;
            return -1;
        }

        // Whether glyph `index` exists, with its break decision and its shaping final.
        private bool Has(int index)
        {
            while (!readerDone && (!Final(index) || index >= chunker.Shaped)) Fill();
            return index < all.Count;
        }

        // Whether glyph `index` has been read and the break before the next text or atom from it is decided.
        private bool Final(int index)
        {
            for (var j = index; j < all.Count; j++)
                if (analyzed[j] >= 0) return analyzed[j] < analyzer.FinalCount;
            return false;
        }

        // Drops the glyphs of finished lines, keeping a few before the next one. A line that never breaks stays whole.
        private void Trim()
        {
            var drop = next - Overlap;
            if (drop < 4 * ReadChunk) return;
            var texts = 0;
            for (var j = 0; j < drop; j++) if (analyzed[j] >= 0) texts++;
            var droppedTexts = analyzer.Discard(texts);
            // Remove up to the first text the analyzer keeps, never past `drop`.
            var remove = 0;
            while (remove < drop && (analyzed[remove] < 0 || analyzed[remove] < droppedTexts)) remove++;
            all.RemoveRange(0, remove);
            analyzed.RemoveRange(0, remove);
            chunker.Rebase(remove);
            for (var j = 0; j < analyzed.Count; j++) if (analyzed[j] >= 0) analyzed[j] -= droppedTexts;
            analyzedCount -= droppedTexts;
            next -= remove;
        }

        private static bool IsCollapsibleSpace(Glyph glyph) => glyph.Scalar == 32 && !glyph.Style.PreserveSpaces;

        // A space that hangs past the end of its line instead of forcing a wrap: a collapsible one, or a
        // preserved one that may wrap (pre-wrap, but not pre or break-spaces).
        private static bool Hangs(Glyph glyph) => glyph.Scalar == 32
            && (!glyph.Style.PreserveSpaces || !glyph.Style.NoWrap && !glyph.Style.BreakSpaces);

        // Whether a line may end before glyph i. A space's own white-space decides after it; elsewhere
        // wrapping is off only where both sides forbid it.
        private bool MayWrapBefore(int i)
        {
            if (Opportunity(i) == LineBreakAnalyzer.No) return false;
            var previous = all[PrevText(i)];
            var following = all[i].IsBoxEdge ? NextText(i) : i;
            if (following < 0) return false;
            return previous.Scalar == 32 ? !previous.Style.NoWrap : !(previous.Style.NoWrap && all[following].Style.NoWrap);
        }

        // The advance of a glyph at offset x of its line; a tab runs to the next tab stop
        // (skipping to the following stop when less than half a space remains, as Blink does).
        private static double Advance(Glyph glyph, double x)
        {
            if (glyph.Scalar != 9) return glyph.Width;
            var style = glyph.Style;
            var space = style.FontSize * glyph.Width1000 / 1000 + style.LetterSpacing + style.WordSpacing;
            var stop = style.TabSizeIsLength ? -style.TabSize : style.TabSize * space;
            if (!(stop > 0)) return 0;
            var advance = stop - x % stop;
            if (advance < space * 0.5) advance += stop;
            return advance;
        }

        // A width as Chrome adds it up to break lines and to size a box by its text, in whole layout units
        // (1/64 pixel): the text of one style is rounded up, an image or an edge of an inline box down.
        private struct ItemWidth
        {
            private double start, items;
            private bool isFixed;
            internal readonly double At(double total)
            {
                var units = (total - start) * PixelsPerPoint * UnitsPerPixel;
                return items + (isFixed ? Math.Floor(units + 0.0001) : Math.Ceiling(units - 0.0001)) / UnitsPerPixel / PixelsPerPoint;
            }
            internal void NextItem(double total, bool fixedWidth) { items = At(total); start = total; isFixed = fixedWidth; }
        }

        private bool StartsItem(int index) => all[index].IsFixedWidth || index > 0 && (all[index - 1].IsFixedWidth
            || !ReferenceEquals(all[index].Style, all[index - 1].Style) || all[index].Level != all[index - 1].Level);

        // The widest line that fits: Chrome rounds the room down to layout units and lets a line take one more.
        private static double Room(double width)
            => (Math.Floor(width * PixelsPerPoint * UnitsPerPixel + 0.0001) + 1) / UnitsPerPixel / PixelsPerPoint;

        // Fills `current` with the next line and returns whether it ended at a soft wrap.
        private bool BuildLine()
        {
            var start = next;
            var measure = firstLine ? available - firstIndent : available;
            // Chrome serializes PDF glyph advances in its own rounded width units. The tiny drift is
            // proportional to the line measure, not a fixed slack: wide body paragraphs accumulate
            // about half a point over 100 glyphs while a narrow table cell stays under a tenth.
            // Browser-recovery documents allow that rounding drift; report mode allows only Chrome's one layout unit.
            var capacity = Math.Max(Room(measure), options.QuirksMode ? measure + Math.Min(0.6, Math.Abs(measure) * 0.001) : double.NegativeInfinity) + 0.000001;
            var fit = 0d;      // width up to the last glyph that cannot hang
            var total = 0d;    // width including hanging spaces
            var items = new ItemWidth();
            var lastBreak = -1;
            // The break opportunity before the last one, and the line's width without hanging spaces at the last.
            var previousBreak = -1;
            var lastBreakFit = 0d;
            // The first soft hyphen whose hyphen does not fit: where nothing fits, Chrome still breaks there.
            var overflowingHyphen = -1;
            var end = -1;
            var soft = false;
            var offset = firstLine ? firstIndent : 0;
            // An inside list marker is inline content of the first line: a first word that fits a whole line
            // but not what the marker leaves moves to the second line, leaving the marker alone on the first.
            if (firstLine && firstMarker is { Inside: true } && firstLineMarkerInset > 0 && Has(start) && all[start].Scalar != 10
                && FirstSegmentWidth(start) is var segmentWidth && segmentWidth > capacity && segmentWidth <= Room(available) + 0.000001)
            {
                current.Clear();
                width = 0;
                return true;
            }
            for (var i = start; Has(i); i++)
            {
                var glyph = all[i];
                if (glyph.Scalar == 10) { end = i; next = i + 1; break; }
                // A line that ends at a soft hyphen shows a hyphen, which has to fit as well.
                if (i > start && MayWrapBefore(i))
                {
                    var before = all[PrevText(i)];
                    if (before.Scalar != 0xAD || fit + HyphenWidth(before) <= capacity)
                    {
                        if (lastBreak > start) previousBreak = lastBreak;
                        lastBreak = i; lastBreakFit = fit;
                    }
                    else if (overflowingHyphen < 0) overflowingHyphen = i;
                }
                var advance = Advance(glyph, offset + total);
                var hangs = Hangs(glyph);
                if (StartsItem(i)) items.NextItem(total, glyph.IsFixedWidth);
                var candidate = hangs ? fit : items.At(total + advance);
                if (!glyph.Style.NoWrap && candidate > capacity)
                {
                    if (lastBreak > start)
                    {
                        // Chrome measures with the kerning across the break and then shapes the line's end again,
                        // which drops that kerning; when the line then overflows it moves back one opportunity,
                        // unless no safe break lies between the line's start and this break (ShapingLineBreaker
                        // then reshapes the whole line and keeps it).
                        var chosen = lastBreak;
                        if (previousBreak > start && UnsafeBreak(lastBreak) && SafeBreakBefore(start, lastBreak)
                            && KernCarrier(lastBreak) is var carrier && carrier >= start && !Hangs(all[carrier])
                            && lastBreakFit - all[carrier].Kern > capacity)
                            chosen = previousBreak;
                        end = chosen; next = chosen; soft = true; break;
                    }
                    if (overflowingHyphen > start) { end = overflowingHyphen; next = overflowingHyphen; soft = true; break; }
                    if (i > start && glyph.Kind != GlyphKind.BoxEnd && (glyph.Style.EmergencyBreak || glyph.Style.BreakAnywhere))
                    {
                        end = i; next = i; soft = true; break;
                    }
                }
                total += advance;
                if (!hangs) fit = candidate;
            }
            if (end < 0) { end = all.Count; next = all.Count; }
            if (paragraph.Runs.Count == 1 && paragraph.Runs[0] is FieldTextRun field && (++fieldLines > field.MaxLines || fit > capacity + 0.001))
                throw new FactsPdfException("FPDF1302",
                    "A form control's text that does not fit its box is clipped or scrolled by a browser, which is not supported; make the control larger.", field.SourceOffset);
            // A break inside (or right before) a ligature reconsiders split positions after shaping
            // the prefix on its own, as Chrome's ShapingLineBreaker does.
            var unsafeEnd = soft && end < all.Count && ResolveLigatureBreak(start, ref end, ref next,
                lastBreak, previousBreak, overflowingHyphen, capacity, offset);
            // The line is glyphs [start, end): copy them, fixing each tab's advance to its stop, and drop the
            // collapsible spaces at its end.
            current.Clear();
            width = 0;
            for (var g = start; g < end; g++)
            {
                var glyph = all[g];
                if (glyph.Scalar == 9)
                {
                    var advance = Advance(glyph, offset + width);
                    var beyond = advance - glyph.Style.LetterSpacing;
                    if (glyph.Style.FontSize == 0 && beyond != 0)
                        throw new FactsPdfException("FPDF1202",
                            "A tab in text of font-size:0 with a tab-size length or spacing is not supported.", glyph.SourceOffset);
                    glyph = glyph with { Width1000 = beyond == 0 ? 0 : beyond * 1000 / glyph.Style.FontSize };
                }
                current.Add(glyph);
                width += glyph.Width;
            }
            // The kerning of the line's last glyph pointed at the next line's first one: the line's end is shaped
            // without it.
            for (var g = current.Count - 1; g >= 0; g--)
            {
                var glyph = current[g];
                if (glyph.Kind == GlyphKind.Text && IsInvisible(glyph.Scalar) || glyph.IsBoxEdge && glyph.Width1000 == 0) continue;
                if (glyph.Kind == GlyphKind.Text && glyph.Kern1000 != 0)
                {
                    width -= glyph.Kern;
                    current[g] = glyph with { Kern1000 = 0 };
                }
                break;
            }
            lineStartSafe = !unsafeEnd;
            // A soft hyphen that ends the line becomes a visible hyphen.
            var hyphenAt = soft && end > start ? PrevText(end) : -1;
            if (hyphenAt >= start && all[hyphenAt].Scalar == 0xAD)
            {
                if (all[hyphenAt].Level > 0) throw new FactsPdfException("FPDF1305", "Hyphenating right-to-left text is not supported.", all[hyphenAt].SourceOffset);
                var hyphen = HyphenGlyph(all[hyphenAt]);
                current.Insert(hyphenAt - start + 1, hyphen);
                width += hyphen.Width;
            }
            // The collapsible spaces at the end go; the box edges that follow them stay.
            for (var g = current.Count - 1; g >= 0; g--)
            {
                if (current[g].IsBoxEdge) continue;
                if (!IsCollapsibleSpace(current[g])) break;
                width -= current[g].Width;
                current.RemoveAt(g);
            }
            // Preserved spaces that hang at a soft wrap stay painted but take no part in aligning the line;
            // before a forced break or at the end of the text they count.
            if (soft)
                for (var g = current.Count - 1; g >= 0; g--)
                {
                    if (current[g].IsBoxEdge) continue;
                    if (current[g].Scalar != 32 || !Hangs(current[g])) break;
                    width -= current[g].Width;
                }
            return soft;
        }

        // The glyph whose kerning reaches glyph i: the nearest one before it, stepping over default-ignorable
        // characters and zero-width inline box edges as shaping does; -1 when that is no text.
        private int KernCarrier(int i)
        {
            for (var j = i - 1; j >= 0; j--)
            {
                var glyph = all[j];
                if (glyph.Kind == GlyphKind.Text && IsInvisible(glyph.Scalar) || glyph.IsBoxEdge && glyph.Width1000 == 0) continue;
                return glyph.Kind == GlyphKind.Text ? j : -1;
            }
            return -1;
        }

        // Whether a break before glyph i splits shaped text: a kerned pair or a ligature (HarfBuzz's unsafe to break).
        private bool UnsafeBreak(int i)
        {
            if (all[i].Kind == GlyphKind.Text && all[i].LigatureTail) return true;
            var carrier = KernCarrier(i);
            return carrier >= 0 && all[carrier].Kern1000 != 0;
        }

        // Whether a safe break lies at the line's start or between it and glyph `end` (Chrome's first safe offset).
        private bool SafeBreakBefore(int start, int end)
        {
            if (lineStartSafe) return true;
            for (var k = start + 1; k < end; k++) if (!UnsafeBreak(k)) return true;
            return false;
        }

        // Splits the ligature a line break falls inside: the glyphs before the break are shaped on their own (with
        // the glyph that kerns into them), and shaping starts again at the break for the next line.
        private void SplitLigature(int end, int start)
        {
            var head = end - 1;
            while (head > start && (all[head].LigatureTail || all[head].Kind == GlyphKind.Text && IsInvisible(all[head].Scalar))) head--;
            var from = KernCarrier(head) is var carrier && carrier >= start && TextShaping.SameFont(all[carrier], all[head]) ? carrier : head;
            ShapingChunker.ShapeRange(all, from, end);
            chunker.Restart(end);
            chunker.Advance(all, readerDone);
        }

        // Reconsiders a break inside (or right before) a ligature: reshapes legal split positions from
        // longest to shortest, picking the longest prefix whose reshaped width fits `capacity`, or backing
        // up to an earlier break opportunity when even the shortest split overflows.
        private bool ResolveLigatureBreak(int start, ref int end, ref int next, int lastBreak,
            int previousBreak, int overflowingHyphen, double capacity, double offset)
        {
            var head = -1;
            if (all[end].Kind == GlyphKind.Text && all[end].LigatureTail)
            {
                head = end - 1;
                while (head > start && (all[head].LigatureTail || all[head].Kind == GlyphKind.Text && IsInvisible(all[head].Scalar))) head--;
            }
            else
            {
                var candidateHead = all[end].Kind == GlyphKind.Text && IsInvisible(all[end].Scalar) ? NextText(end) : end;
                if (candidateHead >= 0 && all[candidateHead].Kind == GlyphKind.Text && !all[candidateHead].LigatureTail)
                {
                    var probe = candidateHead + 1;
                    while (Has(probe) && all[probe].Kind == GlyphKind.Text && IsInvisible(all[probe].Scalar)) probe++;
                    if (Has(probe) && all[probe].Kind == GlyphKind.Text && all[probe].LigatureTail) head = candidateHead;
                }
            }
            if (head < 0) return UnsafeBreak(end);
            var lastTail = -1;
            for (var probe = head + 1; Has(probe) && all[probe].Kind == GlyphKind.Text
                && (all[probe].LigatureTail || IsInvisible(all[probe].Scalar)); probe++)
                if (all[probe].LigatureTail) lastTail = probe;
            if (lastTail < 0) return UnsafeBreak(end);
            var ligEnd = lastTail + 1;
            var from = KernCarrier(head) is var carrier && carrier >= start && TextShaping.SameFont(all[carrier], all[head])
                ? carrier : head;
            bool IsLegalInsideLigature(int k)
            {
                var glyph = all[k];
                if (glyph.Kind == GlyphKind.Text && IsInvisible(glyph.Scalar)) return false;
                if (MayWrapBefore(k)) return true;
                return lastBreak <= start && overflowingHyphen <= start && k > start
                    && glyph.Kind != GlyphKind.BoxEnd && (glyph.Style.EmergencyBreak || glyph.Style.BreakAnywhere);
            }
            bool FitsLine(int splitEnd)
            {
                var prev = PrevText(splitEnd);
                var extra = prev >= start && all[prev].Scalar == 0xAD ? HyphenWidth(all[prev]) : 0d;
                var w = 0d;
                var nonHanging = 0d;
                for (var g = start; g < splitEnd; g++)
                {
                    var glyph = all[g];
                    var advance = glyph.Scalar == 9 ? Advance(glyph, offset + w) : glyph.Width;
                    w += advance;
                    if (!Hangs(glyph)) nonHanging = w;
                }
                return nonHanging + extra <= capacity;
            }
            var mutated = false;
            for (var k = ligEnd - 1; k > head; k--)
            {
                if (!IsLegalInsideLigature(k)) continue;
                ShapingChunker.ShapeRange(all, from, k);
                mutated = true;
                if (!FitsLine(k)) continue;
                end = k;
                next = k;
                chunker.Restart(end);
                chunker.Advance(all, readerDone);
                return true;
            }
            if (end == head)
            {
                if (mutated) { chunker.Restart(from); chunker.Advance(all, readerDone); }
                return UnsafeBreak(end);
            }
            if (head > start && previousBreak > start && previousBreak <= head)
            {
                end = previousBreak;
                next = previousBreak;
                if (mutated) { chunker.Restart(from); chunker.Advance(all, readerDone); }
                return UnsafeBreak(end);
            }
            SplitLigature(end, start);
            return true;
        }

        // The width of the unbreakable segment that starts at glyph `start`, without its hanging spaces.
        private double FirstSegmentWidth(int start)
        {
            var sum = 0d;
            for (var i = start; Has(i) && all[i].Scalar != 10; i++)
            {
                if (i > start && MayWrapBefore(i)) break;
                if (!Hangs(all[i])) sum += Advance(all[i], sum);
            }
            return sum;
        }

        // The hyphen a line that breaks at a soft hyphen ends with: U+2010 where the font has it, else a hyphen-minus.
        private Glyph HyphenGlyph(Glyph softHyphen)
        {
            // Chrome shapes the hyphen on its own, after the line's text.
            try { return Resolve(0x2010, softHyphen.Style, softHyphen.SourceOffset, options, resolved) with { Shaping = Glyph.BreakMark }; }
            catch (FactsPdfException failure) when (failure.Code is "FPDF1504" or "FPDF1301")
            {
                return Resolve('-', softHyphen.Style, softHyphen.SourceOffset, options, resolved) with { Shaping = Glyph.BreakMark };
            }
        }

        private double HyphenWidth(Glyph softHyphen) => HyphenGlyph(softHyphen).Width;

        // The widths IntrinsicWidths reports: the glyphs as a table cell or flex item sees them.
        internal (double Min, double Max) Measure()
        {
            if (paragraph.Runs.Count == 1 && paragraph.Runs[0] is FieldTextRun { Scrolls: true }) return (0, 0);
            Open(double.NaN);
            var indent = paragraph.Style.FirstLineIndent.Value;
            double min = 0, max = 0, line = 0, segment = 0, hanging = 0;
            ItemWidth lineItems = new(), segmentItems = new();
            var firstLineOfText = true;
            var firstSegment = true;
            var lineStarted = false;
            void EndSegment(int before = -1)
            {
                // A segment that ends at a break inside shaped text is measured without the kerning across it.
                if (before > 0 && KernCarrier(before) is var carrier && carrier >= 0 && !Hangs(all[carrier]) && all[carrier].Kern1000 != 0)
                    segment -= all[carrier].Kern;
                if (segment > 0)
                {
                    segment = segmentItems.At(segment);
                    min = Math.Max(min, firstLineOfText && firstSegment ? segment + indent : segment);
                    firstSegment = false;
                }
                segment = 0; hanging = 0; segmentItems = new();
            }
            for (var i = 0; Has(i); i++)
            {
                if ((i & 1023) == 1023) { next = i; Trim(); i = next; }
                var glyph = all[i];
                if (glyph.Scalar == 10)
                {
                    EndSegment();
                    line = lineItems.At(line);
                    max = Math.Max(max, lineStarted && firstLineOfText ? line + indent : line);
                    line = 0; lineItems = new(); firstLineOfText = false; lineStarted = false; hanging = 0;
                    continue;
                }
                lineStarted = true;
                var advance = Advance(glyph, line);
                if (!glyph.Style.NoWrap && i > 0 && all[i - 1].Scalar != 10
                    && (glyph.Style.BreakAnywhere || glyph.Style.BreakWordsByWordBreak || MayWrapBefore(i)))
                    EndSegment(i);
                if (StartsItem(i)) { lineItems.NextItem(line, glyph.IsFixedWidth); segmentItems.NextItem(segment, glyph.IsFixedWidth); }
                line += advance;
                if (Hangs(glyph)) { hanging += advance; continue; }
                // An inline-block of automatic width contributes its min-content outer width to the
                // min-content size and its max-content outer width (the glyph's advance) to the max-content size.
                // An image sized by a percentage is compressible: it adds its max-content width to the line
                // and (almost) nothing to the min-content size.
                var minAdvance = !glyph.IsAtom ? advance : paragraph.Runs[glyph.AtomRun] switch
                {
                    InlineBlockRun blockRun => InlineBlocks.MinOuterWidth(blockRun, options, resolved, cancellation),
                    InlineImageRun imageRun => Math.Min(advance, ImageLayout.InlineIntrinsicWidths(imageRun.Image).Min),
                    _ => advance,
                };
                segment += hanging + minAdvance; hanging = 0;
                // A preserved space is painted and can wrap on its own, so a line must hold one.
                if (glyph.Scalar == 32) min = Math.Max(min, firstLineOfText && firstSegment ? advance + indent : advance);
            }
            EndSegment();
            line = lineItems.At(line);
            max = Math.Max(max, lineStarted && firstLineOfText ? line + indent : line);
            return (min, Math.Max(min, max));
        }

        // CSS Inline Layout: a specified (non-normal) line-height uses the
        // metrics of the *first available font*, even if fallback fonts draw
        // some glyphs. Each inline style contributes its own leading-adjusted
        // ascent/descent; the parent's invisible strut is always present.
        // Using glyph fallback hhea metrics here incorrectly moves all text
        // baselines on mixed Latin/CJK lines and inflates explicit line-height.
        private (double Ascent, double Descent) Metrics(TextStyle style, int sourceOffset)
        {
            var fonts = FontRoles.Chain(options, FontRoles.Role(style), sourceOffset);
            var size = style.FontSize;
            if (style.AbsoluteLineHeight is null && style.HasNormalLineHeight && fonts.Count > 0)
                return NormalMetrics(fonts[0], size);
            if (fonts.Count > 0) return SpecifiedMetrics(fonts[0], size, LineHeight(style, fonts));
            var (ascent, descent) = FontBox(style, sourceOffset);
            var leading = (LineHeight(style, fonts) - ascent - descent) / 2;
            return (ascent + leading, descent + leading);
        }

        // The line box's ascent and descent for a specified line-height (Blink's FontHeight::AddLeading): the font's
        // ascent and descent are whole pixels, the line height is whole layout units (1/64 pixel), and the ascent
        // takes the whole pixels of half the leading. Halving a layout unit truncates, so a line height a hair
        // below the font's height keeps the font's ascent.
        private (double Ascent, double Descent) SpecifiedMetrics(PdfFont font, double fontSize, double lineHeight)
        {
            var (ascent, descent, _) = PixelMetrics(font, fontSize, options.ChromePlatform);
            var height = Units(lineHeight);
            var half = Math.Truncate((height - (ascent + descent) * UnitsPerPixel) / 2);
            var above = ascent + Math.Floor(half / UnitsPerPixel);
            return (above / PixelsPerPoint, (height / UnitsPerPixel - above) / PixelsPerPoint);
        }

        // The height of one line of text in this style: the specified line-height, or for normal the
        // first font's ascent, descent and line gap as Chrome (Blink's SimpleFontData) adds them,
        // each rounded to whole CSS pixels. The built-in font has no metrics to read and keeps 1.2.
        private double LineHeight(TextStyle style, IReadOnlyList<PdfFont> fonts)
        {
            // Chrome holds a length to the nearest layout unit. A number multiplies the font size held that way, and
            // the product is cut to a unit; the tolerance keeps one that floating point leaves a hair short.
            if (style.AbsoluteLineHeight is { } absolute)
                return fonts.Count == 0 ? absolute : Units(absolute) / UnitsPerPixel / PixelsPerPoint;
            if (!style.HasNormalLineHeight)
                return fonts.Count == 0 ? style.FontSize * style.LineHeight
                    : Math.Floor(Units(style.FontSize) * style.LineHeight + 1e-6) / UnitsPerPixel / PixelsPerPoint;
            if (fonts.Count == 0) return style.FontSize * 1.2;
            return NormalLineHeight(fonts[0], style.FontSize, options.ChromePlatform);
        }

        private const double UnitsPerPixel = 64;

        private static double Units(double points) => Math.Round(points * PixelsPerPoint * UnitsPerPixel, MidpointRounding.AwayFromZero);

        // Blink's whole-pixel ascent, descent and line gap of a font at a size.
        private static FontVerticalMetrics PixelMetrics(PdfFont font, double fontSize, ChromePlatform platform) =>
            font.VerticalMetrics(platform, fontSize * PixelsPerPoint).Rounded();

        internal static double NormalLineHeight(PdfFont font, double fontSize, ChromePlatform platform)
        {
            var (ascent, descent, gap) = PixelMetrics(font, fontSize, platform);
            return (ascent + descent + gap) / PixelsPerPoint;
        }

        // The line box's ascent and descent for line-height:normal: the line gap is leading, whose floored half
        // goes above the rounded ascent (Blink's AddLeading), the rest below.
        private (double Ascent, double Descent) NormalMetrics(PdfFont font, double fontSize)
        {
            var (ascent, descent, gap) = PixelMetrics(font, fontSize, options.ChromePlatform);
            var above = ascent + Math.Floor(gap / 2);
            return (above / PixelsPerPoint, (ascent + descent + gap - above) / PixelsPerPoint);
        }

        private Line CurrentLine(bool softWrapped = false)
        {
            // Only a real automatic word wrap may justify. Explicit <br>,
            // final paragraph lines and nowrap content retain their measured
            // ragged end. Stretch existing collapsed U+0020 space advances;
            // this uses the same WordSpacing/TJ paint path as authored gaps.
            var paintedWidth = width;
            if ((softWrapped && paragraph.Style.Alignment == TextAlignment.Justify ||
                !softWrapped && paragraph.Style.LastLineAlignment == TextAlignment.Justify)
                && paragraph.Style.TextJustify != TextJustifyKind.None)
            {
                var remaining = (firstLine ? available - firstIndent : available) - width;
                if (paragraph.Style.TextJustify == TextJustifyKind.InterCharacter)
                {
                    // inter-character justification distributes the free space over the gaps between
                    // typographic characters: give every glyph but the last the same extra advance.
                    var gaps = 0;
                    for (var i = 0; i < current.Count; i++)
                    {
                        var glyph = current[i];
                        if (glyph.Kind == GlyphKind.Text && glyph.Scalar is not (WordBreakOpportunity or ZeroWidthNonJoiner) && !glyph.LigatureTail)
                            gaps++;
                    }
                    gaps--;
                    if (gaps > 0 && remaining > 0.000001)
                    {
                        var extra = remaining / gaps;
                        var left = gaps;
                        for (var i = 0; i < current.Count && left > 0; i++)
                        {
                            var glyph = current[i];
                            if (glyph.Kind != GlyphKind.Text || glyph.Scalar is WordBreakOpportunity or ZeroWidthNonJoiner || glyph.LigatureTail) continue;
                            left--;
                            current[i] = glyph with { Style = glyph.Style with { LetterSpacing = glyph.Style.LetterSpacing + extra } };
                        }
                        paintedWidth = width + extra * gaps;
                    }
                }
                else
                {
                    var spaces = 0;
                    foreach (var glyph in current)
                        if (glyph.Scalar == 32) spaces++;
                    if (spaces > 0 && remaining > 0.000001)
                    {
                        var extra = remaining / spaces;
                        for (var i = 0; i < current.Count; i++)
                        {
                            var glyph = current[i];
                            if (glyph.Scalar == 32)
                                current[i] = glyph with
                                {
                                    Style = glyph.Style with { WordSpacing = glyph.Style.WordSpacing + extra }
                                };
                        }
                        paintedWidth = width + extra * spaces;
                    }
                }
            }
            var hasAtoms = false;
            var hasBoxes = openBoxes.Count > 0;
            var hasText = false;
            foreach (var glyph in current)
            {
                hasAtoms |= glyph.IsAtom;
                hasBoxes |= glyph.IsBoxEdge;
                hasText |= !glyph.IsAtom && !glyph.IsBoxEdge;
            }
            // Chrome quirks mode lays a line with inline boxes at the height those boxes ask for;
            // the block's own normal line-height strut does not inflate it. The same holds for a
            // line that holds only images (the line height calculation quirk: an inline box with no
            // text of its own has no height), so an image alone in a block gets no room below it
            // for descenders.
            var imagesOnly = options.QuirksMode && hasAtoms && !hasText && !hasBoxes;
            var (ascent, descent) = options.QuirksMode && hasBoxes || imagesOnly ? (0d, 0d) : Metrics(paragraph.Style, paragraph.SourceOffset);
            // Every marker on the first line (an outer item's marker can share its nested list's first
            // line) is an inline box of its own font and size on the line's baseline.
            for (var marker = firstLine ? firstMarker : null; marker is not null; marker = marker.Outer)
            {
                var (markerAscent, markerDescent) = Metrics(marker.Style, marker.SourceOffset);
                if (marker.Text is null)
                {
                    markerAscent = Math.Max(markerAscent, 0.45 * marker.Style.FontSize);
                    markerDescent = Math.Max(markerDescent, -0.15 * marker.Style.FontSize);
                }
                ascent = Math.Max(ascent, markerAscent);
                descent = Math.Max(descent, markerDescent);
            }
            atoms?.Clear();
            fragments.Clear();
            atomShifts.Clear();
            if (hasBoxes) (ascent, descent) = PlaceBoxes(ascent, descent);
            else if (!imagesOnly)
                foreach (var glyph in current)
                {
                    // An inline image's parent inline box contributes its own leading-adjusted
                    // height, as an empty inline box does in standards mode.
                    var (glyphAscent, glyphDescent) = Metrics(glyph.Style, glyph.SourceOffset);
                    ascent = Math.Max(ascent, glyphAscent);
                    descent = Math.Max(descent, glyphDescent);
                }
            if (hasAtoms) (ascent, descent) = PlaceAtoms(ascent, descent, hasBoxes);
            var line = new Line(current, paintedWidth, ascent + descent, ascent, descent,
                firstLine ? firstIndent : 0,
                softWrapped ? null : paragraph.Style.LastLineAlignment, hasAtoms ? atoms : null,
                hasBoxes ? fragments : null);
            // Emphasis marks above a line may use the room under the text of the line before; what does not fit
            // pushes the line down (Blink's annotation overflow). The caller does the same for the first line,
            // whose room is the space above the paragraph.
            if (!firstLine && EmphasisOverflow(line) - roomBelow is var emphasisExtra and > 0)
                line = line with { Height = line.Height + emphasisExtra, Ascent = line.Ascent + emphasisExtra };
            if (hasEmphasis)
            {
                var textDescent = 0d;
                foreach (var glyph in current)
                    if (glyph.Kind == GlyphKind.Text)
                        textDescent = Math.Max(textDescent, glyph.Font is null ? glyph.Style.FontSize * 0.2
                            : PixelMetrics(glyph.Font, glyph.Style.FontSize, options.ChromePlatform).Descent / PixelsPerPoint);
                roomBelow = Math.Max(0, descent - textDescent);
            }
            // text-emphasis on an inline replaced element lowers its baseline box by half an em.
            foreach (var glyph in current)
                if (glyph.IsAtom && paragraph.Runs[glyph.AtomRun] is InlineImageRun emphasisImage
                    && emphasisImage.Image.Style.Emphasis?.Mark is not null)
                {
                    var imageExtra = glyph.Style.FontSize * 0.5;
                    line = line with { Height = line.Height + imageExtra, Ascent = line.Ascent + imageExtra };
                    break;
                }
            return line;
        }

        // Walks the line's glyphs with the inline boxes open at its start, giving every box its baseline
        // shift and every glyph, atom and box the line height it asks for at that shift. A box aligned to
        // the top or bottom of the line is measured on its own (with what it holds) and placed after the
        // rest, growing the line only when taller than it. Returns the line's ascent and descent.
        private (double Ascent, double Descent) PlaceBoxes(double ascent, double descent)
        {
            boxStack.Clear();
            for (var i = 0; i < openBoxes.Count; i++) PushBox(openBoxes[i], true);
            foreach (var glyph in current)
            {
                if (glyph.Kind == GlyphKind.BoxStart)
                {
                    var startRun = (InlineBoxRun)paragraph.Runs[glyph.AtomRun];
                    PushBox(startRun.Box, false, startRun.Continuation);
                }
                else if (glyph.Kind == GlyphKind.BoxEnd)
                {
                    if (boxStack.Count > 0) boxStack.RemoveAt(boxStack.Count - 1);
                }
                else
                {
                    if (glyph.IsAtom)
                    {
                        atomShifts.Add(boxStack.Count > 0 ? fragments[boxStack[^1]].Relative : 0);
                        // The atom's own box is added by PlaceAtoms; its parent inline box still counts.
                    }
                    var (glyphAscent, glyphDescent) = Metrics(glyph.Style, glyph.SourceOffset);
                    Contribute(glyphAscent, glyphDescent);
                }
            }
            openBoxes.Clear();
            foreach (var openIndex in boxStack) openBoxes.Add(fragments[openIndex].Box);
            var span = CollectionsMarshal.AsSpan(fragments);
            for (var i = 0; i < span.Length; i++)
            {
                ref var fragment = ref span[i];
                if (!fragment.Deferred) continue;
                var height = fragment.SubAscent + fragment.SubDescent;
                var lineHeight = ascent + descent;
                if (fragment.Box.Align.Kind == InlineAlignKind.Top)
                {
                    if (height > lineHeight) descent += height - lineHeight;
                    fragment.Shift = ascent - fragment.SubAscent;
                }
                else
                {
                    if (height > lineHeight) ascent += height - lineHeight;
                    fragment.Shift = -(descent - fragment.SubDescent);
                }
            }
            for (var i = 0; i < span.Length; i++)
            {
                ref var fragment = ref span[i];
                // Relative positioning moves paint only; it must not change the line's ascent or descent.
                if (!fragment.Deferred) fragment.Shift = (fragment.Root < 0 ? fragment.Relative : span[fragment.Root].Shift + fragment.Relative) + RelativeShift(fragment.Box);
            }
            return (ascent, descent);

            void Contribute(double glyphAscent, double glyphDescent)
            {
                var top = boxStack.Count > 0 ? boxStack[^1] : -1;
                var relative = top >= 0 ? fragments[top].Relative : 0;
                var root = top >= 0 ? fragments[top].Root : -1;
                if (root >= 0)
                {
                    var rooted = CollectionsMarshal.AsSpan(fragments);
                    rooted[root].SubAscent = Math.Max(rooted[root].SubAscent, glyphAscent + relative);
                    rooted[root].SubDescent = Math.Max(rooted[root].SubDescent, glyphDescent - relative);
                }
                else
                {
                    ascent = Math.Max(ascent, glyphAscent + relative);
                    descent = Math.Max(descent, glyphDescent - relative);
                }
            }

            void PushBox(InlineBox box, bool continued, bool continuation = false)
            {
                var parent = boxStack.Count > 0 ? boxStack[^1] : -1;
                var deferred = box.Align.Kind is InlineAlignKind.Top or InlineAlignKind.Bottom;
                var edges = box.Resolve(available);
                var (fontAscent, fontDescent) = FontBoxRounded(box.Style, box.SourceOffset);
                var index = fragments.Count;
                fragments.Add(new InlineFragment
                {
                    Box = box, Ascent = fontAscent, Descent = fontDescent, MarginLeft = edges.MarginLeft,
                    MarginRight = edges.MarginRight, PaddingTop = edges.PaddingTop, PaddingBottom = edges.PaddingBottom,
                    Continued = continued, Continuation = continuation, Parent = parent, Deferred = deferred,
                    Root = deferred ? index : parent >= 0 ? fragments[parent].Root : -1,
                    Relative = deferred ? 0 : (parent >= 0 ? fragments[parent].Relative : 0) + OwnShift(box),
                });
                boxStack.Add(index);
                var (boxAscent, boxDescent) = Metrics(box.Style, box.SourceOffset);
                Contribute(boxAscent, boxDescent);
            }
        }

        // position:relative on an inline box shifts its painted glyphs and box without changing flow.
        private static double RelativeShift(InlineBox box) => box.Box.RelativePosition && box.Box.InsetTop is { } top
            ? -top.Value : 0;

        // The distance vertical-align raises an inline box's baseline above its parent's (negative lowers).
        private double OwnShift(InlineBox box)
        {
            var align = box.Align;
            switch (align.Kind)
            {
                case InlineAlignKind.Sub: return -SubSuperShift(box.ParentStyle, 5);
                case InlineAlignKind.Super: return SubSuperShift(box.ParentStyle, 3);
                case InlineAlignKind.Shift:
                    return align.IsPercent
                        ? align.Shift / 100 * LineHeight(box.Style, FontRoles.Chain(options, FontRoles.Role(box.Style), box.SourceOffset))
                        : align.Shift;
                case InlineAlignKind.TextTop:
                    return FontBoxRounded(box.ParentStyle, box.SourceOffset).Ascent - Metrics(box.Style, box.SourceOffset).Ascent;
                case InlineAlignKind.TextBottom:
                    return Metrics(box.Style, box.SourceOffset).Descent - FontBoxRounded(box.ParentStyle, box.SourceOffset).Descent;
                case InlineAlignKind.Middle:
                {
                    var (ascent, descent) = Metrics(box.Style, box.SourceOffset);
                    return XHeight(box.ParentStyle, box.SourceOffset) / 2 - (ascent - descent) / 2;
                }
                case InlineAlignKind.BaselineMiddle:
                {
                    var (ascent, descent) = Metrics(box.Style, box.SourceOffset);
                    return -(ascent - descent) / 2;
                }
                default: return 0;
            }
        }

        // Blink raises super by a third and lowers sub by a fifth of the parent's font size in CSS pixels
        // (held in 1/64 pixel units, as its LayoutUnit does), plus one pixel.
        private static double SubSuperShift(TextStyle parent, int divisor)
        {
            var fixedSize = Math.Round(parent.FontSize * PixelsPerPoint * 64, MidpointRounding.AwayFromZero);
            return (Math.Floor(fixedSize / divisor) + 64) / 64 / PixelsPerPoint;
        }

        // The font box an inline box's background and borders surround: the first font's ascent and
        // descent, each rounded to whole CSS pixels as Blink does, in points.
        private (double Ascent, double Descent) FontBoxRounded(TextStyle style, int sourceOffset)
        {
            var fonts = FontRoles.Chain(options, FontRoles.Role(style), sourceOffset);
            if (fonts.Count == 0) return (style.FontSize * 0.8, style.FontSize * 0.2);
            var (ascent, descent, _) = PixelMetrics(fonts[0], style.FontSize, options.ChromePlatform);
            return (ascent / PixelsPerPoint, descent / PixelsPerPoint);
        }

        // CSS 2.1 §10.8: each inline image's outer box is aligned to its parent's baseline,
        // x-height or text box, which extends the line's ascent and descent; top and bottom
        // images are then aligned to the line box itself, growing it only when taller than it.
        private (double Ascent, double Descent) PlaceAtoms(double ascent, double descent, bool hasBoxes)
        {
            var atoms = this.atoms ??= [];
            var deferred = false;
            var atomIndex = 0;
            foreach (var glyph in current)
            {
                if (!glyph.IsAtom) continue;
                var raise = hasBoxes ? atomShifts[atomIndex++] : 0;
                var atomRun = paragraph.Runs[glyph.AtomRun];
                var image = (atomRun as InlineImageRun)?.Image;
                var block = atomRun is InlineBlockRun blockRun ? InlineBlocks.Layout(blockRun, available, options, resolved, cancellation) : null;
                var geometry = image is not null ? AtomGeometry(image, available)
                    : new ImageLayout.Geometry(0, 0, block!.OuterWidth, block.OuterHeight, block.OuterWidth, block.OuterHeight);
                var height = geometry.MarginHeight;
                var align = image?.BoxStyle.InlineAlign ?? block!.Align;
                var top = align.Kind switch
                {
                    // A length or percentage raises the box's baseline (a form control's text or part baseline, an
                    // image's bottom edge) above the line's.
                    InlineAlignKind.Shift => (image is not null ? image.Baseline ?? height : block!.Baseline) + (align.IsPercent
                        ? align.Shift / 100 * LineHeight(glyph.Style, FontRoles.Chain(options, FontRoles.Role(glyph.Style), glyph.SourceOffset))
                        : align.Shift),
                    InlineAlignKind.Middle => (height + XHeight(glyph.Style, glyph.SourceOffset)) / 2,
                    InlineAlignKind.BaselineMiddle => height / 2,
                    InlineAlignKind.TextTop => FontBox(glyph.Style, glyph.SourceOffset).Ascent,
                    InlineAlignKind.TextBottom => height - FontBox(glyph.Style, glyph.SourceOffset).Descent,
                    // sub and super lower or raise the box's baseline as they shift inline text (Blink's
                    // parent font size / 5 or / 3 plus one pixel; measured on inline-blocks in Chrome 158).
                    InlineAlignKind.Sub => (image is not null ? image.Baseline ?? height : block!.Baseline) - SubSuperShift(glyph.Style, 5),
                    InlineAlignKind.Super => (image is not null ? image.Baseline ?? height : block!.Baseline) + SubSuperShift(glyph.Style, 3),
                    // A form control aligns its own text baseline, not its bottom edge, to the line's baseline;
                    // an inline-block its last line box's baseline (or its bottom margin edge, see InlineBlocks).
                    _ => image is not null ? image.Baseline ?? height : block!.Baseline,
                };
                if (align.Kind is InlineAlignKind.Top or InlineAlignKind.Bottom) deferred = true;
                else
                {
                    top += raise;
                    ascent = Math.Max(ascent, top);
                    descent = Math.Max(descent, height - top);
                }
                atoms.Add(new(image, geometry, top, glyph.Style.LinkUri, block));
            }
            if (!deferred) return (ascent, descent);
            for (var i = 0; i < atoms.Count; i++)
            {
                var kind = atoms[i].Align.Kind;
                var height = atoms[i].Geometry.MarginHeight;
                if (kind == InlineAlignKind.Top && height > ascent + descent) descent = height - ascent;
                else if (kind == InlineAlignKind.Bottom && height > ascent + descent) ascent = height - descent;
            }
            for (var i = 0; i < atoms.Count; i++)
            {
                var kind = atoms[i].Align.Kind;
                if (kind == InlineAlignKind.Top) atoms[i] = atoms[i] with { Top = ascent };
                else if (kind == InlineAlignKind.Bottom) atoms[i] = atoms[i] with { Top = atoms[i].Geometry.MarginHeight - descent };
            }
            return (ascent, descent);
        }

        // The first available font's ascent and descent at the style's size, without leading: the
        // text box text-top and text-bottom align to.
        private (double Ascent, double Descent) FontBox(TextStyle style, int sourceOffset)
        {
            var fonts = FontRoles.Chain(options, FontRoles.Role(style), sourceOffset);
            var size = style.FontSize;
            if (fonts.Count == 0) return (size * 0.8, size * 0.2);
            var (ascent, descent, _) = fonts[0].VerticalMetrics(options.ChromePlatform, size * PixelsPerPoint);
            return (ascent / PixelsPerPoint, descent / PixelsPerPoint);
        }

        // The first available font's x-height (Courier's 426/1000 for the built-in font).
        private double XHeight(TextStyle style, int sourceOffset)
        {
            var fonts = FontRoles.Chain(options, FontRoles.Role(style), sourceOffset);
            return style.FontSize * (fonts.Count == 0 ? 0.426 : fonts[0].XHeight1000 / 1000);
        }
    }

    /// <summary>Resolves <paramref name="text"/> to glyphs in <paramref name="style"/> exactly as paragraph text is,
    /// so a form control's label or value prints with the supplied font chain.</summary>
    internal static List<Glyph> ShapeText(string text, TextStyle style, int sourceOffset, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved)
    {
        var glyphs = new List<Glyph>(text.Length);
        foreach (var rune in text.EnumerateRunes()) glyphs.Add(Resolve(rune.Value, style, sourceOffset, options, resolved));
        if (Bidi.MayHoldRightToLeft(text)) Bidi.ResolveLevels(glyphs, default);
        // Chrome kerns and ligates a control's text like any other.
        ShapingChunker.ShapeRange(glyphs, 0, glyphs.Count);
        return glyphs;
    }

    private static Glyph Resolve(int scalar, TextStyle style, int sourceOffset, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved)
    {
        // U+200B (what a wbr element reads as) is a zero-width soft wrap opportunity with nothing
        // to draw, so it needs no font and never reaches the page (see AppendLine).
        if (scalar == WordBreakOpportunity) return new(scalar, style, null, 0, sourceOffset);
        var role = FontRoles.Role(style);
        if (!resolved.TryGetValue((role, scalar), out var value))
        {
            var fonts = FontRoles.Chain(options, role, sourceOffset);
            if (IsInvisible(scalar))
                // Default-ignorable: no advance and nothing painted, but the line breaking rules still see it.
                value = (fonts.Count == 0 ? null : fonts[0], 0);
            else if (fonts.Count == 0)
            {
                if (scalar is < 32 or > 126) throw new FactsPdfException("FPDF1301", $"U+{scalar:X4} requires an explicitly supplied font.", sourceOffset);
                value = (null, 600);
            }
            else
            {
                CheckSimpleScalar(scalar, sourceOffset);
                PdfFont? chosen = null; ushort glyph = 0;
                foreach (var font in fonts) { glyph = font.GlyphFor(scalar); if (glyph != 0) { chosen = font; break; } }
                if (chosen is null) throw role.IsPlainNormal
                    ? new FactsPdfException("FPDF1504", $"No supplied font contains U+{scalar:X4}.", sourceOffset)
                    : role.Families is { } families
                    ? new FactsPdfException("FPDF1504", $"No face of font-family {families.Names} and no supplied {FontRoles.Name(role)} font contains U+{scalar:X4}.", sourceOffset)
                    : new FactsPdfException("FPDF1504", $"No supplied {FontRoles.Name(role)} font contains U+{scalar:X4}.", sourceOffset);
                value = (chosen, chosen.Width1000(glyph));
            }
            resolved.Add((role, scalar), value);
        }
        // Checked outside the cache: the opsz axis follows the font size, which the role does not hold.
        if (value.Font?.Axes is not null) FontVariations.RequireDefaultInstance(value.Font, style, sourceOffset);
        return new(scalar, style, value.Font, value.Width, sourceOffset);
    }

    internal const double PixelsPerPoint = 4d / 3;

    // Reads a paragraph's glyphs after HTML whitespace collapsing, line-break handling and
    // text-transform. A mutable value: the line wrapper keeps it as a field, so a pass costs no object.
    // containingWidth sizes inline images (NaN: automatic table layout, see AtomGeometry).
    private struct GlyphReader(Paragraph paragraph, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved, double containingWidth,
        CancellationToken cancellation)
    {
        private int runIndex;
        private int textIndex;
        private bool insideRun;
        private Glyph? pendingSpace;
        // Wrap naturally suppresses a nonexistent empty final line;
        // every real segment break must still be emitted, including the
        // last of consecutive trailing newlines.
        private bool previousCarriageReturn;
        private bool afterText;
        // The word boundary state capitalize reads: a word can cross differently styled inline spans,
        // even when one span explicitly resets text-transform to none.
        private CaseWordState words;
        // The second and third scalars of a case mapping that expands (ß to SS), emitted after the first.
        private int expandedSecond, expandedThird;
        private TextRun? expandedRun;
        private TextStyle? expandedStyle;
        // The style of all but the last scalar when only the last one gets the letter spacing.
        private TextStyle? expandedLead;
        // The script of the last letter with small capitals: digits and spaces are shaped with the text around them.
        private ShapingScript capsScript;
        // A glyph read right after a pending collapsed space; it is resolved on the next
        // MoveNext so font diagnostics keep their order relative to the space.
        private int queuedScalar = -1;
        private TextRun? queuedRun;
        private TextStyle? queuedStyle;
        // An inline image or the edge of an inline box read right after a pending collapsed space.
        private Glyph? queuedAtom;

        internal Glyph Current { get; private set; }

        // font-variant-caps: the font draws its own capitals when it has them (its smcp and related features).
        // Otherwise Chrome synthesises them: capitals at 0.7 of the font size, rounded to whole CSS pixels.
        // small-caps and petite-caps change lowercase letters only, all-* change everything and unicase
        // everything except lowercase letters.
        private TextStyle CapsStyle(TextRun run, ref int scalar, ref CaseMapped expansion)
        {
            var style = run.Style;
            var letter = scalar;
            CaseMapped Upper() => UnicodeCaseMapping.SmallCapital(letter, style.CaseLanguage, run.SourceOffset);
            static int Lowered(int upper) => Rune.ToLowerInvariant(new Rune(upper)).Value;
            var script = ShapingScripts.Of(scalar);
            if (script != ShapingScript.Common) capsScript = script;
            else if (capsScript == ShapingScript.Common) capsScript = ShapingScript.Latin;
            // The first font with the letter decides; the letter itself may be missing where its capital is not.
            PdfFont? font = null;
            foreach (var candidate in FontRoles.Chain(options, FontRoles.Role(style), run.SourceOffset))
                if (candidate.GlyphFor(scalar) != 0) { font = candidate; break; }
            if (TextShaping.NativeCaps(font, style.FontVariantCaps, capsScript) is var native and not 0)
            {
                // Shaping keeps one glyph per letter, so the letters are split here instead: ß is read as ss.
                if (TextShaping.CapsSplit(font!, native, capsScript, scalar)
                    && Upper() is { Second: not 0 } parts && expansion.Second == 0)
                {
                    expansion = new(Lowered(parts.First), Lowered(parts.Second), parts.Third == 0 ? 0 : Lowered(parts.Third));
                    scalar = expansion.First;
                }
                return style with { Shaping = (byte)(style.Shaping | native) };
            }
            var lower = Rune.IsLower(new Rune(scalar));
            var all = style.FontVariantCaps is FontVariantCaps.AllSmallCaps or FontVariantCaps.AllPetiteCaps;
            if (style.FontVariantCaps == FontVariantCaps.Unicase ? lower : !lower && !all) return style;
            if (lower)
            {
                // The full mapping, so ß becomes SS.
                var upper = Upper();
                if (expansion.Second == 0) expansion = upper;
                scalar = upper.First;
            }
            return style with
            {
                FontSize = Math.Round(style.FontSize * PixelsPerPoint * 0.7, MidpointRounding.AwayFromZero) / PixelsPerPoint,
                Shaping = all && lower && font?.Layout is not null ? (byte)(style.Shaping | TextShaping.FromLowercase) : style.Shaping
            };
        }

        internal bool MoveNext()
        {
            if (queuedAtom is { } atom)
            {
                Current = atom;
                // White space collapses across the edge of an inline box, so none follows the space before it.
                afterText = atom.Kind == GlyphKind.Atom;
                queuedAtom = null;
                return true;
            }
            if (queuedScalar >= 0)
            {
                Current = Resolve(queuedScalar, queuedStyle ?? queuedRun!.Style, queuedRun!.SourceOffset, options, resolved);
                afterText = true;
                queuedScalar = -1; queuedRun = null; queuedStyle = null;
                return true;
            }
            if (expandedSecond != 0)
            {
                Current = Resolve(expandedSecond, expandedThird != 0 && expandedLead is not null ? expandedLead : expandedStyle!, expandedRun!.SourceOffset, options, resolved);
                afterText = true;
                expandedSecond = expandedThird; expandedThird = 0;
                if (expandedSecond == 0) { expandedRun = null; expandedStyle = expandedLead = null; }
                return true;
            }
            var runs = paragraph.Runs;
            while (runIndex < runs.Count)
            {
                var run = runs[runIndex];
                if (!insideRun)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (run.IsBreak)
                    {
                        // HTML <br> starts a line even after an authored newline.
                        previousCarriageReturn = false;
                        pendingSpace = null;
                        afterText = false;
                        words.Reset();
                        runIndex++;
                        Current = new Glyph(10, run.Style, null, 0, run.SourceOffset);
                        return true;
                    }
                    if (run is InlineBoxRun boxRun)
                    {
                        // An inline box edge takes room but is no text: a collapsed space before it stays
                        // before it, and it neither ends a word nor starts the text after it.
                        var edges = boxRun.Box.Resolve(containingWidth);
                        // A right-to-left box starts at its right side.
                        var atStart = boxRun.IsStart && boxRun.Continuation ? 0
                            : boxRun.IsStart != boxRun.Box.Style.RightToLeft ? edges.Start : edges.End;
                        var edge = new Glyph(-(runIndex + 2), run.Style, null, atStart,
                            run.SourceOffset, boxRun.IsStart ? GlyphKind.BoxStart : GlyphKind.BoxEnd);
                        runIndex++;
                        if (pendingSpace.HasValue)
                        {
                            Current = pendingSpace.Value;
                            pendingSpace = null;
                            queuedAtom = edge;
                            return true;
                        }
                        Current = edge;
                        return true;
                    }
                    if (run is InlineImageRun or InlineBlockRun)
                    {
                        // An atomic inline: a collapsed space before it is kept, one after it
                        // collapses as after text, and it ends any ASCII word.
                        previousCarriageReturn = false;
                        words.Reset();
                        var outerWidth = run is InlineImageRun image
                            ? AtomGeometry(image.Image, containingWidth).MarginWidth
                            : InlineBlocks.OuterWidth((InlineBlockRun)run, containingWidth, options, resolved, cancellation);
                        var glyph = new Glyph(-(runIndex + 2), run.Style, null, outerWidth, run.SourceOffset, GlyphKind.Atom);
                        runIndex++;
                        if (pendingSpace.HasValue)
                        {
                            Current = pendingSpace.Value;
                            pendingSpace = null;
                            queuedAtom = glyph;
                            return true;
                        }
                        Current = glyph;
                        afterText = true;
                        return true;
                    }
                    insideRun = true; textIndex = 0;
                }
                while (textIndex < run.Text.Length)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (Rune.DecodeFromUtf16(run.Text.AsSpan(textIndex), out var rune, out var consumed) != OperationStatus.Done)
                        throw new FactsPdfException("FPDF1304", "Invalid UTF-16 text; unpaired surrogate.", run.SourceOffset);
                    textIndex += consumed;
                    var scalar = rune.Value;
                    if (run.Style.PreserveLineBreaks)
                    {
                        // HTML's CRLF segment break is one break even across
                        // differently styled spans; CR and FF also separate lines.
                        if (scalar == 10 && previousCarriageReturn)
                        {
                            previousCarriageReturn = false;
                            continue;
                        }
                        previousCarriageReturn = scalar == 13;
                        if (scalar is 10 or 13 or 12)
                        {
                            pendingSpace = null;
                            afterText = false;
                            words.Reset();
                            Current = new Glyph(10, run.Style, null, 0, run.SourceOffset);
                            return true;
                        }
                    }
                    // Preserving modes retain spaces and tabs; any other control character has no glyph here, so
                    // report a stable error before any PDF bytes replace the destination.
                    if (run.Style.PreserveSpaces && (scalar is < 32 and not 9 || scalar == 127))
                        throw new FactsPdfException("FPDF1305",
                            "Preformatted report text does not support control characters other than tab and newline.",
                            run.SourceOffset);
                    // Every character moves the word boundary state, transformed or not (UAX #29).
                    var startsWord = words.StartsWord(scalar);
                    var expansion = default(CaseMapped);
                    if (run.Style.Transform != TextTransform.None)
                    {
                        // Chrome's case conversion for the element's language; a few mappings expand
                        // to two or three scalars, emitted one after another.
                        expansion = UnicodeCaseMapping.Apply(run.Style.Transform, run.Style.CaseLanguage, scalar, startsWord,
                            run.Text, textIndex - consumed, textIndex, run.SourceOffset);
                        scalar = expansion.First;
                    }
                    var glyphStyle = run.Style;
                    TextStyle? leadingStyle = null;
                    if (run.Style.FontVariantCaps is not (FontVariantCaps.Normal or FontVariantCaps.TitlingCaps))
                    {
                        var transformed = expansion.Second != 0;
                        glyphStyle = CapsStyle(run, ref scalar, ref expansion);
                        // One letter drawn as several small capitals gets its letter spacing once, after the last.
                        if (!transformed && expansion.Second != 0 && glyphStyle.LetterSpacing != 0)
                            leadingStyle = glyphStyle with { LetterSpacing = 0 };
                    }
                    if (scalar <= 127 && HtmlTokens.Space((char)scalar))
                    {
                        if (run.Style.PreserveSpaces)
                        {
                            // Preserved spaces and tabs each keep a glyph and the authored style, even
                            // before or after a line break. A tab is a space glyph whose advance the
                            // line wrapper stretches to the next tab stop.
                            Current = Resolve(32, glyphStyle, run.SourceOffset, options, resolved);
                            if (scalar != 32) Current = Current with { Scalar = scalar };
                            afterText = true;
                            return true;
                        }
                        // Resolve at the original point even when a later
                        // break/end removes this space. Its font diagnostic
                        // and the first whitespace run's style are preserved.
                        if (afterText && !pendingSpace.HasValue)
                            pendingSpace = Resolve(32, glyphStyle, run.SourceOffset, options, resolved);
                    }
                    else
                    {
                        if (expansion.Second != 0)
                        {
                            expandedSecond = expansion.Second; expandedThird = expansion.Third; expandedRun = run;
                            expandedStyle = glyphStyle; expandedLead = leadingStyle;
                        }
                        if (pendingSpace.HasValue)
                        {
                            Current = pendingSpace.Value;
                            pendingSpace = null;
                            queuedScalar = scalar; queuedRun = run; queuedStyle = leadingStyle ?? glyphStyle;
                            return true;
                        }
                        Current = Resolve(scalar, leadingStyle ?? glyphStyle, run.SourceOffset, options, resolved);
                        afterText = true;
                        return true;
                    }
                }
                insideRun = false;
                runIndex++;
            }
            return false;
        }
    }

    // Zero width space, the joiners, the word joiner, the byte order mark and the variation selectors: nothing is
    // painted for them (a font need not have a glyph) and they advance nothing, as in Chrome.
    internal static bool IsInvisible(int scalar) => scalar is 0x00AD or 0x200B or 0x200C or 0x200D or 0x2060 or 0xFEFF
        or >= 0xFE00 and <= 0xFE0F or >= 0xE0100 and <= 0xE01EF;

    private static void CheckSimpleScalar(int scalar, int sourceOffset)
    {
        var category = Rune.GetUnicodeCategory(new Rune(scalar));
        var simpleRange = scalar is >= 32 and <= 0x052f or >= 0x1e00 and <= 0x1fff or >= 0x2000 and <= 0x2bff
            or >= 0x2e80 and <= 0x2fdf or >= 0x2ff0 and <= 0x2fff
            or >= 0x3000 and <= 0x33ff or >= 0x3400 and <= 0x9fff or >= 0xa000 and <= 0xa4cf or >= 0xac00 and <= 0xd7a3
            or >= 0xf900 and <= 0xfaff or >= 0xfe30 and <= 0xfe6f or >= 0xff00 and <= 0xffef
            or >= 0x05d0 and <= 0x05ea or >= 0x05f0 and <= 0x05f4 or 0x05be or 0x05c0 or 0x05c3
            or >= 0x0606 and <= 0x06ff or >= 0xfb50 and <= 0xfdff or >= 0xfe70 and <= 0xfefc
            or >= 0x1b000 and <= 0x1b2ff or >= 0x1f200 and <= 0x1f2ff or >= 0x20000 and <= 0x3347f;
        if (!simpleRange || category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark
            or UnicodeCategory.EnclosingMark or UnicodeCategory.Format or UnicodeCategory.Control
            or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.OtherNotAssigned)
            throw new FactsPdfException("FPDF1305", $"U+{scalar:X4} needs text processing outside this simple horizontal Unicode subset (shaping/bidi/sequence support is not implemented).", sourceOffset);
    }
    // The zero-width space a wbr element becomes; LineBreaker treats it as UAX #14 class ZW.
    internal const int WordBreakOpportunity = 0x200B;
}
