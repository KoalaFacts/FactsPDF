using System.Globalization;
using System.Text;
using FactsPDF.CssSyntax;

namespace FactsPDF;

/// <summary>
/// The page context of CSS Paged Media, compiled from every <c>@page</c> rule (top level or inside
/// <c>@media print</c>/<c>all</c>): <c>size</c>, <c>margin</c> and its longhands, and the 16 top,
/// bottom, left, right and corner page-margin boxes with <c>content</c> strings, <c>counter(page)</c>, <c>counter(pages)</c>
/// and text styles. The rules cascade by importance and source order like element rules. They resolve
/// against the writer's options once the document is read (the page context inherits from the html
/// element), and the margin boxes render through the structured page furniture.
/// </summary>
internal sealed class CssPageRules
{
    private const double Tolerance = 0.000001;
    private static readonly double Millimetre = 72d / 25.4d;
    private static readonly string[] BoxNames =
    [
        "top-left", "top-center", "top-right", "bottom-left", "bottom-center", "bottom-right",
        "top-left-corner", "top-right-corner", "bottom-left-corner", "bottom-right-corner",
        "left-top", "left-middle", "left-bottom", "right-top", "right-middle", "right-bottom",
    ];

    private readonly record struct Cascaded<T>(T Value, bool Important, int Order, int Offset);
    // Width and Height are set together by lengths or a keyword; Landscape by an orientation keyword.
    private readonly record struct PageSize(bool Auto, double? Width, double? Height, bool? Landscape);
    private sealed class MarginBox
    {
        // A null template is content:none (or normal), which generates no box.
        internal Cascaded<string?>? Content;
        internal readonly List<CssDeclaration> Styles = [];
    }

    private Cascaded<PageSize>? size;
    // Top, right, bottom, left.
    private readonly CssDeclaration?[] margins = new CssDeclaration?[4];
    private readonly CssDeclaration?[] paddings = new CssDeclaration?[4];
    private CssDeclaration? background;
    private CssDeclaration? outlineStyle;
    // The six margin boxes of each page selector: @page, :first, :left and :right (Selector). A page's
    // box cascades over the selectors that match it by importance, then specificity (:first above
    // :left/:right above none, CSS Paged Media 3 section 4.2), then source order.
    private readonly MarginBox?[][] boxes =
        [new MarginBox?[BoxNames.Length], new MarginBox?[BoxNames.Length], new MarginBox?[BoxNames.Length], new MarginBox?[BoxNames.Length]];
    private const int Base = 0, First = 1, Left = 2, Right = 3;
    private static readonly int[] Specificity = [0, 2, 1, 1];
    // The text properties each selector sets on the page itself, which its margin boxes inherit.
    private readonly List<CssDeclaration>?[] contexts = new List<CssDeclaration>?[4];

    /// <summary>What a declaration with var() compiles to with the custom properties of the html element, given the font sizes of the parent, the box itself and the html element.</summary>
    internal required Func<CssDeclaration, double, double, double, CssDeclaration[]> Substitute { get; init; }

    /// <summary>The style with the fonts of a winning font-family declaration, or of the parent style without one.</summary>
    internal required Func<TextStyle, TextStyle, TextStyle, CssDeclaration?, TextStyle> ResolveFamily { get; init; }

    private static bool TextProperty(string name) =>
        name is "color" or "font" or "font-size" or "font-weight" or "font-style" or "font-family" or "line-height";

    /// <summary>Whether any page-margin box was declared.</summary>
    internal bool HasMarginBoxes => Array.Exists(boxes, set => Array.Exists(set, box => box is not null));
    /// <summary>Whether a rule sets the page size or a margin, which changes the page area.</summary>
    internal bool ChangesPageArea => size is not null || Array.Exists(margins, m => m is not null) || Array.Exists(paddings, m => m is not null);

