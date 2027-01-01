namespace FactsPDF;

/// <summary>
/// One list item's marker as laid out (CSS Lists 3 with Chrome's geometry). <paramref name="Text"/> is the
/// painted marker string ("1.", "a.", the string of a string type or ::marker content, without the trailing
/// spaces that end the marker box but paint nothing), or null for a symbol (disc, circle, square). The marker box ends where the item's border box starts
/// (outside) or where the item's first-line text starts (inside); <paramref name="Lead"/> is the distance
/// from that end back to where the marker is painted from: the text's advance rounded up to Chrome's
/// 1/64 px layout unit, or for a symbol outside, the symbol's offset from the box end (its size from the
/// font's whole-pixel ascent, as Blink's list marker draws it), and inside, the advance the symbol
/// takes on the line. <paramref name="Width"/> is the text advance or the symbol's side,
/// <paramref name="Rise"/> the symbol's top above the baseline. A marker that an item hangs on a line
/// inside a nested list (<paramref name="Deferred"/>) is placed from its own item's edge, carried in
/// <see cref="RightX"/>; <paramref name="Outer"/> chains a second marker on the same line.
/// </summary>
internal sealed record ListMarker(string? Text, TextStyle Style, double Width, int SourceOffset, ListMarkerKind Kind,
    bool Inside, double Lead, double Rise, BlockNode Item, bool Deferred = false, ListMarker? Outer = null)
{
    /// <summary>The x where a deferred marker's box ends (its item's border-box left), or NaN for the line's own item.</summary>
    internal double RightX { get; init; } = double.NaN;
}

/// <summary>A list item's ::marker as the cascade computed it: its text style, and its content evaluated
/// (null for normal, the empty string for none or an empty string).</summary>
internal sealed record MarkerOverride(TextStyle Style, string? Text);

// The predefined list-style-type values FactsPDF prints. The index is local to each list; li may override
// the inherited type without changing its siblings' counter positions.
internal static class ListMarkerTypes
{
    internal const int MaxOrdinal = 999_999;

    internal const string SupportedTypes =
        "disc, circle, square, decimal, decimal-leading-zero, lower/upper-alpha, lower/upper-latin, lower/upper-roman, lower-greek, " +
        "armenian, upper/lower-armenian, georgian, cjk-decimal, cjk-earthly-branch, cjk-heavenly-stem, hiragana, katakana, " +
        "hiragana-iroha, katakana-iroha, a string or none";

    /// <summary>Parses a compiled list-style-type value: a keyword, or a string written as a leading quote and its text.</summary>
    internal static ListMarkerKind Parse(string value, int offset) => value switch
    {
        _ when value.Length > 0 && value[0] == '"' => ListMarkerKind.String,
        "disc" => ListMarkerKind.Disc,
        "circle" => ListMarkerKind.Circle,
        "square" => ListMarkerKind.Square,
        "decimal" => ListMarkerKind.Decimal,
        "decimal-leading-zero" => ListMarkerKind.DecimalLeadingZero,
        "lower-alpha" or "lower-latin" => ListMarkerKind.LowerAlpha,
        "upper-alpha" or "upper-latin" => ListMarkerKind.UpperAlpha,
        "lower-roman" => ListMarkerKind.LowerRoman,
        "upper-roman" => ListMarkerKind.UpperRoman,
        "lower-greek" => ListMarkerKind.LowerGreek,
        "armenian" or "upper-armenian" => ListMarkerKind.Armenian,
        "lower-armenian" => ListMarkerKind.LowerArmenian,
        "georgian" => ListMarkerKind.Georgian,
        "cjk-decimal" => ListMarkerKind.CjkDecimal,
        "cjk-earthly-branch" => ListMarkerKind.CjkEarthlyBranch,
        "cjk-heavenly-stem" => ListMarkerKind.CjkHeavenlyStem,
        "hiragana" => ListMarkerKind.Hiragana,
        "katakana" => ListMarkerKind.Katakana,
        "hiragana-iroha" => ListMarkerKind.HiraganaIroha,
        "katakana-iroha" => ListMarkerKind.KatakanaIroha,
        "none" => ListMarkerKind.None,
        _ => throw new FactsPdfException("FPDF1202", $"list-style-type supports {SupportedTypes}.", offset)
    };

