using System.Globalization;
using System.Text;

namespace FactsPDF;

internal sealed record ListMarker(string? Text, TextStyle Style, double Width, int SourceOffset, ListMarkerKind Kind, bool Inside = false);

// Explicit bounded CSS marker kinds. No generated content, counter CSS, or
// network/font inference. The index is local to each list; li may override the
// inherited type without changing its siblings' counter positions.
internal static class ListMarkerTypes
{
    internal const int MaxOrdinal = 999_999;

    internal static ListMarkerKind Parse(string value, int offset) => value switch
    {
        "disc" => ListMarkerKind.Disc,
        "circle" => ListMarkerKind.Circle,
        "square" => ListMarkerKind.Square,
        "decimal" => ListMarkerKind.Decimal,
        "lower-alpha" => ListMarkerKind.LowerAlpha,
        "upper-alpha" => ListMarkerKind.UpperAlpha,
        "lower-roman" => ListMarkerKind.LowerRoman,
        "upper-roman" => ListMarkerKind.UpperRoman,
        "none" => ListMarkerKind.None,
        _ => throw new FactsPdfException("FPDF1202",
            "list-style-type supports disc, circle, square, decimal, lower/upper-alpha, lower/upper-roman or none.", offset)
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

    internal static string? MarkerText(ListMarkerKind kind, int ordinal, int offset)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ordinal);
        return kind switch
        {
            ListMarkerKind.Disc or ListMarkerKind.Circle or ListMarkerKind.Square or ListMarkerKind.None => null,
            ListMarkerKind.Decimal => ordinal.ToString(CultureInfo.InvariantCulture) + ".",
            ListMarkerKind.LowerAlpha => Alphabetic(ordinal, false) + ".",
            ListMarkerKind.UpperAlpha => Alphabetic(ordinal, true) + ".",
            ListMarkerKind.LowerRoman => Roman(ordinal, offset).ToLowerInvariant() + ".",
            ListMarkerKind.UpperRoman => Roman(ordinal, offset) + ".",
            _ => throw new InvalidOperationException("Unknown list marker.")
        };
    }

    private static string Alphabetic(int ordinal, bool upper)
    {
        var chars = new StringBuilder(8);
        while (ordinal > 0)
        {
            ordinal--;
            chars.Insert(0, (char)((upper ? 'A' : 'a') + ordinal % 26));
            ordinal /= 26;
        }
        return chars.ToString();
    }

    private static string Roman(int ordinal, int offset)
    {
        // The classic Roman subset is unambiguous only for 1..3999.
        if (ordinal > 3999)
            throw new FactsPdfException("FPDF1202",
                "Roman list marker exceeds the supported 1..3999 range.", offset);
        var result = new StringBuilder(16);
        foreach (var (value, label) in new (int Value, string Label)[]
        {
            (1000, "M"), (900, "CM"), (500, "D"), (400, "CD"),
            (100, "C"), (90, "XC"), (50, "L"), (40, "XL"),
            (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I")
        })
        {
            while (ordinal >= value)
            {
                result.Append(label);
                ordinal -= value;
            }
        }
        return result.ToString();
    }
}

/// <summary>Per-layout marker metadata. Parsed trees remain reusable and unmodified.</summary>
internal sealed class ListLayout
{
    private readonly Dictionary<Paragraph, ListMarker> markers = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<BlockNode, IReadOnlyList<BlockChild>> children = new(ReferenceEqualityComparer.Instance);

    internal ListMarker? Marker(Paragraph paragraph) => markers.GetValueOrDefault(paragraph);
    internal IReadOnlyList<BlockChild> Children(BlockNode node) => children.GetValueOrDefault(node) ?? node.Children;