    private static bool SingleInherit(CssDeclarationNode declaration)
    {
        var found = false;
        foreach (var component in declaration.Values)
        {
            if (component is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) continue;
            if (found || component is not CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } word }
                || !word.Value.Equals("inherit", StringComparison.OrdinalIgnoreCase)) return false;
            found = true;
        }
        return found;
    }

    private static bool Wins(bool important, int order, bool currentImportant, int currentOrder)
        => important != currentImportant ? important : order >= currentOrder;

    internal void Add(CssAtRuleNode rule, CssBudget budget)
    {
        if (rule.Contents is null)
            throw new FactsPdfException("FPDF1204", "@page needs a declaration block.", rule.Span.Start);
        // Chrome 158 inserts no blank page for left/right breaks (they break like page), so a :blank
        // rule never matches a printed page: it is validated and kept nowhere.
        var selector = Selector(rule.Prelude, rule.Span.Start);
        var marginNodes = new List<CssDeclarationNode>();
        var paddingNodes = new List<CssDeclarationNode>();
        foreach (var content in rule.Contents)
        {
            budget.Token.ThrowIfCancellationRequested();
            try
            {
                switch (content)
                {
                    case CssDeclarationNode declaration:
                        var name = declaration.Name.ToLowerInvariant();
                        var geometry = name is "size" or "margin" or "margin-top" or "margin-right" or "margin-bottom" or "margin-left"
                    or "margin-block" or "margin-inline" or "margin-block-start" or "margin-block-end"
                    or "margin-inline-start" or "margin-inline-end"
                    or "padding" or "padding-top" or "padding-right" or "padding-bottom" or "padding-left"
                    or "padding-block" or "padding-inline" or "padding-block-start" or "padding-block-end"
                    or "padding-inline-start" or "padding-inline-end";
                        if (selector < 0 && geometry) break;
                        if (selector != Base && geometry)
                            throw new FactsPdfException("FPDF1204",
                                $"'{declaration.Name}' in a page selector rule (:first, :left, :right, :blank) would give pages different geometries, which is not supported; set the page size and margins in @page without a selector.",
                                declaration.Span.Start);
                        if (name == "size")
                        {
                            if (CssVariables.ContainsVar(declaration.Values))
                                throw new FactsPdfException("FPDF1202", "CSS var() is not supported in @page declarations.", declaration.Span.Start);
                            var order = budget.Declaration(declaration.Span.Start);
                            var value = ParseSize(declaration);
                            if (size is not { } current || Wins(declaration.Important, order, current.Important, current.Order))
                                size = new(value, declaration.Important, order, declaration.Span.Start);
                        }
                        else if (name is "margin" or "margin-top" or "margin-right" or "margin-bottom" or "margin-left"
                            or "margin-block" or "margin-inline" or "margin-block-start" or "margin-block-end"
                            or "margin-inline-start" or "margin-inline-end")
                        {
                            if (CssVariables.ContainsVar(declaration.Values))
                                throw new FactsPdfException("FPDF1202", "CSS var() is not supported in @page declarations.", declaration.Span.Start);
                            // Chrome ignores inherit on page margin descriptors: an earlier rule keeps winning.
                            if (!SingleInherit(declaration)) marginNodes.Add(declaration);
                        }
                        else if (name is "padding" or "padding-top" or "padding-right" or "padding-bottom" or "padding-left"
                            or "padding-block" or "padding-inline" or "padding-block-start" or "padding-block-end"
                            or "padding-inline-start" or "padding-inline-end")
                        {
                            if (CssVariables.ContainsVar(declaration.Values))
                                throw new FactsPdfException("FPDF1202", "CSS var() is not supported in @page declarations.", declaration.Span.Start);
                            if (!SingleInherit(declaration)) paddingNodes.Add(declaration);
                        }
                        else if (name == "outline-style")
                        {
                            if (selector != Base)
                                throw new FactsPdfException("FPDF1204",
                                    "'outline-style' in a page selector rule would give pages different outlines, which is not supported; set it in @page without a selector.",
                                    declaration.Span.Start);
                            var order = budget.Declaration(declaration.Span.Start);
                            var compiled = CssSyntaxAdapter.CompileKnownDeclarations([declaration], budget);
                            var style = compiled.FirstOrDefault(d => d.Property == CssProperty.OutlineStyle)
                                ?? throw new FactsPdfException("FPDF1202", "@page outline-style needs a line style.", declaration.Span.Start);
                            if (outlineStyle is not { } current || Wins(style.Important, order, current.Important, current.Order))
                                outlineStyle = style;
                        }
                        else if (name == "background-color")
                        {
                            if (selector != Base)
                                throw new FactsPdfException("FPDF1204",
                                    "'background-color' in a page selector rule would give pages different backgrounds, which is not supported; set it in @page without a selector.",
                                    declaration.Span.Start);
                            var order = budget.Declaration(declaration.Span.Start);
                            var compiled = CssSyntaxAdapter.CompileKnownDeclarations([declaration], budget);
                            var colour = compiled.FirstOrDefault(d => d.Property == CssProperty.BackgroundColor)
                                ?? throw new FactsPdfException("FPDF1202", "@page background-color needs a colour.", declaration.Span.Start);
                            if (background is not { } current || Wins(colour.Important, order, current.Important, current.Order))
                                background = colour;
                        }
                        else if (TextProperty(name))
                        {
                            var compiled = CssSyntaxAdapter.CompileKnownDeclarations([declaration], budget);
                            if (selector >= 0) (contexts[selector] ??= []).AddRange(compiled);
                        }
                        else
                            throw new FactsPdfException("FPDF1201",
                                $"CSS property '{declaration.Name}' is not supported in @page; only size, margins, paddings, background-color, color, line-height and the font properties are.",
                                declaration.Span.Start);
                        break;
                    case CssAtRuleNode box:
                        AddBox(box, budget, selector);
                        break;
                    default:
                        throw new FactsPdfException("FPDF1204",
                            "@page contains only declarations and page-margin boxes.", content.Span.Start);
                }
            }
            catch (FactsPdfException error) when (Skips(error, content, budget)) { budget.Warnings!.Add(error, skipped: true); }
        }
        foreach (var declaration in CssSyntaxAdapter.CompileKnownDeclarations(marginNodes, budget))
        {
            var side = declaration.Property switch
            {
                CssProperty.MarginTop => 0, CssProperty.MarginRight => 1,
                CssProperty.MarginBottom => 2, CssProperty.MarginLeft => 3,
                _ => throw new InvalidOperationException("Unexpected @page margin property.")
            };
            if (margins[side] is not { } current || Wins(declaration.Important, declaration.Order, current.Important, current.Order))
                margins[side] = declaration;
        }
        foreach (var declaration in CssSyntaxAdapter.CompileKnownDeclarations(paddingNodes, budget))
        {
            var side = declaration.Property switch
            {
                CssProperty.PaddingTop => 0, CssProperty.PaddingRight => 1,
                CssProperty.PaddingBottom => 2, CssProperty.PaddingLeft => 3,
                _ => throw new InvalidOperationException("Unexpected @page padding property.")
            };
            if (paddings[side] is not { } current || Wins(declaration.Important, declaration.Order, current.Important, current.Order))
                paddings[side] = declaration;
        }
    }

    // none | :first | :left | :right | :blank (-1, never printed). Page names are not supported.
    private static int Selector(IReadOnlyList<CssSyntaxComponent> prelude, int offset)
    {
        var values = Values(prelude);
        if (values.Count == 0) return Base;
        var colon = -1;
        for (var i = 0; i < prelude.Count && colon < 0; i++)
            if (prelude[i] is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) colon = i;
        // The pseudo-class name follows its colon directly.
        if (values.Count == 2 && values[0] is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Colon }
            && values[1] is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } pseudo }
            && colon + 1 < prelude.Count && ReferenceEquals(prelude[colon + 1], values[1]))
        {
            switch (pseudo.Value.ToLowerInvariant())
            {
                case "first": return First;
                case "left": return Left;
                case "right": return Right;
                case "blank": return -1;
            }
        }
        throw new FactsPdfException("FPDF1204",
            "Named pages (@page name, the page property) and page selectors other than one of :first, :left, :right and :blank are not supported.",
            offset);
    }

    private void AddBox(CssAtRuleNode box, CssBudget budget, int selector)
    {
        var name = box.Name.ToLowerInvariant();
        var index = Array.IndexOf(BoxNames, name);
        if (index < 0)
            throw new FactsPdfException("FPDF1204", $"@{box.Name} is not supported inside @page.", box.Span.Start);
        if (box.Contents is null || HasPrelude(box.Prelude))
            throw new FactsPdfException("FPDF1204", $"@{name} needs a declaration block and no prelude.", box.Span.Start);
        // A :blank box is validated into a throwaway box.
        var target = selector < 0 ? new MarginBox() : (boxes[selector][index] ??= new());
        var styles = new List<CssDeclarationNode>();
        foreach (var content in box.Contents)
        {
            budget.Token.ThrowIfCancellationRequested();
            try
            {
                if (content is not CssDeclarationNode declaration)
                    throw new FactsPdfException("FPDF1204", "A page-margin box contains only declarations.", content.Span.Start);
                var property = declaration.Name.ToLowerInvariant();
                if (property == "content")
                {
                    if (CssVariables.ContainsVar(declaration.Values))
                        throw new FactsPdfException("FPDF1202", "CSS var() is not supported in @page margin-box declarations.", declaration.Span.Start);
                    var order = budget.Declaration(declaration.Span.Start);
                    // element() names a running element of CSS Generated Content for Paged Media, which Chrome
                    // does not implement: the declaration is invalid there and the box keeps its other content.
                    if (budget.Warnings is { } warnings && RunningElement(declaration))
                    {
                        warnings.Add(InvalidContent(declaration.Span.Start));
                        continue;
                    }
                    var template = ParseContent(declaration);
                    if (target.Content is not { } current || Wins(declaration.Important, order, current.Important, current.Order))
                        target.Content = new(template, declaration.Important, order, declaration.Span.Start);
                }
                else if (TextProperty(property)) styles.Add(declaration);
                else
                    throw new FactsPdfException("FPDF1201",
                        $"CSS property '{declaration.Name}' is not supported in a page-margin box; only content, color, line-height and the font properties are.",
                        declaration.Span.Start);
            }
            catch (FactsPdfException error) when (Skips(error, content, budget)) { budget.Warnings!.Add(error, skipped: true); }
        }
        target.Styles.AddRange(CssSyntaxAdapter.CompileKnownDeclarations(styles, budget));
    }

    // With PdfOptions.SkipUnsupported a declaration that is not implemented is left out of its @page rule or margin box.
    private static bool Skips(FactsPdfException error, object content, CssBudget budget)
        => budget.SkipUnsupported && content is CssDeclarationNode && error.Code is "FPDF1201" or "FPDF1202" or "FPDF1204";

    private static bool HasPrelude(IReadOnlyList<CssSyntaxComponent> prelude)
    {
        foreach (var component in prelude)
            if (component is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) return true;
        return false;
    }

    private static List<CssSyntaxComponent> Values(IReadOnlyList<CssSyntaxComponent> values)
    {
        var result = new List<CssSyntaxComponent>(values.Count);
        foreach (var value in values)
            if (value is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) result.Add(value);
        return result;
    }

    // auto | <length>{1,2} | <page-size> || [ portrait | landscape ]
    private static PageSize ParseSize(CssDeclarationNode declaration)
    {
        var offset = declaration.Span.Start;
        var values = Values(declaration.Values);
        var tokens = new List<CssSyntaxToken>(values.Count);
        foreach (var value in values)
            if (value is CssTokenComponent { Token: var token }) tokens.Add(token);
            else throw InvalidSize(offset);
        if (tokens.Count is < 1 or > 2) throw InvalidSize(offset);
        if (tokens.TrueForAll(t => t.Kind == CssSyntaxTokenKind.Ident))
        {
            if (tokens.Count == 1 && tokens[0].Value.Equals("auto", StringComparison.OrdinalIgnoreCase))
                return new(true, null, null, null);
            (double Width, double Height)? keyword = null; bool? landscape = null;
            foreach (var token in tokens)
            {
                var word = token.Value.ToLowerInvariant();
                if (word is "portrait" or "landscape" && landscape is null) landscape = word == "landscape";
                else if (keyword is null && PageSizeKeyword(word) is { } paper) keyword = paper;
                else throw InvalidSize(offset);
            }
            return new(false, keyword?.Width, keyword?.Height, landscape);
        }
        var lengths = new double[tokens.Count];
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Kind != CssSyntaxTokenKind.Dimension || token.Unit is null
                || token.Unit.ToLowerInvariant() is not ("pt" or "px" or "mm" or "cm" or "in" or "pc" or "q")
                || !CssBoxValues.TryLength(token.Value + token.Unit.ToLowerInvariant(), out var length, out _))
                throw new FactsPdfException("FPDF1202",
                    "@page size lengths need pt, px, mm, cm, in, pc or q; a length cannot be combined with a page-size keyword or orientation.",
                    offset);
            if (!double.IsFinite(length.Value) || length.Value is < 72 or > 14_400)
                throw new FactsPdfException("FPDF1202", "@page size sides must be from 72 to 14400 points.", offset);
            lengths[i] = length.Value;
        }
        return new(false, lengths[0], lengths[^1], null);
    }

    private static FactsPdfException InvalidSize(int offset) => new("FPDF1202",
        "@page size takes auto, one or two lengths, or a page-size keyword (A5, A4, A3, B5, B4, JIS-B5, JIS-B4, letter, legal, ledger) with or without portrait or landscape.",
        offset);

    // Portrait sizes in points. A4 and letter are the writer's own A4() and Letter() sizes, so a
    // matching writer page size and CSS keyword agree exactly.
    private static (double Width, double Height)? PageSizeKeyword(string word) => word switch
    {
        "a5" => (148 * Millimetre, 210 * Millimetre),
        "a4" => (595.28, 841.89),
        "a3" => (297 * Millimetre, 420 * Millimetre),
        "b5" => (176 * Millimetre, 250 * Millimetre),
        "b4" => (250 * Millimetre, 353 * Millimetre),
        "jis-b5" => (182 * Millimetre, 257 * Millimetre),
        "jis-b4" => (257 * Millimetre, 364 * Millimetre),
        "letter" => (612, 792),
        "legal" => (612, 1008),
        "ledger" => (792, 1224),
        _ => null
    };

    private static bool RunningElement(CssDeclarationNode declaration)
    {
        foreach (var value in Values(declaration.Values))
            if (value is CssFunctionComponent function && function.Name.Equals("element", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    // none | normal | [ <string> | counter(page) | counter(pages) ]+, as a page furniture template.
    private static string? ParseContent(CssDeclarationNode declaration)
    {
        var offset = declaration.Span.Start;
        var values = Values(declaration.Values);
        if (values.Count == 1 && values[0] is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } keyword }
            && keyword.Value.ToLowerInvariant() is "none" or "normal")
            return null;
        if (values.Count == 0) throw InvalidContent(offset);
        var template = new StringBuilder();
        foreach (var value in values)
        {
            switch (value)
            {
                case CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.String } text }:
                    foreach (var c in text.Value) template.Append(c is '{' or '}' ? new string(c, 2) : c.ToString());
                    break;
                case CssFunctionComponent function when function.Name.Equals("counter", StringComparison.OrdinalIgnoreCase):
                    template.Append(Counter(function, offset));
                    break;
                default:
                    throw InvalidContent(offset);
            }
        }
        return template.ToString();
    }

    // counter(page) and counter(pages) in decimal. A document counter in a page-margin box reads 0 in
    // Chrome (measured: body{counter-reset:chap 4} and content:counter(chap) prints "0"), because the
    // page context has no element counters.
    private static string Counter(CssFunctionComponent function, int offset)
    {
        var arguments = Values(function.Values);
        if (arguments.Count is not (1 or 3)
            || arguments[0] is not CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } name }
            || arguments.Count == 3 && (arguments[1] is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Comma }
                || arguments[2] is not CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } style }
                || !style.Value.Equals("decimal", StringComparison.OrdinalIgnoreCase)))
            throw new FactsPdfException("FPDF1202",
                "Page-margin counters support only the decimal style.", offset);
        return name.Value switch { "page" => "{page}", "pages" => "{pages}", _ => "0" };
    }

    private static FactsPdfException InvalidContent(int offset) => new("FPDF1202",
        "Page-margin content supports none, normal, strings, counter(page) and counter(pages).", offset);

    /// <summary>
    /// The writer's options with this page context applied. The page context inherits from the
    /// html element (<paramref name="rootStyle"/>), or from the writer's initial text without one.
    /// A CSS value the writer also set explicitly must agree with it (FPDF1206), and margin boxes
    /// cannot be combined with writer page furniture, page numbers or header/footer text.
    /// </summary>
    internal PdfOptions Apply(PdfOptions options, TextStyle? rootStyle, BoxStyle? rootBox = null, bool geometryOnly = false)
    {
        var initial = new TextStyle(options.FontSize, 1.2, new Rgb(0, 0, 0), TextAlignment.Left);
        var root = rootStyle ?? initial;
        // Lengths in em refer to the page's own font size, once the html element is known.
        var context = geometryOnly ? root : PageContext([Base], root, initial);

        var (width, height) = (options.PageWidth, options.PageHeight);
        if (size is { Value.Auto: false } declared)
        {
            var value = declared.Value;
            var (w, h) = value.Width is { } fixedWidth ? (fixedWidth, value.Height!.Value) : (width, height);
            if (value.Landscape == true && w < h || value.Landscape == false && w > h) (w, h) = (h, w);
            if (options.PageSizeExplicit && (Math.Abs(w - width) > Tolerance || Math.Abs(h - height) > Tolerance))
                throw new FactsPdfException("FPDF1206", string.Create(CultureInfo.InvariantCulture,
                    $"@page size {w:0.###} x {h:0.###}pt conflicts with the writer's page size {width:0.###} x {height:0.###}pt; set the page size in one place."),
                    declared.Offset);
            (width, height) = (w, h);
        }

        var sides = new double[4];
        for (var i = 0; i < sides.Length; i++)
        {
            sides[i] = options.Margin;
            if (!SetsMargin(i)) continue;
            var declaration = margins[i]!;
            if (!CssBoxValues.TryLength(declaration.Value, out var length, out _, context.FontSize, allowRem: true,
                    context.FontSize, allowEm: true) || length.IsPercent || !double.IsFinite(length.Value) || length.Value < 0)
                throw new FactsPdfException("FPDF1202",
                    "@page margins need a nonnegative length in pt, px, mm, cm, in, pc, q, em or rem.", declaration.Offset);
            if (options.MarginExplicit && Math.Abs(length.Value - options.Margin) > Tolerance)
                throw new FactsPdfException("FPDF1206", string.Create(CultureInfo.InvariantCulture,
                    $"@page {declaration.Name} {length.Value:0.###}pt conflicts with the writer's margin {options.Margin:0.###}pt; set the margins in one place."),
                    declaration.Offset);
            sides[i] = length.Value;
        }
        if (sides[0] + sides[2] >= height || sides[1] + sides[3] >= width)
            throw new FactsPdfException("FPDF1202", "@page margins leave no page area.",
                margins.FirstOrDefault(m => m is not null)?.Offset ?? size?.Offset ?? -1);
        var pad = new double[4];
        for (var i = 0; i < pad.Length; i++)
        {
            if (paddings[i] is not { } declaredPadding) continue;
            if (!CssBoxValues.TryLength(declaredPadding.Value, out var length, out _, context.FontSize, allowRem: true,
                    context.FontSize, allowEm: true) || length.IsPercent || !double.IsFinite(length.Value) || length.Value < 0)
                throw new FactsPdfException("FPDF1202",
                    "@page padding needs a nonnegative length in pt, px, mm, cm, in, pc, q, em or rem.", declaredPadding.Offset);
            pad[i] = length.Value;
        }
        if (pad[0] + pad[2] >= height || pad[1] + pad[3] >= width)
            throw new FactsPdfException("FPDF1202", "@page padding leaves no page area.",
                paddings.FirstOrDefault(m => m is not null)?.Offset ?? size?.Offset ?? -1);
        if (pad.Any(v => v > 0) && (HasMarginBoxes || options.PageFurniture is not null || options.PageNumbers
            || options.HeaderText is not null || options.FooterText is not null))
            throw new FactsPdfException("FPDF1201",
                "@page padding cannot be combined with page margin boxes or writer page furniture; keep page padding on plain pages.",
                paddings.FirstOrDefault(m => m is not null)?.Offset ?? -1);
        for (var i = 0; i < sides.Length; i++) sides[i] += pad[i];
        if (sides[0] + sides[2] >= height || sides[1] + sides[3] >= width)
            throw new FactsPdfException("FPDF1202", "@page padding leaves no page area.",
                paddings.FirstOrDefault(m => m is not null)?.Offset ?? size?.Offset ?? -1);
        var uniform = sides[0] == sides[1] && sides[1] == sides[2] && sides[2] == sides[3];
        Rgb? pageBackground = null;
        if (background is { Value: var backgroundValue } declaredBackground)
        {
            pageBackground = backgroundValue switch
            {
                "inherit" => rootBox?.BackgroundColor,
                "initial" or "unset" or "revert" or "revert-layer" => null,
                "currentcolor" => rootStyle?.Color ?? new Rgb(0, 0, 0),
                _ => InlineCss.Color(backgroundValue, declaredBackground.Offset)
            };
        }
        var pageOutlineAuto = false;
        if (outlineStyle is { Value: var pageOutlineValue })
        {
            if (pageOutlineValue == "auto") pageOutlineAuto = true;
            else if (pageOutlineValue is not ("none" or "inherit" or "initial" or "unset" or "revert" or "revert-layer"))
                throw new FactsPdfException("FPDF1202",
                    "@page outline-style supports auto (Chrome's focus ring), none and CSS-wide keywords.", outlineStyle.Offset);
        }
        options = options with
        {
            PageWidth = width,
            PageHeight = height,
            Margin = uniform ? sides[0] : options.Margin,
            SideMargins = uniform ? null : new PageMargins(sides[0], sides[1], sides[2], sides[3]),
            PageBackground = pageBackground,
            PageOutlineAuto = pageOutlineAuto,
        };

        if (geometryOnly) return options;
        // Page 1 is a right page (left-to-right progression), so it takes @page, :right and :first;
        // later pages alternate left and right.
        var firstBoxOffset = -1;
        var rightPages = Regions([Base, Right], root, initial, ref firstBoxOffset);
        var leftPages = HasSelector(Left) || HasSelector(Right) ? Regions([Base, Left], root, initial, ref firstBoxOffset) : null;
        var firstPage = HasSelector(First) ? Regions([Base, Right, First], root, initial, ref firstBoxOffset) : null;
        if (firstBoxOffset < 0) return options;
        if (options.PageFurniture is not null || options.PageNumbers || options.HeaderText is not null || options.FooterText is not null)
            throw new FactsPdfException("FPDF1206",
                "@page margin boxes cannot be combined with writer page furniture, page numbers or header/footer text; use one of them.",
                firstBoxOffset);
        return options with
        {
            PageFurniture = new() { Default = rightPages, FirstPage = firstPage, LeftPages = leftPages }
        };
    }

    private bool SetsMargin(int side) =>
        margins[side] is { Value: not ("initial" or "unset" or "inherit" or "revert" or "revert-layer") };

    // CSS resolution uses the authored geometry. The used print area snaps before layout.
    internal PdfOptions SnapContentArea(PdfOptions page)
        => SnapContentArea(page, SetsMargin(3) || SetsMargin(1), SetsMargin(0) || SetsMargin(2));

    /// <summary>Snaps the axes that <see cref="SnapContentArea(PdfOptions)"/> left alone: the margins no @page rule set.</summary>
    internal static PdfOptions SnapRemainingArea(CssPageRules? rules, PdfOptions page)
        => SnapContentArea(page, rules is null || !(rules.SetsMargin(3) || rules.SetsMargin(1)),
            rules is null || !(rules.SetsMargin(0) || rules.SetsMargin(2)));

    /// <summary>
    /// Rounds the height between the vertical margins no @page rule set up to whole CSS pixels, as Chrome does: a line
    /// that ends in that last fraction stays on the page. The top margin stays where the caller put it.
    /// </summary>
    internal static PdfOptions GrowRemainingHeight(CssPageRules? rules, PdfOptions page)
    {
        if (rules is not null && (rules.SetsMargin(0) || rules.SetsMargin(2))) return page;
        var snapped = SnapContentArea(page, horizontal: false, vertical: true);
        var height = snapped.ContentHeight - page.ContentHeight;
        return height <= Tolerance ? page : page with
        {
            AreaRounding = (page.AreaRounding.Width, height),
            SideMargins = new PageMargins(page.MarginTop, page.MarginRight, page.MarginBottom - height, page.MarginLeft)
        };
    }

    private static PdfOptions SnapContentArea(PdfOptions page, bool horizontal, bool vertical)
    {
        var (left, right) = (page.MarginLeft, page.MarginRight);
        var (top, bottom) = (page.MarginTop, page.MarginBottom);
        var (extraWidth, extraHeight) = page.AreaRounding;
        // A right-to-left root starts at the right: that margin is the whole one, and the area grows to the left.
        if (horizontal && page.RightToLeft) (right, left, extraWidth) = SnapPageAxis(page.PageWidth, right, left);
        else if (horizontal) (left, right, extraWidth) = SnapPageAxis(page.PageWidth, left, right);
        if (vertical) (top, bottom, extraHeight) = SnapPageAxis(page.PageHeight, top, bottom);
        page = page with
        {
            AreaRounding = (extraWidth, extraHeight),
            AreaShift = (page.AreaShift.Left + Math.Max(0, left - page.MarginLeft), page.AreaShift.Top + Math.Max(0, top - page.MarginTop))
        };
        if ((left, right, top, bottom) == (page.MarginLeft, page.MarginRight, page.MarginTop, page.MarginBottom)) return page;
        return left == right && right == top && top == bottom
            ? page with { Margin = left, SideMargins = null }
            : page with { SideMargins = new PageMargins(top, right, bottom, left) };
    }

    private static (double Start, double End, double Rounding) SnapPageAxis(double paper, double start, double end)
    {
        // Chromium places the page area at the nearest whole CSS pixel and rounds its span up. The span is
        // the paper less the margins in whole 1/64 pixels: A4 less 12mm twice is 703.01px, not 702.99px.
        // Keep the physical PDF page at its requested size and clip the area at its trailing edge.
        const double PointsPerPixel = 0.75;
        var origin = Math.Round(start / PointsPerPixel, MidpointRounding.AwayFromZero) * PointsPerPixel;
        if (origin >= paper) return (start, end, 0);
        var span = paper / PointsPerPixel - LayoutUnits(start) - LayoutUnits(end);
        var areaPixels = Math.Max(1, Math.Ceiling(span - Tolerance));
        // With margins near zero the area reaches past the paper by less than a pixel, and the margin left is negative.
        var trailing = paper - origin - areaPixels * PointsPerPixel;
        return (origin, trailing, Math.Max(0, (areaPixels - span) * PointsPerPixel));

        static double LayoutUnits(double margin) => Math.Floor(margin / PointsPerPixel * 64 + Tolerance) / 64;
    }

    private static bool Beats(Cascaded<string?> candidate, int specificity, Cascaded<string?> current, int currentSpecificity)
        => candidate.Important != current.Important ? candidate.Important
            : specificity != currentSpecificity ? specificity > currentSpecificity : candidate.Order >= current.Order;

    private bool HasSelector(int selector) => contexts[selector] is not null || Array.Exists(boxes[selector], box => box is not null);

    // The six boxes of a page the given selectors match, each cascaded over those selectors.
    private PdfPageFurnitureRegions Regions(int[] selectors, TextStyle root, TextStyle initial, ref int firstBoxOffset)
    {
        var context = PageContext(selectors, root, initial);
        var texts = new PdfPageText?[BoxNames.Length];
        for (var i = 0; i < texts.Length; i++)
        {
            Cascaded<string?>? content = null; var contentSpecificity = -1;
            List<(CssDeclaration Declaration, int Specificity)>? styles = null;
            foreach (var selector in selectors)
            {
                if (boxes[selector][i] is not { } candidate) continue;
                var specificity = Specificity[selector];
                if (candidate.Content is { } own && (content is not { } current
                        || Beats(own, specificity, current, contentSpecificity)))
                {
                    content = own; contentSpecificity = specificity;
                }
                foreach (var declaration in candidate.Styles) (styles ??= []).Add((declaration, specificity));
            }
            if (content is not { Value: { } template } winner) continue;
            if (firstBoxOffset < 0) firstBoxOffset = winner.Offset;
            texts[i] = Text(i, template, winner.Offset, styles, context, initial, root.FontSize);
        }
        return new()
        {
            HeaderLeft = texts[0], HeaderCenter = texts[1], HeaderRight = texts[2],
            FooterLeft = texts[3], FooterCenter = texts[4], FooterRight = texts[5],
            TopLeftCorner = texts[6], TopRightCorner = texts[7],
            BottomLeftCorner = texts[8], BottomRightCorner = texts[9],
            LeftTop = texts[10], LeftMiddle = texts[11], LeftBottom = texts[12],
            RightTop = texts[13], RightMiddle = texts[14], RightBottom = texts[15],
        };
    }

    private PdfPageText Text(int index, string template, int offset, List<(CssDeclaration Declaration, int Specificity)>? styles,
        TextStyle context, TextStyle initial, double rootFontSize)
    {
        if (template.Length > 1024)
            throw new FactsPdfException("FPDF1001", $"@{BoxNames[index]} content exceeds 1024 UTF-16 units.", offset);
        var style = styles is null ? context : Cascade(styles, context, initial, rootFontSize);
        if (!(style.FontSize is > 0 and <= InlineCss.MaxFontSize))
            throw new FactsPdfException("FPDF1202", "Page-margin font-size must be a positive size.", offset);
        // A margin box inherits these from the html element, and drawing the text without them would look different.
        if (style.Transform != TextTransform.None || style.FontVariantCaps != FontVariantCaps.Normal || style.TextShadows is { Length: > 0 }
            || style.TextStrokeWidth > 0 || style.Emphasis is not null || style.Visibility != TextVisibility.Visible)
            throw new FactsPdfException("FPDF1201",
                "Page-margin boxes inherit text-transform, font-variant-caps, text-shadow, text-stroke, text-emphasis and visibility from the html element, which they do not support; set these on the body.",
                offset);
        return new PdfPageText
        {
            Template = template,
            FontSize = style.FontSize,
            Color = new(Channel(style.Color.R), Channel(style.Color.G), Channel(style.Color.B)),
            Bold = style.Bold,
            Italic = style.Italic,
            Style = new TextStyle(style.FontSize, style.LineHeight, style.Color, TextAlignment.Left)
            {
                AbsoluteLineHeight = style.AbsoluteLineHeight, Weight = style.Weight, Slant = style.Slant, Stretch = style.Stretch,
                Families = style.Families, FontSynthesis = style.FontSynthesis, Shaping = style.Shaping,
                LetterSpacing = style.LetterSpacing, WordSpacing = style.WordSpacing, TextFillColor = style.TextFillColor,
            },
        };
    }

    // The text style of a page these selectors match: the html element's, with what the @page rules set on the page.
    private TextStyle PageContext(int[] selectors, TextStyle root, TextStyle initial)
    {
        List<(CssDeclaration Declaration, int Specificity)>? styles = null;
        foreach (var selector in selectors)
            foreach (var declaration in contexts[selector] ?? []) (styles ??= []).Add((declaration, Specificity[selector]));
        return styles is null ? root : Cascade(styles, root, initial, root.FontSize);
    }

    private TextStyle Cascade(List<(CssDeclaration Declaration, int Specificity)> styles, TextStyle parent, TextStyle initial, double rootFontSize)
    {
        var ordered = styles.OrderBy(d => d.Declaration.Important).ThenBy(d => d.Specificity).ThenBy(d => d.Declaration.Order).Select(d => d.Declaration).ToList();
        // The font size first: em in the other properties refers to it, em in the size itself to the parent's.
        var size = parent with { };
        foreach (var declaration in Compiled(parent.FontSize))
            if (declaration.Property == CssProperty.FontSize) size = Applied(size, declaration);
        var style = size;
        CssDeclaration? family = null;
        foreach (var declaration in Compiled(size.FontSize))
            if (declaration.Property == CssProperty.FontFamily) family = Inherited(declaration);
            else if (declaration.Property != CssProperty.FontSize) style = Applied(style, declaration);
        return ResolveFamily(style, parent, initial, family);

        IEnumerable<CssDeclaration> Compiled(double fontSize) => ordered.SelectMany(declaration => declaration.Property == CssProperty.Pending
            ? Substitute(declaration, parent.FontSize, fontSize, rootFontSize) : [declaration]);
        TextStyle Applied(TextStyle current, CssDeclaration declaration) =>
            CssDeclarations.Apply(current, parent, initial, Inherited(declaration), paragraph: false, rootFontSize);
        // Every one of these properties is inherited, so revert (rolling the author origin back) takes the parent's value, like inherit.
        static CssDeclaration Inherited(CssDeclaration declaration) => declaration.Value is "revert" or "revert-layer"
            ? CssDeclaration.Create(declaration.Property, declaration.Name, "inherit", declaration.Important, declaration.Order, declaration.Offset)
            : declaration;
    }

    private static byte Channel(double value) => (byte)Math.Clamp(Math.Round(value * 255), 0, 255);
}