    // The HTML rendering section's presentational hints for the type attribute: ol[type="1"],
    // [type=a s], [type=A s], [type=i s], [type=I s] match case-sensitively; ul[type=disc i],
    // circle, square and none match ASCII case-insensitively; li takes both sets. Any other value
    // maps to nothing in a browser, so it fails rather than silently keeping the default marker.
    internal static ListMarkerKind TypeAttribute(string element, string value, int offset)
    {
        if (element != "ul")
        {
            switch (value)
            {
                case "1": return ListMarkerKind.Decimal;
                case "a": return ListMarkerKind.LowerAlpha;
                case "A": return ListMarkerKind.UpperAlpha;
                case "i": return ListMarkerKind.LowerRoman;
                case "I": return ListMarkerKind.UpperRoman;
            }
        }
        if (element != "ol")
        {
            if (value.Equals("disc", StringComparison.OrdinalIgnoreCase)) return ListMarkerKind.Disc;
            if (value.Equals("circle", StringComparison.OrdinalIgnoreCase)) return ListMarkerKind.Circle;
            if (value.Equals("square", StringComparison.OrdinalIgnoreCase)) return ListMarkerKind.Square;
            if (value.Equals("none", StringComparison.OrdinalIgnoreCase)) return ListMarkerKind.None;
        }
        throw new FactsPdfException("FPDF1103", element switch
        {
            "ol" => "ol type accepts only 1, a, A, i or I (case-sensitive).",
            "ul" => "ul type accepts only disc, circle, square or none.",
            _ => "li type accepts only 1, a, A, i, I (case-sensitive), disc, circle, square or none."
        }, offset);
    }

    /// <summary>The counter style a counter marker kind prints in, or null for a symbol, a string or none.</summary>
    internal static string? CounterStyle(ListMarkerKind kind) => kind switch
    {
        ListMarkerKind.Decimal => "decimal",
        ListMarkerKind.DecimalLeadingZero => "decimal-leading-zero",
        ListMarkerKind.LowerAlpha => "lower-alpha",
        ListMarkerKind.UpperAlpha => "upper-alpha",
        ListMarkerKind.LowerRoman => "lower-roman",
        ListMarkerKind.UpperRoman => "upper-roman",
        ListMarkerKind.LowerGreek => "lower-greek",
        ListMarkerKind.Armenian => "armenian",
        ListMarkerKind.LowerArmenian => "lower-armenian",
        ListMarkerKind.Georgian => "georgian",
        ListMarkerKind.CjkDecimal => "cjk-decimal",
        ListMarkerKind.CjkEarthlyBranch => "cjk-earthly-branch",
        ListMarkerKind.CjkHeavenlyStem => "cjk-heavenly-stem",
        ListMarkerKind.Hiragana => "hiragana",
        ListMarkerKind.Katakana => "katakana",
        ListMarkerKind.HiraganaIroha => "hiragana-iroha",
        ListMarkerKind.KatakanaIroha => "katakana-iroha",
        _ => null
    };

    /// <summary>
    /// The marker string of an item: the ordinal in the kind's counter style followed by the style's
    /// suffix ("3. ", "iv. ", "三、"), the string of a string type, or null for a symbol and none.
    /// </summary>
    internal static string? MarkerText(ListMarkerKind kind, int ordinal, int offset, string? markerString = null)
    {
        if (kind == ListMarkerKind.String) return markerString ?? "";
        if (CounterStyle(kind) is not { } style) return null;
        return CounterStyles.Format(ordinal, style, offset) + CounterStyles.Suffix(style);
    }
}

/// <summary>Per-layout marker metadata. Parsed trees remain reusable and unmodified.</summary>
internal sealed class ListLayout
{
    private const double PixelsPerPoint = 4d / 3;
    private readonly Dictionary<Paragraph, ListMarker> markers = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<BlockNode, IReadOnlyList<BlockChild>> children = new(ReferenceEqualityComparer.Instance);
    // Items whose marker hangs on a line inside a nested list, and their border-box left once laid out.
    private HashSet<BlockNode>? deferredItems;
    private Dictionary<BlockNode, double>? itemRights;

    internal ListMarker? Marker(Paragraph paragraph) =>
        markers.TryGetValue(paragraph, out var marker) ? deferredItems is null ? marker : Resolve(marker) : null;
    internal IReadOnlyList<BlockChild> Children(BlockNode node) => children.GetValueOrDefault(node) ?? node.Children;