    internal static ListLayout? Prepare(DocumentRoot root, PdfOptions options, CancellationToken cancellation)
    {
        if (!root.HasLists) return null;
        var result = new ListLayout();
        var widths = new Dictionary<(FontRole Role, int Scalar), double>();
        foreach (var child in Descendants(root.Children, cancellation))
        {
            if (child is not BlockNode list || list.Name is not ("ol" or "ul" or "menu")) continue;
            // Both forward and reverse sequence positions advance for every
            // direct li, including marker-free items. Nested lists compute
            // their own counters. The parsed tree remains immutable.
            // A display:flex or grid li is no longer a list item: it has no marker and does not count.
            var listItems = 0;
            for (var index = 0; index < list.Children.Count; index++)
                if (!((BlockNode)list.Children[index]).BoxStyle.HasItems) listItems++;
            long ordinal = list.ListStart ?? (list.ListReversed ? listItems : 1);
            for (var index = 0; index < list.Children.Count; index++)
            {
                cancellation.ThrowIfCancellationRequested();
                var item = (BlockNode)list.Children[index];
                if (item.BoxStyle.HasItems) continue;
                if (item.ListValue.HasValue) ordinal = item.ListValue.Value;
                if (ordinal < 1 || ordinal > ListMarkerTypes.MaxOrdinal)
                    throw new FactsPdfException("FPDF1103",
                        "Ordered-list numbering exceeds the supported positive range.", item.SourceOffset);
                var itemOrdinal = (int)ordinal;
                ordinal += list.ListReversed ? -1 : 1;
                var kind = item.BoxStyle.MarkerKind;
                // list-style:none suppresses painting only, never counting.
                if (kind == ListMarkerKind.None) continue;
                var text = ListMarkerTypes.MarkerText(kind, itemOrdinal, item.SourceOffset);
                var width = text is null ? 0.3 * item.Style.FontSize : Measure(text, item.Style, item.SourceOffset);
                Paragraph? paragraph = null;
                if (item.BoxStyle.MarkerInside)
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
                    // Preserve the legacy outside-marker attachment and bytes. As in Chrome the marker
                    // passes over blocks without a line (a rule) to the first line after them.
                    var rule = false;
                    foreach (var descendant in Descendants(item.Children, cancellation))
                    {
                        if (descendant is BlockNode { Name: "ol" or "ul" or "menu" }) break;
                        if (descendant is TableNode leading) throw StartsWithTable(leading);
                        if (descendant is Paragraph leaf) { paragraph = leaf; break; }
                        if (descendant is BlockNode { Name: "hr" }) rule = true;
                    }
                    // With no line at all Chrome sets the marker at the item's top beside the rule and
                    // makes the item as tall as the taller of the two, which a marker line before the
                    // rule would not reproduce.
                    if (paragraph is null && rule)
                        throw new FactsPdfException("FPDF1201",
                            "A list item with a marker that holds a rule and no text before a nested list is not supported: Chrome places its marker beside the rule. Add text or use list-style:none.",
                            item.SourceOffset);
                }
                if (paragraph is null)
                {
                    paragraph = new Paragraph(item.Style, item.SourceOffset) { IsAnonymous = true };
                    var view = new List<BlockChild>(item.Children.Count + 1) { paragraph };
                    // An index loop: AddRange over the child list would box its enumerator.
                    for (var i = 0; i < item.Children.Count; i++) view.Add(item.Children[i]);
                    result.children.Add(item, view);
                }
                result.markers.Add(paragraph, new(text, item.Style, width, item.SourceOffset, kind, item.BoxStyle.MarkerInside));
            }
        }
        return result;

        double Measure(string text, TextStyle style, int offset)
        {
            // TextLines.Wrap applies ASCII-only text-transform before glyph
            // resolution. Measure those *same rendered glyphs*: otherwise
            // lower-alpha + text-transform:uppercase can reserve the narrow
            // advance of 'a.' then overflow when painting the wider 'A.'.
            // Marker strings are generated ASCII only, so invariant casing
            // is exactly the renderer's supported transformation subset.
            var paintedText = style.Transform switch
            {
                TextTransform.Uppercase => text.ToUpperInvariant(),
                TextTransform.Lowercase => text.ToLowerInvariant(),
                // Generated marker labels begin with ASCII letters or digits;
                // capitalize must measure the same first-letter glyph that
                // TextLines.Wrap will paint (not the narrow original 'i'/'a').
                TextTransform.Capitalize when text[0] is >= 'a' and <= 'z' =>
                    char.ToUpperInvariant(text[0]) + text[1..],
                _ => text
            };
            var role = FontRoles.Role(style);
            var fonts = FontRoles.Chain(options, role, offset);
            var total = 0d;
            foreach (var scalar in paintedText)
            {
                cancellation.ThrowIfCancellationRequested();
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
                            throw new FactsPdfException("FPDF1504", $"No supplied {FontRoles.Name(role)} font contains list marker U+{(int)scalar:X4}.", offset);
                        width = chosen.Width1000(glyph);
                    }
                    widths.Add((role, scalar), width);
                }
                // Text markers are later rendered by TextLines using Tc;
                // the allocated list gutter must measure the same advance or
                // inherited tracking can move the marker into the item text.
                total += width * style.FontSize / 1000 + style.LetterSpacing;
            }
            // The marker is drawn by TextLines, which kerns and ligates it (Chrome kerns "T." in a marker too).
            if (fonts.Count > 0 && fonts[0].Layout is not null && paintedText.EnumerateRunes().All(rune => fonts[0].GlyphFor(rune.Value) != 0))
                total += TextShaping.AdvanceChange(fonts[0], style, paintedText);
            return total;
        }
    }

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