    /// <summary>Records where a list item's border box starts, for a marker it hangs on a nested list's line.</summary>
    internal void EnterItem(BlockNode item, double borderLeft)
    {
        if (deferredItems is not null && deferredItems.Contains(item))
            (itemRights ??= new(ReferenceEqualityComparer.Instance))[item] = borderLeft;
    }

    private ListMarker Resolve(ListMarker marker)
    {
        var outer = marker.Outer is null ? null : Resolve(marker.Outer);
        if (!marker.Deferred && ReferenceEquals(outer, marker.Outer)) return marker;
        var right = marker.Deferred && itemRights is not null && itemRights.TryGetValue(marker.Item, out var x) ? x : marker.RightX;
        return marker with { Outer = outer, RightX = right };
    }

    // A second marker on a line (an outer item's marker on the first line of its nested list) goes after
    // the line's own one in the chain; the innermost item's marker is the line's own.
    private void Attach(Paragraph paragraph, ListMarker marker)
    {
        if (markers.TryGetValue(paragraph, out var existing)) markers[paragraph] = marker with { Outer = existing };
        else markers.Add(paragraph, marker);
    }

    internal static ListLayout? Prepare(DocumentRoot root, PdfOptions options, CancellationToken cancellation)
    {
        if (!root.HasLists) return null;
        var result = new ListLayout();
        var widths = new Dictionary<(FontRole Role, int Scalar), double>();
        var styles = new Dictionary<TextStyle, TextStyle>(ReferenceEqualityComparer.Instance);
        foreach (var child in Descendants(root.Children, cancellation))
        {
            if (child is not BlockNode list || list.Name is not ("ol" or "ul" or "menu")) continue;
            // Both forward and reverse sequence positions advance for every
            // direct li, including marker-free items. Nested lists compute
            // their own counters. The parsed tree remains immutable.
            // A display:flex, grid or block li is no longer a list item: it has no marker and does not count.
            var listItems = 0;
            for (var index = 0; index < list.Children.Count; index++)
                if (list.Children[index] is BlockNode li && li.Name == "li" && li.BoxStyle.IsListItem) listItems++;
            // The list-item counter before the first item: the ol start (or for reversed, one past the item
            // count) less one step. Each item steps it by one (minus one when reversed), or by its own
            // counter-increment of list-item, then counter-set of list-item and the value attribute set it.
            var reversed = list.ListReversed;
            long counter = reversed ? (list.ListStart ?? listItems) + 1L : (list.ListStart ?? 1) - 1L;
            for (var index = 0; index < list.Children.Count; index++)
            {
                cancellation.ThrowIfCancellationRequested();
                if (list.Children[index] is not BlockNode item || item.Name != "li") continue;
                if (!item.BoxStyle.IsListItem) continue;
                var ops = item.BoxStyle.Counters;
                var increment = ListItemValue(ops.Increment);
                var set = ListItemValue(ops.Set);
                if (reversed && (increment.HasValue || set.HasValue))
                    throw new FactsPdfException("FPDF1201",
                        "counter-increment or counter-set of list-item on an item of a reversed ol is not supported.", item.SourceOffset);
                counter += increment ?? (reversed ? -1 : 1);
                if (set.HasValue) counter = set.Value;
                if (item.ListValue.HasValue) counter = item.ListValue.Value;
                if (counter < -ListMarkerTypes.MaxOrdinal || counter > ListMarkerTypes.MaxOrdinal)
                    throw new FactsPdfException("FPDF1103",
                        "List numbering exceeds the supported range -999999..999999.", item.SourceOffset);
                var itemOrdinal = (int)counter;
                var kind = item.BoxStyle.MarkerKind;
                MarkerOverride? custom = null;
                root.MarkerStyles?.TryGetValue(item, out custom);
                string? text;
                if (custom?.Text is { } content) text = content;
                else
                {
                    // list-style:none suppresses painting only, never counting.
                    if (kind == ListMarkerKind.None) continue;
                    if (kind == ListMarkerKind.Disclosure)
                        throw new FactsPdfException("FPDF1201",
                            "The disclosure marker is supported only on a details summary.", item.SourceOffset);
                    text = ListMarkerTypes.MarkerText(kind, itemOrdinal, item.SourceOffset, item.BoxStyle.MarkerString?[1..]);
                }
                // An empty marker string generates no marker box (Chrome leaves the line as without one).
                if (text is { Length: 0 }) continue;
                var inside = item.BoxStyle.MarkerInside;
                var source = custom?.Style ?? item.Style;
                // Text decorations do not propagate to an outside marker, which is out of the item's lines.
                if (!inside && source.Decoration != TextDecoration.None) source = source with { Decoration = TextDecoration.None };
                var style = MarkerStyle(source, styles);
                ListMarker marker;
                if (text is not null)
                {
                    // The suffix's trailing space is part of the marker box but has no ink: the painted run is
                    // the text before it, so a marker run reads "1." as before.
                    var width = Ceil64(Measure(text, style, item.SourceOffset));
                    marker = new(text.TrimEnd(' '), style, width, item.SourceOffset, kind, inside, width, 0, item);
                }
                else
                {
                    // Blink's symbol marker: a square of (ascent * 2/3 + 1) / 2 whole pixels whose top is
                    // 3 * (ascent - ascent * 2/3) / 2 pixels below the marker's ascent line, set ascent * 2/3
                    // + 7 pixels left of the item's border box outside, and at the line start inside, where it
                    // takes its size plus one pixel plus one em (in 1/64 px units, rounded down).
                    var pixels = style.FontSize * PixelsPerPoint;
                    var ascent = (int)AscentPixels(style, item.SourceOffset);
                    var twoThirds = ascent * 2 / 3;
                    var side = (twoThirds + 1) / 2;
                    var top = 3 * (ascent - twoThirds) / 2;
                    var lead = inside ? Floor64(side + 1 + pixels) : (twoThirds + 7) / PixelsPerPoint;
                    marker = new(null, style, side / PixelsPerPoint, item.SourceOffset, kind, inside, lead,
                        (ascent - top) / PixelsPerPoint, item);
                }
                Paragraph? paragraph = null;
                if (inside)
                {
                    // An inside marker belongs to the item's own first inline
                    // paragraph, never to a block child's independent box.
                    // A leading block gets a separate marker-only line.
                    if (item.Children.Count > 0 &&
                        item.Children[0] is Paragraph { IsAnonymous: true } direct)
                        paragraph = direct;
                    else if (item.Children.Count > 0 && item.Children[0] is TableNode leading)
                        throw StartsWithTable(leading);
                }
                else
                {
                    // As in Chrome the marker passes over blocks without a line (a rule) to the first line
                    // after them, and into a nested list that starts the item, whose first line it shares.
                    var rule = false;
                    var nested = false;
                    foreach (var descendant in Descendants(item.Children, cancellation))
                    {
                        if (descendant is BlockNode { Name: "ol" or "ul" or "menu" }) nested = true;
                        if (descendant is TableNode leading) throw StartsWithTable(leading);
                        // The lines of a flex or grid container (and of a fieldset with a legend, which is laid
                        // out as one) are laid out apart from the item, so its marker would be lost.
                        if (descendant is BlockNode { BoxStyle.HasItems: true } items)
                            throw new FactsPdfException("FPDF1201",
                                "A list item with a marker cannot start with a flex or grid container or a fieldset with a legend: a browser sets its marker beside a line inside it. Put text before it or use list-style:none.",
                                items.SourceOffset);
                        if (descendant is Paragraph leaf) { paragraph = leaf; break; }
                        if (descendant is BlockNode { Name: "hr" }) rule = true;
                    }
                    // With no line at all Chrome sets the marker at the item's top beside the rule and
                    // makes the item as tall as the taller of the two, which a marker line before the
                    // rule would not reproduce.
                    if (paragraph is null && rule)
                        throw new FactsPdfException("FPDF1201",
                            "A list item with a marker that holds a rule and no text is not supported: Chrome places its marker beside the rule. Add text or use list-style:none.",
                            item.SourceOffset);
                    if (paragraph is not null && nested)
                    {
                        marker = marker with { Deferred = true };
                        (result.deferredItems ??= new(ReferenceEqualityComparer.Instance)).Add(item);
                    }
                }
                if (paragraph is null)
                {
                    paragraph = new Paragraph(item.Style, item.SourceOffset) { IsAnonymous = true };
                    var view = new List<BlockChild>(item.Children.Count + 1) { paragraph };
                    // An index loop: AddRange over the child list would box its enumerator.
                    for (var i = 0; i < item.Children.Count; i++) view.Add(item.Children[i]);
                    result.children.Add(item, view);
                }
                result.Attach(paragraph, marker);
            }
        }
        return result;

        double AscentPixels(TextStyle style, int offset)
        {
            var fonts = FontRoles.Chain(options, FontRoles.Role(style), offset);
            var pixels = style.FontSize * PixelsPerPoint;
            return FontVerticalMetrics.Round(fonts.Count == 0 ? 0.8 * pixels : fonts[0].VerticalMetrics(options.ChromePlatform, pixels).Ascent);
        }

        double Measure(string text, TextStyle style, int offset)
        {
            // ::marker has text-transform:none in Chrome's user-agent sheet, so the generated string is
            // painted as it is. TextLines paints the same glyphs with the inherited letter-spacing (Tc)
            // after every character, the suffix's space included, so the measure adds it as well.
            var role = FontRoles.Role(style);
            var fonts = FontRoles.Chain(options, role, offset);
            var total = 0d;
            for (var i = 0; i < text.Length; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                int scalar = text[i];
                if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                    scalar = char.ConvertToUtf32(text[i], text[++i]);
                if (!widths.TryGetValue((role, scalar), out var width))
                {
                    if (fonts.Count == 0) width = 600;
                    else
                    {
                        PdfFont? chosen = null; ushort glyph = 0;
                        foreach (var font in fonts)
                        {
                            glyph = font.GlyphFor(scalar);
                            if (glyph != 0) { chosen = font; break; }
                        }
                        if (chosen is null)
                            throw new FactsPdfException("FPDF1504", $"No supplied {FontRoles.Name(role)} font contains list marker U+{scalar:X4}.", offset);
                        width = chosen.Width1000(glyph);
                    }
                    widths.Add((role, scalar), width);
                }
                total += width * style.FontSize / 1000 + style.LetterSpacing + (scalar == 32 ? style.WordSpacing : 0);
            }
            // The marker is drawn by TextLines, which kerns and ligates it (Chrome kerns "T." in a marker too).
            if (fonts.Count > 0 && fonts[0].Layout is not null && text.EnumerateRunes().All(rune => fonts[0].GlyphFor(rune.Value) != 0))
                total += TextShaping.AdvanceChange(fonts[0], style, text);
            return total;
        }
    }

    // The marker's text style: the item's (or its ::marker's) with the user-agent ::marker rules Chrome
    // applies, text-transform:none and white-space:pre (spaces kept, no wrap), and no first-line indent.
    private static TextStyle MarkerStyle(TextStyle source, Dictionary<TextStyle, TextStyle> cache)
    {
        if (cache.TryGetValue(source, out var style)) return style;
        style = source with { Transform = TextTransform.None, FirstLineIndent = default, PreserveSpaces = true, NoWrap = true };
        cache.Add(source, style);
        return style;
    }

    private static int? ListItemValue(CounterOp[]? ops)
    {
        if (ops is null) return null;
        int? value = null;
        foreach (var op in ops) if (op.Name == "list-item") value = (value ?? 0) + op.Value;
        return value;
    }

    // Chrome's layout unit is 1/64 px: a marker's inline size is its text advance rounded up to one, and
    // an inside symbol's advance is rounded down.
    internal static double Ceil64(double points) => Math.Ceiling(points * PixelsPerPoint * 64 - 1e-6) / 64 / PixelsPerPoint;
    private static double Floor64(double pixels) => Math.Floor(pixels * 64 + 1e-6) / 64 / PixelsPerPoint;

    // A browser aligns the marker of a list item that starts with a block in a way that is not modelled.
    private static FactsPdfException StartsWithTable(TableNode table) => new("FPDF1201",
        "A list item with a marker cannot start with a table: a browser aligns its marker with the table's first row in a way FactsPDF does not model. Put text before the table or use list-style:none.",
        table.SourceOffset);

    private static IEnumerable<BlockChild> Descendants(IReadOnlyList<BlockChild> children, CancellationToken cancellation)
    {
        var stack = new Stack<(IReadOnlyList<BlockChild> Children, int Index)>();
        stack.Push((children, 0));
        while (stack.Count > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            var frame = stack.Pop();
            if (frame.Index == frame.Children.Count) continue;
            var child = frame.Children[frame.Index];
            stack.Push((frame.Children, frame.Index + 1));
            yield return child;
            if (child is BlockNode node) stack.Push((node.Children, 0));
        }
    }
}
