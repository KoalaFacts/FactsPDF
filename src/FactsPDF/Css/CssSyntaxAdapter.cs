using System.Globalization;
using FactsPDF.CssSyntax;

namespace FactsPDF;

/// <summary>Strict semantic bridge: a syntactically valid CSS construct need not be renderable.</summary>
internal static class CssSyntaxAdapter
{
    private static readonly string[] DecorationLineOrder = ["underline", "line-through", "overline"];

    // Shared, never written: the box and border shorthands index these instead of building a
    // side or edge array per declaration.
    private static readonly CssProperty[] PaddingSides =
        [CssProperty.PaddingTop, CssProperty.PaddingRight, CssProperty.PaddingBottom, CssProperty.PaddingLeft];
    private static readonly CssProperty[] BorderWidthSides =
        [CssProperty.BorderTopWidth, CssProperty.BorderRightWidth, CssProperty.BorderBottomWidth, CssProperty.BorderLeftWidth];
    private static readonly CssProperty[] BorderStyleSides =
        [CssProperty.BorderTopStyle, CssProperty.BorderRightStyle, CssProperty.BorderBottomStyle, CssProperty.BorderLeftStyle];
    private static readonly CssProperty[] BorderColorSides =
        [CssProperty.BorderTopColor, CssProperty.BorderRightColor, CssProperty.BorderBottomColor, CssProperty.BorderLeftColor];
    private static readonly int[] TopEdge = [0], RightEdge = [1], BottomEdge = [2], LeftEdge = [3];
    private static readonly int[] InlineEdges = [3, 1], BlockEdges = [0, 2], AllEdges = [0, 1, 2, 3];

    private static readonly TextStyle ValidationStyle =
        new(12, TextStyle.NormalLineHeight, new(0, 0, 0), TextAlignment.Left);

    internal static void ThrowIfRecovered(CssSyntaxResult result)
    {
        if (result.Diagnostics.Count > 0)
        {
            var diagnostic = result.Diagnostics[0];
            throw new FactsPdfException("FPDF1203", diagnostic.Message, diagnostic.Span.Start);
        }
    }

    internal static void EnforceStrictUnclosedComments(string css, int baseOffset)
    {
        var quote = '\0';
        for (var i = 0; i < css.Length;)
        {
            if (quote != '\0')
            {
                if (css[i] == '\\' && i + 1 < css.Length) { i += 2; continue; }
                if (css[i] == quote) quote = '\0';
                i++; continue;
            }
            if (css[i] is '\'' or '"') { quote = css[i++]; continue; }
            if (css[i] == '/' && i + 1 < css.Length && css[i + 1] == '*')
            {
                var end = css.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0)
                    throw new FactsPdfException("FPDF1203", "Unterminated CSS comment.", baseOffset + i);
                i = end + 2; continue;
            }
            i++;
        }
    }

    // hostSelectors are the selectors of the rule that holds the declarations, hostElement the
    // element whose style attribute holds them; a table-part display value is checked against them.
    // In non-strict mode (budget.Warnings set, recover true) a declaration that is invalid per the
    // CSS specifications is dropped as a browser drops it, and the error strict mode throws becomes a
    // warning; a value holding a bad string, bad URL or unmatched closer is dropped silently, since
    // its syntax error was already reported. Values after var() substitution pass recover false:
    // the cascade decides what an invalid substitution means.
    internal static CssDeclaration[] CompileKnownDeclarations(
        IReadOnlyList<CssDeclarationNode> nodes, CssBudget budget,
        CssSelector[]? hostSelectors = null, string? hostElement = null, int fixedOrder = 0, bool recover = true,
        List<FactsPdfException>? refused = null)
    {
        // One pooled scratch list per thread: shorthands expand into several declarations
        // (`border` into twelve), so a list sized to the nodes grew by doubling per declaration
        // block; the result is still one exact-size array. Taken out of its slot while in use.
        var output = pooledDeclarations ?? new List<CssDeclaration>(16);
        pooledDeclarations = null;
        var warnings = recover ? budget.Warnings : null;
        // An index loop: foreach over the IReadOnlyList would box an array enumerator per call.
        for (var n = 0; n < nodes.Count; n++)
        {
            var node = nodes[n];
            budget.Token.ThrowIfCancellationRequested();
            if (warnings is not null && CssSpecValidity.HasInvalidTokens(node.Values)) continue;
            var mark = output.Count;
            try
            {
                // A custom property (--name, case-sensitive) holds any value; only its var() syntax and
                // CSS-wide keyword are checked here. The cascade resolves it for each element.
                if (CssVariables.IsCustomPropertyName(node.Name))
                {
                    CssVariables.ValidateReferences(node.Values);
                    var keyword = CssVariables.Keyword(node.Values);
                    var values = node.Values as CssSyntaxComponent[] ?? [.. node.Values];
                    budget.UsesVariables = true;
                    output.Add(CssDeclaration.Create(CssProperty.Custom, node.Name, CssVariables.Text(values), node.Important,
                        budget.Declaration(node.Span.Start), node.Span.Start, new CssCustomValue(values, keyword)));
                    budget.CustomProperty(node.Name, node.Span.Start);
                    continue;
                }
                var originalName = node.Name.ToLowerInvariant();
                // Legacy print stylesheets use page-break-before/after:always.
                // Normalize only these known aliases into the existing cascade
                // slots; page/auto retain the same actual layout semantics.
                var legacyPageBreak = originalName is "page-break-before" or "page-break-after";
                var name = CanonicalName(originalName);
                // The -webkit-box-* properties place the children of a display:-webkit-box box only, which is
                // never laid out here (that display value fails unless a later one replaces it).
                if (name is "-webkit-box-align" or "-webkit-box-direction" or "-webkit-box-flex" or "-webkit-box-flex-group"
                    or "-webkit-box-lines" or "-webkit-box-ordinal-group" or "-webkit-box-orient" or "-webkit-box-pack")
                    continue;
                // all: a CSS-wide keyword for every property FactsPDF models, at the position of the
                // declaration in the cascade (everything else is at its initial value already, and
                // direction and unicode-bidi are not reset by all).
                if (name == "all")
                {
                    CompileAll(node, budget, fixedOrder, output);
                    continue;
                }
                if (name == "tab-size" && !CssVariables.ContainsVar(node.Values) && !CssMath.Contains(node.Values)
                    && !(node.Values.Count == 1 && node.Values[0] is CssTokenComponent { Token: var tabToken }
                    && (tabToken.Kind is CssSyntaxTokenKind.Number or CssSyntaxTokenKind.Dimension
                        || tabToken.Kind == CssSyntaxTokenKind.Ident && Wide(tabToken.Value.ToLowerInvariant()))))
                    throw new FactsPdfException("FPDF1202", "tab-size supports only a non-negative number or length.", node.Span.Start);
                // Fail unsupported properties first even when the value contains
                // functions or multiple tokens.
                var initialOnly = InitialOnlyValue(name);
                var property = initialOnly is null && !IsInteractionOnly(name) && name != "font" ? Property(name, node.Span.Start) : default;
                // A supported property whose value holds var() can be checked only after substitution,
                // for each element it applies to (CSS Custom Properties: valid at parse time when the
                // var() syntax is). It keeps one cascade order for every declaration it expands into.
                if (name == "color-scheme" && CssVariables.ContainsVar(node.Values))
                    throw new FactsPdfException("FPDF1202", "var() in color-scheme is not supported: the scheme decides the canvas before any element is computed.", node.Span.Start);
                // A var() value is noted as if it were a colour or none: what it resolves to is known only per element.
                if (name is "appearance" or "accent-color" && CssVariables.ContainsVar(node.Values))
                    NoteFormLook(name, node, budget, hostSelectors, hostElement);
                if (CssVariables.ContainsVar(node.Values))
                {
                    CssVariables.ValidateReferences(node.Values);
                    if (name is "counter-reset" or "counter-increment" or "counter-set") budget.UsesCounters = true;
                    budget.UsesVariables = true;
                    output.Add(CssDeclaration.Create(CssProperty.Pending, name, CssVariables.Text(node.Values), node.Important,
                        budget.Declaration(node.Span.Start), node.Span.Start, new CssPendingValue(node, hostSelectors, hostElement is not null)));
                    continue;
                }
                // env(name, fallback): desktop print has no safe-area or viewport-segment environment
                // values, so Chrome uses the fallback. Substitute it before length/colour validation.
                if (HasEnv(node.Values)) node = SubstituteEnv(node);
                // font-variant: the supported subset maps onto font-variant-caps; common-ligatures is
                // the shaping default and normal resets caps. Other font-variant features fail explicitly.
                if (name == "font-variant")
                {
                    var words = new List<string>();
                    var badVariant = false;
                    foreach (var component in node.Values)
                    {
                        if (component is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) continue;
                        if (component is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } variant })
                            words.Add(variant.Value.ToLowerInvariant());
                        else { badVariant = true; break; }
                    }
                    string? caps = null;
                    var valid = !badVariant && words.Count > 0;
                    foreach (var word in words)
                    {
                        if (word is "small-caps" or "all-small-caps" or "petite-caps" or "all-petite-caps" or "unicase" or "titling-caps")
                        {
                            if (caps is not null) { valid = false; break; }
                            caps = word;
                        }
                        else if (word == "common-ligatures") continue;
                        else if (word is "normal" or "inherit" or "initial" or "unset" or "revert" or "revert-layer")
                        {
                            if (words.Count != 1) { valid = false; break; }
                            caps = word;
                        }
                        else { valid = false; break; }
                    }
                    if (!valid) throw new FactsPdfException("FPDF1202",
                        "font-variant supports normal, inherit, initial, unset, revert, revert-layer, common-ligatures and the font-variant-caps keywords.", node.Span.Start);
                    if (caps == "revert-layer") budget.UsesRevertLayer = true;
                    output.Add(CssDeclaration.Create(CssProperty.FontVariantCaps, name, caps ?? "normal", node.Important,
                        fixedOrder != 0 ? fixedOrder : budget.Declaration(node.Span.Start), node.Span.Start));
                    continue;
                }
                // Properties the report renderer does not implement, declared at the one value it
                // already lays out (position: static, float: none, opacity: 1, ...): the declaration
                // changes nothing, so it is validated and dropped. Every other value, including any
                // function such as rotate() or url(), fails with a message naming the one value.
                if (initialOnly is not null)
                {
                    ValidateInitialOnly(name, initialOnly, node);
                    continue;
                }
                // Interaction-only properties (cursor, pointer-events, user-select, resize) change
                // how a screen reacts to a pointer, never what is painted, and print-color-adjust
                // only lets a printer drop colours, which this renderer never does; text-rendering and
                // the font-smoothing switches only steer a screen rasteriser; so every keyword
                // value is validated and dropped and any other value fails with FPDF1202.
                if (IsInteractionOnly(name))
                {
                    ValidateInteractionOnly(name, node);
                    if (name == "color-scheme") NoteColorScheme(node, budget, hostSelectors, hostElement);
                    if (name is "appearance" or "accent-color") NoteFormLook(name, node, budget, hostSelectors, hostElement);
                    // Chrome does not know the -moz- spelling, which only Firefox read.
                    if (name == "appearance" && !node.Name.StartsWith("-moz-", StringComparison.OrdinalIgnoreCase)
                        && FirstIdent(node)?.ToLowerInvariant() is { } appearance and not "base"
                        && ReachesControl(accent: false, hostSelectors, hostElement))
                    {
                        if (appearance == "revert-layer") budget.UsesRevertLayer = true;
                        output.Add(CssDeclaration.Create(CssProperty.Appearance, name, appearance, node.Important,
                            fixedOrder != 0 ? fixedOrder : budget.Declaration(node.Span.Start), node.Span.Start));
                    }
                    // resize shows only as a textarea's grip, so it cascades where it can reach one.
                    if (name == "resize" && FirstIdent(node) is { } resize && (hostElement is not null
                            ? hostElement.Equals("textarea", StringComparison.OrdinalIgnoreCase)
                            : hostSelectors is not null && Array.Exists(hostSelectors, selector => selector.Rightmost.Type is null or "*"
                                || selector.Rightmost.Type.Equals("textarea", StringComparison.OrdinalIgnoreCase))))
                    {
                        if (resize == "revert-layer") budget.UsesRevertLayer = true;
                        output.Add(CssDeclaration.Create(CssProperty.Resize, name, resize, node.Important,
                            fixedOrder != 0 ? fixedOrder : budget.Declaration(node.Span.Start), node.Span.Start));
                    }
                    // quotes picks the marks q elements and open-quote/close-quote content insert: it cascades.
                    if (name == "quotes")
                    {
                        var quotes = QuotesValue(node);
                        if (quotes == "revert-layer") budget.UsesRevertLayer = true;
                        output.Add(CssDeclaration.Create(CssProperty.Quotes, name, quotes, node.Important,
                            fixedOrder != 0 ? fixedOrder : budget.Declaration(node.Span.Start), node.Span.Start));
                    }
                    // An animation shows its time-zero keyframe state, so its longhands cascade (CssAnimations).
                    if (CssAnimations.IsCarried(name))
                        foreach (var (target, longhand, value) in CssAnimations.Expand(node, name))
                        {
                            if (value == "revert-layer") budget.UsesRevertLayer = true;
                            output.Add(CssDeclaration.Create(target, longhand, value, node.Important,
                                budget.Declaration(node.Span.Start), node.Span.Start));
                        }
                    continue;
                }
                // A math function (calc(), min(), max(), clamp()) or a viewport length resolves against the
                // element's font sizes and the page area, so the declaration is compiled per element once
                // those are known, like a var() declaration. The expression is checked now.
                if (CssMath.Contains(node.Values, name))
                {
                    // A viewport length is the same number of points for the size and the line height, so
                    // the shorthand resolves it like any longhand; a math function would need the parent's
                    // font for the size and the element's own for the line height.
                    if (name == "font" && node.Values.Any(CssMath.IsMathFunction))
                        throw new FactsPdfException("FPDF1202",
                            "Math functions are not supported inside the font shorthand; write font-size and line-height separately.", node.Span.Start);
                    CssMath.ValidatePreview(node.Values, name);
                    if (name is "counter-reset" or "counter-increment" or "counter-set") budget.UsesCounters = true;
                    budget.UsesVariables = true;
                    output.Add(CssDeclaration.Create(CssProperty.Pending, name, CssVariables.Text(node.Values), node.Important,
                        budget.Declaration(node.Span.Start), node.Span.Start, new CssPendingValue(node, hostSelectors, hostElement is not null)));
                    continue;
                }
                if (name == "font-variant-caps")
                {
                    string? keyword = null;
                    foreach (var component in node.Values)
                        if (component is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace })
                        {
                            if (keyword is not null || component is not CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } word })
                                throw new FactsPdfException("FPDF1202",
                                    "font-variant-caps supports normal, small-caps, all-small-caps, petite-caps, all-petite-caps, unicase, titling-caps or a CSS-wide keyword.",
                                    component.Span.Start);
                            keyword = word.Value.ToLowerInvariant();
                        }
                    if (keyword is null || keyword is not ("normal" or "small-caps" or "all-small-caps" or "petite-caps" or "all-petite-caps" or "unicase" or "titling-caps")
                        && !(keyword is not null && Wide(keyword)))
                        throw new FactsPdfException("FPDF1202",
                            "font-variant-caps supports normal, small-caps, all-small-caps, petite-caps, all-petite-caps, unicase, titling-caps or a CSS-wide keyword.",
                            node.Span.Start);
                    if (keyword == "revert-layer") budget.UsesRevertLayer = true;
                    output.Add(CssDeclaration.Create(property, name, keyword!, node.Important,
                        fixedOrder != 0 ? fixedOrder : budget.Declaration(node.Span.Start), node.Span.Start));
                    continue;
                }
                if (name == "text-shadow")
                {
                    var shadowValue = CssEffects.CompileTextShadow(node);
                    if (shadowValue == "revert-layer") budget.UsesRevertLayer = true;
                    output.Add(CssDeclaration.Create(property, name, shadowValue, node.Important,
                        fixedOrder != 0 ? fixedOrder : budget.Declaration(node.Span.Start), node.Span.Start));
                    continue;
                }
                // clip-path basic shapes and geometry boxes; the parsed source is resolved per element once
                // its font sizes are known and against the border box at layout time.
                if (name == "clip-path")
                {
                    var (clipValue, clipSource) = CssClipPath.Compile(node);
                    if (clipValue == "revert-layer") budget.UsesRevertLayer = true;
                    var clipOrder = fixedOrder != 0 ? fixedOrder : budget.Declaration(node.Span.Start);
                    output.Add(clipSource is null
                        ? CssDeclaration.Create(property, name, clipValue, node.Important, clipOrder, node.Span.Start)
                        : CssDeclaration.Create(property, name, clipValue, node.Important, clipOrder, node.Span.Start, clipSource));
                    continue;
                }
                // background-image, and background with an image or several values; the other background
                // properties only say how a gradient is placed (CssBackgrounds).
                if (name is "background-image" or "background-size" or "background-position" or "background-repeat"
                    || name == "background" && CssBackgrounds.IsLayer(node))
                {
                    ValidateBackgroundLayer(node, name);
                    var layerOrder = fixedOrder != 0 ? fixedOrder : budget.Declaration(node.Span.Start);
                    foreach (var part in CssBackgrounds.Compile(name, node))
                    {
                        if (part.Value == "revert-layer") budget.UsesRevertLayer = true;
                        output.Add(part.Image is null
                            ? CssDeclaration.Create(part.Property, part.Name, part.Value, node.Important, layerOrder, part.Offset)
                            : CssDeclaration.Create(part.Property, part.Name, part.Value, node.Important, layerOrder, part.Offset, part.Image));
                    }
                    continue;
                }
                // Paint effects (CssEffects): opacity, transform, transform-origin and box-shadow, kept as
                // normalised text and computed per element once its font sizes and colour are known.
                if (name is "opacity" or "transform" or "transform-origin" or "box-shadow" or "translate" or "scale")
                {
                    string effectValue;
                    if (name == "opacity") effectValue = CssEffects.CompileOpacity(node);
                    else if (name == "transform") effectValue = CssEffects.CompileTransform(node);
                    else if (name is "translate" or "scale") effectValue = CssEffects.CompileIndividual(name, node);
                    else if (name == "box-shadow") effectValue = CssEffects.CompileShadows(CanonicalValues(node));
                    else
                    {
                        var originKeyword = FirstIdent(node)?.ToLowerInvariant();
                        if (originKeyword is not null && Wide(originKeyword) && NonWhitespaceCount(node) == 1) effectValue = originKeyword;
                        else if (TransformOrigin(node)) effectValue = string.Join(' ', OriginTerms(node));
                        else throw new FactsPdfException("FPDF1202",
                            "transform-origin supports only one or two positions (left, center, right, top, bottom, a length or a percentage) and an optional length.",
                            FirstComponentOffset(node));
                    }
                    if (effectValue == "revert-layer") budget.UsesRevertLayer = true;
                    output.Add(CssDeclaration.Create(property, name, effectValue, node.Important,
                        fixedOrder != 0 ? fixedOrder : budget.Declaration(node.Span.Start), node.Span.Start));
                    continue;
                }
                // font: expands into the longhands it covers, each compiled by the code of that longhand.
                if (name == "font")
                {
                    CompileFont(node, budget, hostSelectors, hostElement, fixedOrder, output);
                    continue;
                }
                // content: none, normal or one or more strings, the text of a ::before or ::after box.
                // The strings are kept decoded and joined, after a leading quote that tells them from
                // the keywords. counter(), counters(), attr() and the quote keywords are encoded items
                // (CounterContent); url() fails.
                if (name == "content")
                {
                    CompileContent(node, budget, output);
                    continue;
                }
                // The grid properties (CssGridValues): validated, shorthands lowered to their longhands,
                // and kept as normalised text resolved when the winner is computed.
                if (CssGridValues.IsGridName(name))
                {
                    var gridAt = node.Span.Start;
                    var gridOrder = fixedOrder != 0 ? fixedOrder : budget.Declaration(gridAt);
                    foreach (var (longhand, gridValue) in CssGridValues.Compile(name, CssVariables.Text(node.Values, int.MaxValue), gridAt))
                    {
                        if (gridValue == "revert-layer") budget.UsesRevertLayer = true;
                        output.Add(CssDeclaration.Create(Property(longhand, gridAt), longhand, gridValue, node.Important, gridOrder, gridAt));
                    }
                    continue;
                }
                // counter-reset, counter-increment and counter-set: a list of counter names with optional
                // integers, kept as normalised "name value" pairs and applied by the reader in document order.
                if (name is "counter-reset" or "counter-increment" or "counter-set")
                {
                    budget.UsesCounters = true;
                    output.Add(CssDeclaration.Create(property, name, CounterList(node, name == "counter-increment" ? 1 : 0),
                        node.Important, fixedOrder != 0 ? fixedOrder : budget.Declaration(node.Span.Start), node.Span.Start));
                    continue;
                }
                // background-clip: the clip of the first background layer paints the colour (one layer,
                // since the image is none); a later list item names a layer that does not exist.
                if (name == "background-clip")
                {
                    ValidateBackgroundLayer(node, name);
                    output.Add(CssDeclaration.Create(CssProperty.BackgroundClip, name, BackgroundClipKeyword(node), node.Important,
                        fixedOrder != 0 ? fixedOrder : budget.Declaration(node.Span.Start), node.Span.Start));
                    continue;
                }
                // The font matching properties (CSS Fonts 4): font-family keeps its list in the
                // canonical form FontFamilyNames reads; font-style, font-stretch and font-weight keep
                // one normalised value. Each is resolved against the conversion's fonts per element.
                // font-synthesis (CSS Fonts 4) says whether Chrome may fake a bold or italic face:
                // the shorthand lowers to its weight and style longhands (auto or none each).
                if (name is "font-synthesis" or "font-synthesis-weight" or "font-synthesis-style")
                {
                    var (weightValue, styleValue, synthesisOffset) = SynthesisValues(name, node);
                    var synthesisOrder = fixedOrder != 0 ? fixedOrder : budget.Declaration(synthesisOffset);
                    if (weightValue == "revert-layer" || styleValue == "revert-layer") budget.UsesRevertLayer = true;
                    if (weightValue is not null)
                        output.Add(CssDeclaration.Create(CssProperty.FontSynthesisWeight, "font-synthesis-weight", weightValue, node.Important, synthesisOrder, synthesisOffset));
                    if (styleValue is not null)
                        output.Add(CssDeclaration.Create(CssProperty.FontSynthesisStyle, "font-synthesis-style", styleValue, node.Important, synthesisOrder, synthesisOffset));
                    continue;
                }
                if (name is "font-family" or "font-style" or "font-stretch" or "font-weight")
                {
                    var (fontValue, fontOffset) = FontMatchingValue(name, node);
                    if (fontValue == "revert-layer") budget.UsesRevertLayer = true;
                    output.Add(CssDeclaration.Create(property, name, fontValue, node.Important,
                        fixedOrder != 0 ? fixedOrder : budget.Declaration(fontOffset), fontOffset));
                    continue;
                }
                // A string list-style-type (also in the list-style shorthand, with an optional inside or outside)
                // is the marker's whole text, compiled as a leading quote and the decoded string.
                if (name is "list-style-type" or "list-style" && StringListStyle(node, name, budget) is { } listString)
                {
                    var stringOrder = fixedOrder != 0 ? fixedOrder : budget.Declaration(node.Span.Start);
                    output.Add(CssDeclaration.Create(CssProperty.ListStyleType, "list-style-type", "\"" + listString.Text,
                        node.Important, stringOrder, node.Span.Start));
                    if (name == "list-style")
                        output.Add(CssDeclaration.Create(CssProperty.ListStylePosition, "list-style-position", listString.Position,
                            node.Important, stringOrder, node.Span.Start));
                    continue;
                }
                // aspect-ratio: auto or a positive width / height ratio (optionally prefixed
                // with auto), kept normalised for the box cascade. The slash is not a box term.
                if (name == "aspect-ratio")
                {
                    var ratioTokens = new List<CssSyntaxToken>();
                    foreach (var component in node.Values)
                    {
                        if (component is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) continue;
                        if (component is not CssTokenComponent part)
                            throw new FactsPdfException("FPDF1202", "aspect-ratio supports auto, a positive ratio w / h, or auto w / h.", component.Span.Start);
                        ratioTokens.Add(part.Token);
                    }
                    string? ratioValue = null;
                    if (ratioTokens.Count == 1 && ratioTokens[0].Kind == CssSyntaxTokenKind.Ident)
                    {
                        var word = ratioTokens[0].Value.ToLowerInvariant();
                        if (Wide(word) || word == "auto") ratioValue = word;
                    }
                    else
                    {
                        var start = 0;
                        var prefix = "";
                        if (ratioTokens.Count > 0 && ratioTokens[0].Kind == CssSyntaxTokenKind.Ident
                            && ratioTokens[0].Value.Equals("auto", StringComparison.OrdinalIgnoreCase))
                        { start = 1; prefix = "auto "; }
                        if (ratioTokens.Count - start == 3 && ratioTokens[start].Kind == CssSyntaxTokenKind.Number
                            && ratioTokens[start + 1] is { Kind: CssSyntaxTokenKind.Delim, Value: "/" }
                            && ratioTokens[start + 2].Kind == CssSyntaxTokenKind.Number
                            && double.TryParse(ratioTokens[start].Value, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out var ratioW)
                            && double.TryParse(ratioTokens[start + 2].Value, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out var ratioH)
                            && double.IsFinite(ratioW) && double.IsFinite(ratioH) && ratioW > 0 && ratioH > 0)
                            ratioValue = $"{prefix}{ratioTokens[start].Value} / {ratioTokens[start + 2].Value}";
                    }
                    if (ratioValue is null)
                        throw new FactsPdfException("FPDF1202", "aspect-ratio supports auto, a positive ratio w / h, or auto w / h.", node.Span.Start);
                    if (ratioValue == "revert-layer") budget.UsesRevertLayer = true;
                    output.Add(CssDeclaration.Create(property, name, ratioValue, node.Important,
                        fixedOrder != 0 ? fixedOrder : budget.Declaration(node.Span.Start), node.Span.Start));
                    continue;
                }
                // text-emphasis-style, text-emphasis-color and their shorthand: inherited marks above each
                // typographic character (Chrome's fixed 0.5em marks). String values keep only their first scalar.
                if (name is "text-emphasis-style" or "text-emphasis-color" or "text-emphasis")
                {
                    static bool EmphasisWide(string word) => word is "inherit" or "initial" or "unset" or "revert" or "revert-layer";
                    static string EmphasisFirstRune(string value, int offset)
                    {
                        var e = value.EnumerateRunes();
                        if (!e.MoveNext()) throw new FactsPdfException("FPDF1202", "text-emphasis-style strings must not be empty.", offset);
                        return e.Current.ToString();
                    }
                    static string EmphasisShape(string shape, bool filled) => shape switch
                    {
                        "dot" => filled ? "\u2022" : "\u25e6",
                        "circle" => filled ? "\u25cf" : "\u25cb",
                        "double-circle" => filled ? "\u25c9" : "\u25ce",
                        "triangle" => filled ? "\u25b2" : "\u25b3",
                        "sesame" => filled ? "\ufe45" : "\ufe46",
                        _ => throw new InvalidOperationException()
                    };
                    static bool TryEmphasisColor(CssTokenComponent component, out string colour)
                    {
                        colour = "";
                        var token = component.Token;
                        if (token.Kind == CssSyntaxTokenKind.Ident)
                        {
                            var word = token.Value.ToLowerInvariant();
                            if (word == "currentcolor") { colour = word; return true; }
                            try { _ = InlineCss.Color(word, token.Span.Start); colour = word; return true; }
                            catch (FactsPdfException) { return false; }
                        }
                        if (token.Kind == CssSyntaxTokenKind.Hash)
                        {
                            var hex = "#" + token.Value.ToLowerInvariant();
                            try { _ = InlineCss.Color(hex, token.Span.Start); colour = hex; return true; }
                            catch (FactsPdfException) { return false; }
                        }
                        return false;
                    }
                    static string ParseEmphasisStyle(CssTokenComponent[] tokens, int declarationOffset)
                    {
                        if (tokens.Length == 1 && tokens[0].Token.Kind == CssSyntaxTokenKind.Ident
                            && tokens[0].Token.Value.ToLowerInvariant() is var wide && EmphasisWide(wide)) return wide;
                        if (tokens.Length == 1 && tokens[0].Token.Kind == CssSyntaxTokenKind.String)
                            return EmphasisFirstRune(tokens[0].Token.Value, tokens[0].Token.Span.Start);
                        var filledFlag = false; var openFlag = false; string? shape = null;
                        foreach (var component in tokens)
                        {
                            if (component.Token.Kind != CssSyntaxTokenKind.Ident)
                                throw new FactsPdfException("FPDF1202",
                                    "text-emphasis-style takes none, filled/open with dot, circle, double-circle, triangle or sesame, or one string.", component.Token.Span.Start);
                            var word = component.Token.Value.ToLowerInvariant();
                            if (word == "none")
                            {
                                if (tokens.Length != 1) throw new FactsPdfException("FPDF1202", "text-emphasis-style:none must stand alone.", component.Token.Span.Start);
                                return "none";
                            }
                            if (word is "filled" or "open")
                            {
                                if (filledFlag || openFlag) throw new FactsPdfException("FPDF1202", "Duplicate text-emphasis-style fill keyword.", component.Token.Span.Start);
                                if (word == "filled") filledFlag = true; else openFlag = true;
                                continue;
                            }
                            if (word is "dot" or "circle" or "double-circle" or "triangle" or "sesame")
                            {
                                if (shape is not null) throw new FactsPdfException("FPDF1202", "Duplicate text-emphasis-style shape.", component.Token.Span.Start);
                                shape = word; continue;
                            }
                            throw new FactsPdfException("FPDF1202",
                                "text-emphasis-style takes none, filled/open with dot, circle, double-circle, triangle or sesame, or one string.", component.Token.Span.Start);
                        }
                        if (tokens.Length == 0 || shape is null && !filledFlag && !openFlag)
                            throw new FactsPdfException("FPDF1202", "text-emphasis-style needs a style keyword or string.", declarationOffset);
                        return EmphasisShape(shape ?? "dot", !openFlag);
                    }
                    var emphasisTokens = NonWhitespaceTokens(CanonicalValues(node).Values);
                    if (emphasisTokens.Length == 0)
                        throw new FactsPdfException("FPDF1202", "Empty text-emphasis declaration.", node.Span.Start);
                    var emphasisOrder = fixedOrder != 0 ? fixedOrder : budget.Declaration(node.Span.Start);
                    void EmitEmphasis(CssProperty ep, string ev, int at)
                    {
                        if (ev == "revert-layer") budget.UsesRevertLayer = true;
                        output.Add(CssDeclaration.Create(ep, name, ev, node.Important, emphasisOrder, at));
                    }
                    if (name == "text-emphasis-color")
                    {
                        if (emphasisTokens.Length == 1 && emphasisTokens[0].Token.Kind == CssSyntaxTokenKind.Ident
                            && EmphasisWide(emphasisTokens[0].Token.Value.ToLowerInvariant()))
                            EmitEmphasis(CssProperty.TextEmphasisColor, emphasisTokens[0].Token.Value.ToLowerInvariant(), emphasisTokens[0].Token.Span.Start);
                        else if (emphasisTokens.Length == 1 && TryEmphasisColor(emphasisTokens[0], out var onlyColour))
                            EmitEmphasis(CssProperty.TextEmphasisColor, onlyColour, emphasisTokens[0].Token.Span.Start);
                        else
                            throw new FactsPdfException("FPDF1202",
                                "text-emphasis-color takes one colour, currentcolor or a CSS-wide keyword.", node.Span.Start);
                        continue;
                    }
                    if (name == "text-emphasis-style")
                    {
                        EmitEmphasis(CssProperty.TextEmphasisStyle, ParseEmphasisStyle(emphasisTokens, node.Span.Start), emphasisTokens[0].Token.Span.Start);
                        continue;
                    }
                    if (emphasisTokens.Length == 1 && emphasisTokens[0].Token.Kind == CssSyntaxTokenKind.Ident
                        && EmphasisWide(emphasisTokens[0].Token.Value.ToLowerInvariant()))
                    {
                        var wide = emphasisTokens[0].Token.Value.ToLowerInvariant();
                        EmitEmphasis(CssProperty.TextEmphasisStyle, wide, emphasisTokens[0].Token.Span.Start);
                        EmitEmphasis(CssProperty.TextEmphasisColor, wide, emphasisTokens[0].Token.Span.Start);
                        continue;
                    }
                    string? shorthandColour = null; var emphasisStyleTokens = new List<CssTokenComponent>();
                    foreach (var component in emphasisTokens)
                    {
                        if (shorthandColour is null && TryEmphasisColor(component, out var partColour)) { shorthandColour = partColour; continue; }
                        emphasisStyleTokens.Add(component);
                    }
                    var shorthandStyle = emphasisStyleTokens.Count == 0 ? "none" : ParseEmphasisStyle([.. emphasisStyleTokens], node.Span.Start);
                    EmitEmphasis(CssProperty.TextEmphasisStyle, shorthandStyle, emphasisTokens[0].Token.Span.Start);
                    EmitEmphasis(CssProperty.TextEmphasisColor, shorthandColour ?? "currentcolor", emphasisTokens[0].Token.Span.Start);
                    continue;
                }
                // RGB and HSL functions are lowered to their equivalent hex colour
                // (#rrggbb, or #rrggbbaa when translucent), so the cascade, box paint
                // and PDF serializers share one colour path.
                var canonical = CanonicalValues(node);
                // border-radius is lowered to its four corners before the cascade, each stored as one radius
                // or as a horizontal and a vertical one, so every longhand competes with its shorthand corner.
                if (name is "border-radius" or "border-top-left-radius" or "border-top-right-radius"
                    or "border-bottom-right-radius" or "border-bottom-left-radius")
                {
                    var corners = name == "border-radius" ? CornerValues(canonical) : [CornerValue(canonical)];
                    if (corners[0] == "revert-layer") budget.UsesRevertLayer = true;
                    for (var i = 0; i < corners.Length; i++)
                    {
                        var (cornerProperty, cornerName) = corners.Length == 1 ? (property, name) : CornerProperties[i];
                        var order = fixedOrder != 0 ? fixedOrder : budget.Declaration(node.Span.Start);
                        var logical = originalName.StartsWith("border-start", StringComparison.Ordinal) || originalName.StartsWith("border-end", StringComparison.Ordinal);
                        output.Add(logical
                            ? CssDeclaration.Create(cornerProperty, cornerName, corners[i], node.Important, order, FirstComponentOffset(node), CssDeclaration.LeftToRight.Mark)
                            : CssDeclaration.Create(cornerProperty, cornerName, corners[i], node.Important, order, FirstComponentOffset(node)));
                    }
                    continue;
                }
                var terms = Terms(canonical);
                var valueTokens = NonWhitespaceTokens(canonical.Values);
                if (terms.Count == 0)
                    throw new FactsPdfException("FPDF1202", "Empty CSS declaration.", node.Span.Start);

                if (name is "-webkit-text-stroke" or "-webkit-text-stroke-width" or "-webkit-text-stroke-color")
                {
                    static string StrokeTerm(CssTokenComponent component)
                    {
                        var strokeToken = component.Token;
                        return strokeToken.Kind switch
                        {
                            CssSyntaxTokenKind.Number => strokeToken.Value,
                            CssSyntaxTokenKind.Dimension => (strokeToken.Value + strokeToken.Unit).ToLowerInvariant(),
                            CssSyntaxTokenKind.Ident => strokeToken.Value.ToLowerInvariant(),
                            CssSyntaxTokenKind.Hash => "#" + strokeToken.Value.ToLowerInvariant(),
                            _ => throw new FactsPdfException("FPDF1202", "-webkit-text-stroke supports a line width and a colour.", strokeToken.Span.Start)
                        };
                    }
                    string? width = null, strokeColor = null;
                    var strokeOrder = fixedOrder != 0 ? fixedOrder : budget.Declaration(node.Span.Start);
                    if (valueTokens.Length == 1 && valueTokens[0].Token.Kind == CssSyntaxTokenKind.Ident
                        && Wide(valueTokens[0].Token.Value.ToLowerInvariant()))
                    {
                        var wide = valueTokens[0].Token.Value.ToLowerInvariant();
                        if (wide == "revert-layer") budget.UsesRevertLayer = true;
                        if (name != "-webkit-text-stroke-color")
                            output.Add(CssDeclaration.Create(CssProperty.WebkitTextStrokeWidth, name, wide, node.Important, strokeOrder, node.Span.Start));
                        if (name != "-webkit-text-stroke-width")
                            output.Add(CssDeclaration.Create(CssProperty.WebkitTextStrokeColor, name, wide, node.Important, strokeOrder, node.Span.Start));
                        continue;
                    }
                    foreach (var component in valueTokens)
                    {
                        var strokeToken = component.Token;
                        var term = StrokeTerm(component);
                        if (name != "-webkit-text-stroke-color" && width is null
                            && strokeToken.Kind == CssSyntaxTokenKind.Ident && term is "thin" or "medium" or "thick")
                        {
                            width = term;
                            continue;
                        }
                        if (name != "-webkit-text-stroke-color" && width is null
                            && strokeToken.Kind is CssSyntaxTokenKind.Dimension or CssSyntaxTokenKind.Number
                            && CssBoxValues.TryLength(term, out var parsedWidth, out _, 12, allowRem: true, elementFontSize: 12, allowEm: true)
                            && !parsedWidth.IsPercent && parsedWidth.Value >= 0)
                        {
                            width = term; continue;
                        }
                        if (name != "-webkit-text-stroke-width" && strokeColor is null)
                        {
                            if (term == "currentcolor") { strokeColor = term; continue; }
                            try { _ = InlineCss.Color(term, strokeToken.Span.Start); strokeColor = term; continue; }
                            catch (FactsPdfException) { }
                        }
                        throw new FactsPdfException("FPDF1202",
                            "-webkit-text-stroke supports one non-negative line width and/or one colour.", strokeToken.Span.Start);
                    }
                    if (width is null && strokeColor is null)
                        throw new FactsPdfException("FPDF1202", "-webkit-text-stroke needs a line width or a colour.", node.Span.Start);
                    if (name != "-webkit-text-stroke-color")
                    {
                        var strokeWidthValue = width ?? "0";
                        output.Add(CssDeclaration.Create(CssProperty.WebkitTextStrokeWidth, name, strokeWidthValue, node.Important, strokeOrder, node.Span.Start));
                    }
                    if (name != "-webkit-text-stroke-width")
                        output.Add(CssDeclaration.Create(CssProperty.WebkitTextStrokeColor, name, strokeColor ?? "currentcolor", node.Important, strokeOrder, node.Span.Start));
                    continue;
                }
                void Emit(CssProperty target, string value, int offset = -1, string? targetName = null)
                {
                    var sourceOffset = offset < 0 ? node.Span.Start : offset;
                    var order = fixedOrder != 0 ? fixedOrder : budget.Declaration(sourceOffset);
                    if (value == "revert-layer") budget.UsesRevertLayer = true;
                    // An inline-start or inline-end side is lowered to left or right, which holds in left-to-right text only.
                    output.Add(name.Contains("inline", StringComparison.Ordinal) && !name.StartsWith("contain", StringComparison.Ordinal)
                            && (terms.Count > 1 || name.Contains("inline-start", StringComparison.Ordinal) || name.Contains("inline-end", StringComparison.Ordinal))
                            || target is CssProperty.Float or CssProperty.Clear && value is "inline-start" or "inline-end"
                        ? CssDeclaration.Create(target, targetName ?? name, value, node.Important, order, sourceOffset, CssDeclaration.LeftToRight.Mark)
                        : CssDeclaration.Create(target, targetName ?? name, value, node.Important, order, sourceOffset));
                }
                // The inherited table properties. border-spacing takes one or two non-negative lengths,
                // kept normalised and resolved per element (em and rem need its font sizes); caption-side
                // takes top or bottom (Chrome's two values) and empty-cells show or hide.
                if (name == "direction")
                {
                    if (terms.Count != 1 || terms[0] is not ("ltr" or "rtl") && !Wide(terms[0]))
                        throw new FactsPdfException("FPDF1202", "direction supports ltr and rtl.", node.Span.Start);
                    Emit(property, terms[0], node.Span.Start);
                    continue;
                }
                if (name is "border-spacing" or "caption-side" or "empty-cells")
                {
                    if (valueTokens.Length == 1 && Wide(terms[0]))
                    {
                        Emit(property, terms[0], node.Span.Start);
                        continue;
                    }
                    if (name == "border-spacing")
                    {
                        if (terms.Count > 2)
                            throw new FactsPdfException("FPDF1202", "border-spacing takes one or two non-negative lengths.", node.Span.Start);
                        for (var i = 0; i < terms.Count; i++)
                        {
                            if (Wide(terms[i]))
                                throw new FactsPdfException("FPDF1202", "A CSS-wide keyword must be the only value of border-spacing.", valueTokens[i].Token.Span.Start);
                            TableSpacing.ValidateTerm(terms[i], valueTokens[i].Token.Span.Start);
                        }
                        Emit(property, string.Join(' ', terms), node.Span.Start);
                        continue;
                    }
                    var keyword = terms.Count == 1 ? terms[0] : "";
                    if (name == "caption-side" ? keyword is not ("top" or "bottom") : keyword is not ("show" or "hide"))
                        throw new FactsPdfException("FPDF1202", name == "caption-side"
                            ? "caption-side supports top and bottom (the values Chrome lays out)."
                            : "empty-cells supports show and hide.", node.Span.Start);
                    Emit(property, keyword, node.Span.Start);
                    continue;
                }
                // object-position: one to four position terms, kept normalised and parsed when the
                // winner is computed (em and rem need the element's font size).
                if (name == "object-position" && !(valueTokens.Length == 1 && Wide(terms[0])))
                {
                    var joined = string.Join(' ', terms);
                    _ = CssObjectValues.Position(joined, node.Span.Start, 16, 16);
                    Emit(property, joined, node.Span.Start);
                    continue;
                }
                // Logical border component declarations use the existing *physical*
                // per-side width/style/colour cascade slots. The pair forms accept
                // one or two values (start/end); individual sides exactly one.
                // Only horizontal LTR normal-flow print layouts are supported.
                if (name is "border-inline-width" or "border-inline-style" or "border-inline-color"
                    or "border-block-width" or "border-block-style" or "border-block-color"
                    or "border-inline-start-width" or "border-inline-start-style" or "border-inline-start-color"
                    or "border-inline-end-width" or "border-inline-end-style" or "border-inline-end-color"
                    or "border-block-start-width" or "border-block-start-style" or "border-block-start-color"
                    or "border-block-end-width" or "border-block-end-style" or "border-block-end-color")
                {
                    var component = name[(name.LastIndexOf('-') + 1)..];
                    var logicalAxis = name[..^(component.Length + 1)];
                    string[] physicalSides = logicalAxis switch
                    {
                        "border-inline" => ["border-left", "border-right"],
                        "border-block" => ["border-top", "border-bottom"],
                        "border-inline-start" => ["border-left"],
                        "border-inline-end" => ["border-right"],
                        "border-block-start" => ["border-top"],
                        "border-block-end" => ["border-bottom"],
                        _ => throw new InvalidOperationException("Unrecognized logical border component.")
                    };
                    if (terms.Count > physicalSides.Length)
                        throw new FactsPdfException("FPDF1202",
                            "Logical border component expects one or two values for a pair, one for a side.",
                            node.Span.Start);
                    var parts = terms.ToArray();
                    for (var i = 0; i < parts.Length; i++)
                    {
                        var source = valueTokens[i].Token;
                        if (source.Kind == CssSyntaxTokenKind.Number &&
                            CssBoxValues.IsExactlyUnitlessZero(parts[i]))
                            parts[i] = "0";
                        if (Wide(parts[i]) && parts.Length != 1)
                            throw new FactsPdfException("FPDF1202",
                                "A CSS-wide logical border component must be the only value.", source.Span.Start);
                        if (!Wide(parts[i]))
                            ValidateComponent(physicalSides[i] + "-" + component, parts[i], source.Span.Start);
                    }
                    for (var i = 0; i < physicalSides.Length; i++)
                    {
                        var sourceIndex = Math.Min(i, parts.Length - 1);
                        var sourceOffset = valueTokens[sourceIndex].Token.Span.Start;
                        var physical = physicalSides[i] + "-" + component;
                        Emit(Property(physical, sourceOffset), parts[sourceIndex], sourceOffset, physical);
                    }
                    continue;
                }
                // Eight LTR logical *longhands* name the same physical sides as
                // the existing two-sided logical shorthands. Lowering before
                // cascade preserves physical/logical declaration ordering and
                // !important, including individual inherit/initial/unset sides.
                // No RTL or vertical writing is accepted by this renderer.
                if (name is "margin-inline-start" or "margin-inline-end"
                    or "margin-block-start" or "margin-block-end"
                    or "padding-inline-start" or "padding-inline-end"
                    or "padding-block-start" or "padding-block-end")
                {
                    if (terms.Count != 1)
                        throw new FactsPdfException("FPDF1202",
                            "Logical side longhands require exactly one value.", node.Span.Start);
                    var physical = name switch
                    {
                        "margin-inline-start" => "margin-left",
                        "margin-inline-end" => "margin-right",
                        "margin-block-start" => "margin-top",
                        "margin-block-end" => "margin-bottom",
                        "padding-inline-start" => "padding-left",
                        "padding-inline-end" => "padding-right",
                        "padding-block-start" => "padding-top",
                        _ => "padding-bottom"
                    };
                    var sourceToken = valueTokens[0].Token;
                    var value = terms[0];
                    if (sourceToken.Kind == CssSyntaxTokenKind.Number)
                    {
                        if (!CssBoxValues.IsExactlyUnitlessZero(value))
                            throw new FactsPdfException("FPDF1202",
                                "Logical box lengths require a supported unit or exact numeric zero.",
                                sourceToken.Span.Start);
                        value = "0";
                    }
                    if (!Wide(value)) ValidateComponent(physical, value, sourceToken.Span.Start);
                    Emit(Property(physical, sourceToken.Span.Start), value,
                        sourceToken.Span.Start, physical);
                    continue;
                }
                if (name == "margin")
                {
                    if (terms.Count > 4)
                        throw new FactsPdfException("FPDF1202", "Margin shorthand takes one to four values.", node.Span.Start);
                    var parts = terms.ToArray();
                    for (var i = 0; i < parts.Length; i++)
                    {
                        // Normalize numeric zero with its original source location.
                        if (valueTokens[i].Token.Kind == CssSyntaxTokenKind.Number
                            && CssBoxValues.IsExactlyUnitlessZero(parts[i]))
                            parts[i] = "0";
                    }
                    if (parts.Length == 1 && Wide(parts[0]))
                    {
                        Emit(CssProperty.MarginTop, parts[0], valueTokens[0].Token.Span.Start, "margin-top");
                        Emit(CssProperty.MarginRight, parts[0], valueTokens[0].Token.Span.Start, "margin-right");
                        Emit(CssProperty.MarginBottom, parts[0], valueTokens[0].Token.Span.Start, "margin-bottom");
                        Emit(CssProperty.MarginLeft, parts[0], valueTokens[0].Token.Span.Start, "margin-left");
                        continue;
                    }
                    var sides = ExpandFour(parts);
                    for (var side = 0; side < 4; side++)
                    {
                        var source = parts.Length switch
                        {
                            1 => 0, 2 => side % 2,
                            3 => side == 3 ? 1 : side, _ => side
                        };
                        var offset = valueTokens[source].Token.Span.Start;
                        if (Wide(sides[side]))
                            throw new FactsPdfException("FPDF1202",
                                "A CSS-wide margin keyword must be the only value.", offset);
                        if (side % 2 == 0)
                            ValidateComponent("margin-top", sides[side], offset);
                        else if (sides[side] != "auto")
                            _ = CssBoxValues.Length(sides[side], offset, allowRem: true, allowEm: true, allowNegative: true);
                    }
                    Emit(CssProperty.MarginTop, sides[0], valueTokens[0].Token.Span.Start, "margin-top");
                    var rightSource = parts.Length == 1 ? 0 : 1;
                    Emit(CssProperty.MarginRight, sides[1], valueTokens[rightSource].Token.Span.Start, "margin-right");
                    var bottomSource = parts.Length switch { 1 => 0, 2 => 0, _ => 2 };
                    Emit(CssProperty.MarginBottom, sides[2], valueTokens[bottomSource].Token.Span.Start, "margin-bottom");
                    var leftSource = parts.Length == 4 ? 3 : rightSource;
                    Emit(CssProperty.MarginLeft, sides[3], valueTokens[leftSource].Token.Span.Start, "margin-left");
                    continue;
                }

                // Logical spacing is intentionally limited to horizontal LTR
                // documents in normal flow. Expand into physical longhands here
                // so the *same* per-side cascade, box geometry, page fragmentation
                // and explicit failure behavior are used by the renderer.
                if (name is "margin-inline" or "margin-block" or "padding-inline" or "padding-block")
                {
                    if (terms.Count > 2)
                        throw new FactsPdfException("FPDF1202",
                            "Logical spacing shorthand takes one or two values.", node.Span.Start);
                    string[] longhands = name switch
                    {
                        "margin-inline" => ["margin-left", "margin-right"],
                        "margin-block" => ["margin-top", "margin-bottom"],
                        "padding-inline" => ["padding-left", "padding-right"],
                        _ => ["padding-top", "padding-bottom"]
                    };
                    var parts = terms.ToArray();
                    for (var i = 0; i < parts.Length; i++)
                    {
                        // Like the existing physical margin shorthand, retain
                        // the source offset but normalize exactly zero-valued
                        // unitless Number tokens before checking the physical side.
                        if (valueTokens[i].Token.Kind == CssSyntaxTokenKind.Number
                            && CssBoxValues.IsExactlyUnitlessZero(parts[i]))
                            parts[i] = "0";
                    }
                    var first = parts[0];
                    var second = parts.Length == 1 ? first : parts[1];
                    var firstOffset = valueTokens[0].Token.Span.Start;
                    var secondOffset = valueTokens[terms.Count - 1].Token.Span.Start;
                    if (terms.Count == 1 && Wide(first))
                    {
                        Emit(Property(longhands[0], firstOffset), first, firstOffset, longhands[0]);
                        Emit(Property(longhands[1], firstOffset), first, firstOffset, longhands[1]);
                        continue;
                    }
                    if (Wide(first) || Wide(second))
                        throw new FactsPdfException("FPDF1202",
                            "A CSS-wide logical spacing keyword must be the only value.",
                            Wide(first) ? firstOffset : secondOffset);
                    ValidateComponent(longhands[0], first, firstOffset);
                    ValidateComponent(longhands[1], second, secondOffset);
                    Emit(Property(longhands[0], firstOffset), first, firstOffset, longhands[0]);
                    Emit(Property(longhands[1], secondOffset), second, secondOffset, longhands[1]);
                    continue;
                }
                if (name is "padding" or "border-width" or "border-style" or "border-color")
                {
                    if (terms.Count > 4) throw new FactsPdfException("FPDF1202", "Box shorthand takes one to four values.", node.Span.Start);
                    if (!(terms.Count == 1 && Wide(terms[0])))
                        for (var i = 0; i < terms.Count; i++)
                            ValidateComponent(name, terms[i], valueTokens[i].Token.Span.Start);
                    var properties = name switch
                    {
                        "padding" => PaddingSides,
                        "border-width" => BorderWidthSides,
                        "border-style" => BorderStyleSides,
                        _ => BorderColorSides
                    };
                    for (var i = 0; i < 4; i++)
                    {
                        // Expand in TRBL order but charge a generated longhand
                        // against the CSS token from which that side originated.
                        var sourceIndex = SideSource(terms.Count, i);
                        Emit(properties[i], terms[sourceIndex], valueTokens[sourceIndex].Token.Span.Start);
                    }
                    continue;
                }
                // Expand the outline shorthand into three separately cascading
                // components. Omitted terms reset to initial values, not the
                // previously winning outline longhand.
                if (name == "outline")
                {
                    if (terms.Count > 3)
                        throw new FactsPdfException("FPDF1202",
                            "Outline accepts up to three width/style/colour terms.", node.Span.Start);
                    var at = valueTokens[0].Token.Span.Start;
                    if (terms.Count == 1 && Wide(terms[0]))
                    {
                        Emit(CssProperty.OutlineWidth, terms[0], at, "outline-width");
                        Emit(CssProperty.OutlineStyle, terms[0], at, "outline-style");
                        Emit(CssProperty.OutlineColor, terms[0], at, "outline-color");
                        continue;
                    }
                    var width = "medium"; var style = "none"; var color = "currentcolor";
                    var widthAt = at; var styleAt = at; var colorAt = at;
                    var seenWidth = false; var seenStyle = false; var seenColor = false;
                    for (var i = 0; i < terms.Count; i++)
                    {
                        var word = terms[i];
                        var tokenAt = valueTokens[i].Token.Span.Start;
                        if (Wide(word))
                            throw new FactsPdfException("FPDF1202",
                                "CSS-wide outline value must stand alone.", tokenAt);
                        if (CssPaintValues.TryBorderWidth(word, out _))
                        {
                            if (seenWidth) throw new FactsPdfException("FPDF1202", "Duplicate outline width.", tokenAt);
                            _ = CssPaintValues.OutlineWidth(word, tokenAt);
                            width = word; widthAt = tokenAt; seenWidth = true;
                        }
                        else if (CssPaintValues.IsOutlineStyle(word))
                        {
                            if (seenStyle) throw new FactsPdfException("FPDF1202", "Duplicate outline style.", tokenAt);
                            style = word; styleAt = tokenAt; seenStyle = true;
                        }
                        else if (word == "auto" || CssPaintValues.IsEdgeStyle(word))
                            _ = CssPaintValues.OutlineStyle(word, tokenAt);
                        else
                        {
                            if (seenColor) throw new FactsPdfException("FPDF1202", "Duplicate outline colour.", tokenAt);
                            _ = CssPaintValues.BorderColor(word, tokenAt);
                            color = word; colorAt = tokenAt; seenColor = true;
                        }
                    }
                    Emit(CssProperty.OutlineWidth, width, widthAt, "outline-width");
                    Emit(CssProperty.OutlineStyle, style, styleAt, "outline-style");
                    Emit(CssProperty.OutlineColor, color, colorAt, "outline-color");
                    continue;
                }
                // Only horizontal LTR logical borders are mapped to physical PDF edges.
                // This is a shorthand family, not directional writing-mode support.
                // Lower each affected edge to the three existing independent
                // width/style/colour cascade slots before PDF layout and paint.
                if (name is "border" or "border-top" or "border-right" or "border-bottom" or "border-left"
                    or "border-inline" or "border-block" or "border-inline-start" or "border-inline-end"
                    or "border-block-start" or "border-block-end")
                {
                    if (terms.Count > 3) throw new FactsPdfException("FPDF1202", "Border shorthand takes up to three terms.", node.Span.Start);
                    var words = terms;
                    string width = "medium", style = "none", color = "currentcolor";
                    var initialOffset = valueTokens[0].Token.Span.Start;
                    var widthOffset = initialOffset;
                    var styleOffset = initialOffset;
                    var colorOffset = initialOffset;
                    if (words.Count == 1 && Wide(words[0]))
                        width = style = color = words[0];
                    else
                    {
                        bool hasWidth = false, hasStyle = false, hasColor = false;
                        for (var i = 0; i < words.Count; i++)
                        {
                            var word = words[i];
                            var offset = valueTokens[i].Token.Span.Start;
                            if (Wide(word)) throw new FactsPdfException("FPDF1202", "CSS-wide keyword must be the only shorthand value.", offset);
                            if (CssPaintValues.TryBorderWidth(word, out _, allowRelative: true))
                            {
                                if (hasWidth) throw new FactsPdfException("FPDF1202", "Duplicate border width.", offset);
                                width = word; hasWidth = true; widthOffset = offset;
                            }
                            else if (CssPaintValues.IsEdgeStyle(word))
                            {
                                if (hasStyle) throw new FactsPdfException("FPDF1202", "Duplicate border style.", offset);
                                style = word; hasStyle = true; styleOffset = offset;
                            }
                            else
                            {
                                _ = CssPaintValues.EdgeColor(word, offset);
                                if (hasColor) throw new FactsPdfException("FPDF1202", "Duplicate border color.", offset);
                                color = word; hasColor = true; colorOffset = offset;
                            }
                        }
                    }
                    var edges = name switch
                    {
                        "border-left" or "border-inline-start" => LeftEdge,
                        "border-right" or "border-inline-end" => RightEdge,
                        "border-top" or "border-block-start" => TopEdge,
                        "border-bottom" or "border-block-end" => BottomEdge,
                        "border-inline" => InlineEdges,
                        "border-block" => BlockEdges,
                        _ => AllEdges
                    };
                    foreach (var edge in edges)
                    {
                        Emit((CssProperty)((int)CssProperty.BorderTopWidth + edge), width, widthOffset);
                        Emit((CssProperty)((int)CssProperty.BorderTopStyle + edge), style, styleOffset);
                        Emit((CssProperty)((int)CssProperty.BorderTopColor + edge), color, colorOffset);
                    }
                    continue;
                }
                // A bounded text-decoration-line set can paint any nonempty subset
                // of underline/overline/line-through, or standalone none. Parse and
                // validate even unmatched selectors before entering the cascade.
                if (name == "text-decoration-line")
                {
                    if (terms.Count > 4 || valueTokens.Length != terms.Count ||
                        valueTokens.Any(t => t.Token.Kind != CssSyntaxTokenKind.Ident))
                        throw new FactsPdfException("FPDF1202",
                            "text-decoration-line accepts up to four distinct line keywords.", node.Span.Start);
                    var at = valueTokens[0].Token.Span.Start;
                    var lines = string.Join(" ", terms);
                    if (!(terms.Count == 1 && Wide(terms[0])))
                        _ = InlineCss.ParseDecorationLines(lines, at);
                    Emit(CssProperty.TextDecoration, lines, at, "text-decoration-line");
                    continue;
                }
                // Bounded text-decoration shorthand: a nonempty line set and
                // optional colour, bounded thickness and solid/dashed/dotted stroke. Lower all
                // four longhands through the normal CSS winner/cascade pipeline,
                // so a later !important longhand can override one component and a
                // new shorthand resets omitted components rather than ignoring them.
                if (name == "text-decoration")
                {
                    if (terms.Count > 7)
                        throw new FactsPdfException("FPDF1202",
                            "Text decoration accepts up to four lines, one stroke, thickness and colour.", node.Span.Start);
                    if (terms.Count == 1 && Wide(terms[0]))
                    {
                        var wideOffset = valueTokens[0].Token.Span.Start;
                        Emit(CssProperty.TextDecoration, terms[0], wideOffset, "text-decoration-line");
                        Emit(CssProperty.TextDecorationStyle, terms[0], wideOffset, "text-decoration-style");
                        Emit(CssProperty.TextDecorationColor, terms[0], wideOffset, "text-decoration-color");
                        Emit(CssProperty.TextDecorationThickness, terms[0], wideOffset, "text-decoration-thickness");
                        continue;
                    }
                    var lines = new List<string>(4);
                    var stroke = "solid";
                    var ink = "currentcolor";
                    var thickness = "auto";
                    var strokeSeen = false;
                    var inkSeen = false;
                    var thicknessSeen = false;
                    var lineOffset = node.Span.Start;
                    var strokeOffset = node.Span.Start;
                    var inkOffset = node.Span.Start;
                    var thicknessOffset = node.Span.Start;
                    for (var i = 0; i < terms.Count; i++)
                    {
                        var word = terms[i];
                        var at = valueTokens[i].Token.Span.Start;
                        if (Wide(word))
                            throw new FactsPdfException("FPDF1202",
                                "CSS-wide decoration values must stand alone.", at);
                        if (word is "none" or "underline" or "line-through" or "overline")
                        {
                            if (lines.Contains(word))
                                throw new FactsPdfException("FPDF1202",
                                    "Duplicate text decoration line.", at);
                            if (lines.Count == 0) lineOffset = at;
                            lines.Add(word);
                        }
                        else if (word is "solid" or "dashed" or "dotted")
                        {
                            if (strokeSeen)
                                throw new FactsPdfException("FPDF1202", "Duplicate decoration stroke.", at);
                            stroke = word; strokeSeen = true; strokeOffset = at;
                        }
                        else if (word == "auto" || valueTokens[i].Token.Kind is CssSyntaxTokenKind.Dimension
                            or CssSyntaxTokenKind.Number or CssSyntaxTokenKind.Percentage)
                        {
                            if (thicknessSeen)
                                throw new FactsPdfException("FPDF1202", "Duplicate decoration thickness.", at);
                            ValidateComponent("text-decoration-thickness", word, at);
                            thickness = word; thicknessSeen = true; thicknessOffset = at;
                        }
                        else
                        {
                            if (inkSeen)
                                throw new FactsPdfException("FPDF1202", "Duplicate decoration colour.", at);
                            if (word != "currentcolor") _ = InlineCss.Color(word, at);
                            ink = word; inkSeen = true; inkOffset = at;
                        }
                    }
                    if (lines.Count == 0 || lines.Contains("none") && terms.Count > 1)
                        throw new FactsPdfException("FPDF1202",
                            "Text decoration shorthand requires visible lines or standalone none.", node.Span.Start);
                    var orderedLines = lines.Contains("none") ? "none" : string.Join(" ",
                        DecorationLineOrder.Where(lines.Contains));
                    _ = InlineCss.ParseDecorationLines(orderedLines, lineOffset);
                    Emit(CssProperty.TextDecoration, orderedLines, lineOffset, "text-decoration-line");
                    Emit(CssProperty.TextDecorationStyle, stroke, strokeOffset, "text-decoration-style");
                    Emit(CssProperty.TextDecorationColor, ink, inkOffset, "text-decoration-color");
                    Emit(CssProperty.TextDecorationThickness, thickness, thicknessOffset, "text-decoration-thickness");
                    continue;
                }
                // white-space is the shorthand of white-space-collapse and text-wrap-mode (CSS Text 4);
                // text-wrap is the one of text-wrap-mode and text-wrap-style (balance, pretty and stable
                // are layout algorithms this renderer does not run, so only wrap and nowrap pass).
                if (name is "white-space" or "text-wrap" && terms.Count == 1)
                {
                    var keyword = terms[0];
                    var at = valueTokens[0].Token.Span.Start;
                    string collapse, wrap;
                    if (Wide(keyword)) (collapse, wrap) = (keyword, keyword);
                    else if (name == "text-wrap")
                    {
                        if (keyword is not ("wrap" or "nowrap"))
                            throw new FactsPdfException("FPDF1202", "text-wrap supports wrap and nowrap.", at);
                        (collapse, wrap) = ("", keyword);
                    }
                    else
                        (collapse, wrap) = keyword switch
                        {
                            "normal" => ("collapse", "wrap"), "nowrap" => ("collapse", "nowrap"), "pre" => ("preserve", "nowrap"),
                            "pre-wrap" => ("preserve", "wrap"), "pre-line" => ("preserve-breaks", "wrap"),
                            "break-spaces" => ("break-spaces", "wrap"),
                            _ => throw new FactsPdfException("FPDF1202",
                                "white-space supports normal, nowrap, pre, pre-wrap, pre-line and break-spaces.", at)
                        };
                    if (collapse.Length > 0) Emit(CssProperty.WhiteSpaceCollapse, collapse, at, "white-space-collapse");
                    Emit(CssProperty.TextWrapMode, wrap, at, "text-wrap-mode");
                    continue;
                }
                // Multi-column properties (CssMultiColumnValues): columns and column-rule lower to their longhands.
                if (CssMultiColumnValues.IsColumnName(name))
                {
                    foreach (var (target, longhand, columnValue) in CssMultiColumnValues.Compile(name, terms, node.Span.Start))
                        Emit(target, columnValue, node.Span.Start, longhand);
                    continue;
                }
                if (name is "flex" or "flex-flow" or "gap")
                {
                    foreach (var longhand in CompileFlexShorthand(name, terms, valueTokens))
                        Emit(longhand.Target, longhand.Value, longhand.Offset, longhand.Name);
                    continue;
                }
                if (name is "place-content" or "place-items" or "place-self")
                {
                    foreach (var longhand in CompilePlaceShorthand(name, terms, valueTokens))
                        Emit(longhand.Target, longhand.Value, longhand.Offset, longhand.Name);
                    continue;
                }
                // Two-keyword alignment values (first baseline, last baseline, safe center, unsafe end)
                // are kept as one space-joined value and parsed by CssFlexValues.
                if (name is "align-items" or "align-self" or "justify-content" or "align-content" && terms.Count == 2
                    && valueTokens.Length == 2 && valueTokens[0].Token.Kind == CssSyntaxTokenKind.Ident
                    && valueTokens[1].Token.Kind == CssSyntaxTokenKind.Ident)
                {
                    var joined = terms[0] + " " + terms[1];
                    var at = valueTokens[0].Token.Span.Start;
                    CssFlexValues.Validate(name, joined, at);
                    Emit(property, joined, at);
                    continue;
                }
                // List shorthands reset BOTH inherited marker type and position.
                // Support only marker type (a keyword or a string) plus optional inside/outside; never
                // silently accept a URL or list-style image.
                if (name == "list-style")
                {
                    if (terms.Count is < 1 or > 2 || valueTokens.Length != terms.Count ||
                        valueTokens.Any(t => t.Token.Kind != CssSyntaxTokenKind.Ident))
                        throw new FactsPdfException("FPDF1202",
                            "list-style accepts one marker type and optional inside/outside; list-style-image is not supported.", node.Span.Start);
                    if (terms.Count == 1 && Wide(terms[0]))
                    {
                        Emit(CssProperty.ListStyleType, terms[0], valueTokens[0].Token.Span.Start, "list-style-type");
                        Emit(CssProperty.ListStylePosition, terms[0], valueTokens[0].Token.Span.Start, "list-style-position");
                        continue;
                    }
                    var kind = "disc";
                    var position = "outside";
                    var kindSeen = false;
                    var positionSeen = false;
                    for (var i = 0; i < terms.Count; i++)
                    {
                        var word = terms[i];
                        var at = valueTokens[i].Token.Span.Start;
                        if (Wide(word))
                            throw new FactsPdfException("FPDF1202",
                                "CSS-wide list-style keywords must stand alone.", at);
                        if (word is "inside" or "outside")
                        {
                            if (positionSeen) throw new FactsPdfException("FPDF1202", "Duplicate list marker position.", at);
                            position = word; positionSeen = true;
                        }
                        else
                        {
                            if (kindSeen) throw new FactsPdfException("FPDF1202", "Duplicate list marker type.", at);
                            _ = ListMarkerTypes.Parse(word, at);
                            kind = word; kindSeen = true;
                        }
                    }
                    Emit(CssProperty.ListStyleType, kind, node.Span.Start, "list-style-type");
                    Emit(CssProperty.ListStylePosition, position, node.Span.Start, "list-style-position");
                    continue;
                }
                // position (CSS Positioned Layout 3): sticky pins a box to a scrolling page and fails here.
                if (name == "position")
                {
                    var keyword = terms.Count == 1 && valueTokens[0].Token.Kind == CssSyntaxTokenKind.Ident ? terms[0] : null;
                    if (keyword is "sticky")
                        throw new FactsPdfException("FPDF1202",
                            "position:sticky is not supported; position supports static, relative, absolute and fixed.", valueTokens[0].Token.Span.Start);
                    if (keyword is null || !(Wide(keyword) || keyword is "static" or "relative" or "absolute" or "fixed"))
                        throw new FactsPdfException("FPDF1202", "position supports static, relative, absolute and fixed.", valueTokens[0].Token.Span.Start);
                    Emit(CssProperty.Position, keyword, valueTokens[0].Token.Span.Start);
                    continue;
                }
                // z-index: auto or a CSS <integer> (3.0, 3e0 and 3px are not integers).
                if (name == "z-index")
                {
                    var zToken = valueTokens[0].Token;
                    if (terms.Count != 1 || !(zToken.Kind == CssSyntaxTokenKind.Ident && (Wide(terms[0]) || terms[0] == "auto")
                            || zToken is { Kind: CssSyntaxTokenKind.Number, IsInteger: true }))
                        throw new FactsPdfException("FPDF1202", "z-index takes auto or an integer.", node.Span.Start);
                    if (zToken.Kind == CssSyntaxTokenKind.Number) _ = CssDeclarations.ZIndex(terms[0], zToken.Span.Start);
                    Emit(CssProperty.ZIndex, terms[0], zToken.Span.Start);
                    continue;
                }
                // The box offsets and their shorthands: auto, a length or a percentage per side. inset
                // takes one to four sides like margin; inset-block and inset-inline one or two (start, end).
                if (name is "top" or "right" or "bottom" or "left" or "inset" or "inset-block" or "inset-inline"
                    or "inset-block-start" or "inset-block-end" or "inset-inline-start" or "inset-inline-end")
                {
                    var maximum = name == "inset" ? 4 : name is "inset-block" or "inset-inline" ? 2 : 1;
                    if (terms.Count > maximum)
                        throw new FactsPdfException("FPDF1202", name + " takes at most " + maximum + (maximum == 1 ? " offset." : " offsets."), node.Span.Start);
                    for (var i = 0; i < terms.Count; i++)
                    {
                        if (Wide(terms[i]))
                        {
                            if (terms.Count > 1)
                                throw new FactsPdfException("FPDF1202", "A CSS-wide keyword must be the whole offset value.", valueTokens[i].Token.Span.Start);
                            continue;
                        }
                        if (valueTokens[i].Token.Kind == CssSyntaxTokenKind.Ident && terms[i] != "auto")
                            throw new FactsPdfException("FPDF1202", "Box offsets (top, right, bottom, left, inset) take auto, a length or a percentage.", valueTokens[i].Token.Span.Start);
                        _ = CssDeclarations.Offset(terms[i], valueTokens[i].Token.Span.Start, 16, 16);
                    }
                    int At(int index) => valueTokens[Math.Min(index, terms.Count - 1)].Token.Span.Start;
                    string Side(int index) => terms[Math.Min(index, terms.Count - 1)];
                    switch (name)
                    {
                        case "inset":
                        {
                            // top, right (= top), bottom (= top), left (= right), as for margin.
                            var right = terms.Count > 1 ? 1 : 0;
                            var bottom = terms.Count > 2 ? 2 : 0;
                            var left = terms.Count > 3 ? 3 : right;
                            Emit(CssProperty.InsetTop, Side(0), At(0), "top");
                            Emit(CssProperty.InsetRight, Side(right), At(right), "right");
                            Emit(CssProperty.InsetBottom, Side(bottom), At(bottom), "bottom");
                            Emit(CssProperty.InsetLeft, Side(left), At(left), "left");
                            break;
                        }
                        case "inset-block":
                            Emit(CssProperty.InsetTop, Side(0), At(0), "top");
                            Emit(CssProperty.InsetBottom, Side(1), At(1), "bottom");
                            break;
                        case "inset-inline":
                            Emit(CssProperty.InsetLeft, Side(0), At(0), "left");
                            Emit(CssProperty.InsetRight, Side(1), At(1), "right");
                            break;
                        default:
                            var physical = name switch
                            {
                                "top" or "inset-block-start" => "top", "bottom" or "inset-block-end" => "bottom",
                                "left" or "inset-inline-start" => "left", _ => "right"
                            };
                            Emit(Property(physical, node.Span.Start), terms[0], At(0), physical);
                            break;
                    }
                    continue;
                }
                // overflow is the shorthand of overflow-x and overflow-y: one value for both, or x then y.
                if (name == "overflow" && terms.Count is 1 or 2)
                {
                    foreach (var keyword in terms)
                        if (!(Wide(keyword) || keyword is "visible" or "hidden" or "clip" or "scroll" or "auto") || terms.Count == 2 && Wide(keyword))
                            throw new FactsPdfException("FPDF1202", "overflow supports visible, hidden, clip, scroll and auto.", node.Span.Start);
                    Emit(CssProperty.OverflowX, terms[0], valueTokens[0].Token.Span.Start, "overflow-x");
                    Emit(CssProperty.OverflowY, terms[^1], valueTokens[^1].Token.Span.Start, "overflow-y");
                    continue;
                }
                // overflow-clip-margin takes a visual box keyword and a length, in either order.
                if (name == "overflow-clip-margin" && terms.Count is 1 or 2)
                {
                    var joined = terms.Count == 1 ? terms[0] : terms[0] + " " + terms[1];
                    if (!(terms.Count == 1 && Wide(terms[0])))
                        _ = CssBoxValues.ClipMargin(joined, node.Span.Start);
                    Emit(CssProperty.OverflowClipMargin, joined, valueTokens[0].Token.Span.Start, "overflow-clip-margin");
                    continue;
                }
                if (terms.Count != 1)
                    throw new FactsPdfException("FPDF1202", "Expected one supported CSS value.", node.Span.Start);
                var token = terms[0];
                var tokenOffset = valueTokens[0].Token.Span.Start;
                if (legacyPageBreak && token == "always") token = "page";
                if (valueTokens[0].Token.Kind == CssSyntaxTokenKind.Ident) token = BreakValue(name, token);
                // The background shorthand's "none" resets the image layer and leaves
                // the initial colour, transparent: exactly the existing no-fill paint.
                // background-color has no "none" value and still rejects it.
                if (name == "background" && token == "none" &&
                    valueTokens[0].Token.Kind == CssSyntaxTokenKind.Ident) token = "transparent";
                if (property == CssProperty.Display)
                {
                    // What a prefixer writes before the standard value: -webkit-flex and -webkit-inline-flex are
                    // Chrome's names for flex and inline-flex, and -webkit-box (the 2009 box model) only counts
                    // when no later display declaration of the block replaces it. The -ms- and -moz- values are
                    // unknown to Chrome and fail or are dropped as any invalid value is.
                    if (token is "-webkit-box" or "-webkit-inline-box" && LaterDisplay(nodes, n)) continue;
                    if (token == "-webkit-flex") token = "flex";
                    else if (token == "-webkit-inline-flex") token = "inline-flex";
                    // The report renderer supports suppression, not CSS display
                    // formatting contexts. CSS-wide initial/unset compute to
                    // inline and are deliberately rejected rather than faked.
                    // A table-part keyword passes only where every host the declarations
                    // can reach is the table part whose rendering it names; the cascade
                    // then drops it (CssStylesheets.TablePartDisplayError).
                    var displayError = valueTokens[0].Token.Kind != CssSyntaxTokenKind.Ident
                        ? "Report display supports only block, flex, grid and none."
                        : token is "none" or "block" or "flex" or "grid" or "revert" or "revert-layer" ? null
                        : token is "inline-block" or "inline-flex" or "inline-grid"
                            ? CssStylesheets.InlineLevelDisplayError(token, hostSelectors, hostElement)
                        : CssStylesheets.TablePartDisplayError(token, hostSelectors, hostElement);
                    if (displayError is not null)
                        throw new FactsPdfException("FPDF1202", displayError, tokenOffset);
                    Emit(property, token, tokenOffset);
                    continue;
                }
                if ((property is CssProperty.ListStyleType or CssProperty.ListStylePosition) && valueTokens[0].Token.Kind != CssSyntaxTokenKind.Ident)
                    throw new FactsPdfException("FPDF1202", "list-style-type requires a supported identifier.", tokenOffset);
                // orphans/widows take a CSS <integer>: 3.0, 3e0 and 3px are numbers or dimensions.
                if (property is CssProperty.Orphans or CssProperty.Widows && !Wide(token)
                    && valueTokens[0].Token is not { Kind: CssSyntaxTokenKind.Number, IsInteger: true })
                    throw new FactsPdfException("FPDF1202", "orphans and widows require a positive integer.", tokenOffset);
                if (!Wide(token)) ValidateComponent(name, token, tokenOffset);
                Emit(property, token, tokenOffset);
                // The background shorthand resets the clip, the image and its placement to their initial values.
                if (name == "background")
                    foreach (var (reset, longhand) in CssBackgrounds.Resets)
                        output.Add(CssDeclaration.Create(reset, longhand, token == "revert-layer" || token == "revert" || token == "inherit" ? token : "initial",
                            node.Important, output[^1].Order, tokenOffset));
            }
            catch (FactsPdfException error) when (warnings is not null && error.Code is "FPDF1201" or "FPDF1202"
                && CssChromeSupport.Unread(node.Name, node.Values))
            {
                output.RemoveRange(mark, output.Count - mark);
                warnings.Add(new(error.Code, $"{CssChromeSupport.Note}: {error.Message[(error.Code.Length + 2)..]}", error.SourceOffset));
            }
            catch (FactsPdfException error) when (warnings is not null && error.Code is "FPDF1201" or "FPDF1202"
                && CssSpecValidity.InvalidDeclaration(node.Name, CanonicalName(node.Name.ToLowerInvariant()), node.Values))
            {
                output.RemoveRange(mark, output.Count - mark);
                warnings.Add(NamedInvalid(error, node));
            }
            catch (FactsPdfException error) when (warnings is null && error.Code is "FPDF1201" or "FPDF1202"
                && NeverValid(node) && !error.Message.Contains(InvalidCssNote, StringComparison.Ordinal))
            {
                throw NamedInvalid(error, node);
            }
            // A style rule keeps a valid declaration the renderer does not implement apart from the ones it
            // applies: the rule fails only on an element it selects (see CssStylesheets.AddStyleRule).
            catch (FactsPdfException error) when (refused is not null && error.Code is "FPDF1201" or "FPDF1202")
            {
                output.RemoveRange(mark, output.Count - mark);
                refused.Add(error);
            }
        }
        var compiled = output.ToArray();
        output.Clear(); // drop the references before the list waits in its slot
        if (output.Capacity <= MaxPooledDeclarations) pooledDeclarations = output;
        return compiled;
    }

    // The font shorthand (CSS Fonts 4) sets font-style, font-variant, font-weight, font-stretch, font-size,
    // line-height and font-family together, and resets the ones it does not mention to their initial
    // values. Each longhand is compiled by CompileKnownDeclarations as a declaration of its own at the
    // shorthand's position, so a value the renderer cannot draw (small-caps, a negative oblique angle)
    // fails or is dropped exactly as that longhand does. The longhands the renderer keeps no state for
    // (font-variant and the font-variant-*, font-size-adjust ... resets) are validated and dropped,
    // so their reset has nothing to override; font-kerning is real state and is reset to auto. A system font keyword (caption, menu, ...)
    // names the platform's UI font, which the renderer never discovers, and fails.
    private static readonly string[] ShorthandLonghands = ["font-style", "font-weight", "font-stretch", "font-size", "line-height", "font-family", "font-kerning"];

    private static void CompileFont(CssDeclarationNode node, CssBudget budget, CssSelector[]? hostSelectors,
        string? hostElement, int fixedOrder, List<CssDeclaration> output)
    {
        var split = CssFontShorthand.Parse(node.Values);
        var start = node.Span.Start;
        if (split.Form == CssFontShorthand.Form.Invalid)
            throw new FactsPdfException("FPDF1202",
                "font requires [font-style || font-variant || font-weight || font-stretch] font-size [/ line-height] font-family, a system font keyword or a CSS-wide keyword; font-variant is normal or small-caps and font-stretch a keyword.",
                start);
        if (split.Form == CssFontShorthand.Form.SystemFont)
            throw new FactsPdfException("FPDF1202",
                "A system font keyword in font needs a platform font, which the renderer never discovers: write font-size, font-weight, font-style and line-height explicitly.",
                node.Values[0].Span.Start);
        var longhands = new List<CssDeclarationNode>(8);
        void Add(string name, CssSyntaxComponent[] values) => longhands.Add(new CssDeclarationNode(name, values, node.Important, node.Span));
        CssSyntaxComponent[] Normal() =>
            [new CssTokenComponent(new CssSyntaxToken(CssSyntaxTokenKind.Ident, "normal", "normal", new CssSourceSpan(start, 0)))];
        if (split.Form == CssFontShorthand.Form.CssWide)
        {
            var keyword = CssFontShorthand.Slice(node.Values, new(0, node.Values.Count));
            foreach (var name in ShorthandLonghands) Add(name, keyword);
        }
        else
        {
            Add("font-style", split.Style.Present ? CssFontShorthand.Slice(node.Values, split.Style) : Normal());
            if (split.Variant.Present) Add("font-variant", CssFontShorthand.Slice(node.Values, split.Variant));
            Add("font-weight", split.Weight.Present ? CssFontShorthand.Slice(node.Values, split.Weight) : Normal());
            Add("font-stretch", split.Stretch.Present ? CssFontShorthand.Slice(node.Values, split.Stretch) : Normal());
            Add("font-size", CssFontShorthand.Slice(node.Values, split.Size));
            Add("line-height", split.LineHeight.Present ? CssFontShorthand.Slice(node.Values, split.LineHeight) : Normal());
            Add("font-family", CssFontShorthand.Slice(node.Values, split.Family));
            Add("font-kerning",
                [new CssTokenComponent(new CssSyntaxToken(CssSyntaxTokenKind.Ident, "auto", "auto", new CssSourceSpan(start, 0)))]);
        }
        output.AddRange(CompileKnownDeclarations(longhands, budget, hostSelectors, hostElement, fixedOrder, recover: false));
    }

    /// <summary>The property a legacy, prefixed or alias name shares its cascade slot, values and errors with.</summary>
    internal static string CanonicalName(string name) => name switch
    {
        "page-break-before" => "break-before",
        "page-break-after" => "break-after",
        "page-break-inside" => "break-inside",
        // CSS Text: word-wrap is the legacy name of overflow-wrap and
        // shares its cascade slot, values and applicability.
        "word-wrap" => "overflow-wrap",
        // CSS Box Alignment: the CSS Grid names of the gap properties, which apply wherever they do.
        "grid-gap" => "gap",
        "grid-row-gap" => "row-gap",
        "grid-column-gap" => "column-gap",
        // print-color-adjust is still mostly written with Chromium's prefix.
        // color-adjust is the deprecated name of print-color-adjust (Firefox, older print CSS);
        // background-color-adjust is a non-standard name print resets write next to both.
        "-webkit-print-color-adjust" or "color-adjust" or "background-color-adjust" => "print-color-adjust",
        // Tailwind preflight and modern-normalize write tab-size with the Gecko prefix first.
        "-moz-tab-size" => "tab-size",
        // text-size-adjust is almost always written with the WebKit prefix (normalize.css).
        // normalize.css v3/v4 also writes the -ms- spelling (and some resets -moz-).
        "-webkit-text-size-adjust" or "-ms-text-size-adjust" or "-moz-text-size-adjust" => "text-size-adjust",
        // appearance resets are still written with both engine prefixes.
        "-webkit-appearance" or "-moz-appearance" => "appearance",
        "-webkit-backface-visibility" => "backface-visibility",
        // Resets and component libraries still disable selection with all three prefixes.
        "-webkit-user-select" or "-moz-user-select" or "-ms-user-select" => "user-select",
        // Bootstrap 3 and older resets write box-sizing with both engine prefixes first.
        "-webkit-box-sizing" or "-moz-box-sizing" => "box-sizing",
        // Bootstrap 3, Font Awesome 4 and older themes write the engine-prefixed spellings of
        // border-radius, box-shadow, transform and filter before (or instead of) the standard
        // name; they share its cascade slot, values, applicability and errors.
        // Chrome keeps only the -webkit- spellings; -moz-, -ms- and -o- ones are unknown properties it drops.
        "-webkit-border-radius" => "border-radius",
        "-webkit-box-shadow" => "box-shadow",
        "-webkit-transform" => "transform",
        "-webkit-filter" => "filter",
        "-webkit-transform-origin" => "transform-origin",
        "-webkit-clip-path" => "clip-path",
        "-webkit-backdrop-filter" => "backdrop-filter",
        // normalize.css 7 and Bootstrap 4's reboot write -webkit-text-decoration-skip:objects on a.
        "-webkit-text-decoration-skip" => "text-decoration-skip",
        // Bootstrap 4's reboot and Safari-era stylesheets write the text-decoration shorthand
        // and longhands with the WebKit prefix (abbr{-webkit-text-decoration:underline dotted}).
        "-webkit-text-decoration" or "-webkit-text-decoration-line" or "-webkit-text-decoration-color"
            or "-webkit-text-decoration-style" => name[8..],
        // Older stylesheets still write font-feature-settings with both engine prefixes.
        "-webkit-font-feature-settings" or "-moz-font-feature-settings" => "font-feature-settings",
        // Older stylesheets (Bootstrap 3 and many themes) still write -webkit-transition.
        "-webkit-transition" or "-webkit-transition-property" or "-webkit-transition-duration"
            or "-webkit-transition-timing-function" or "-webkit-transition-delay"
            or "-webkit-animation" or "-webkit-animation-name" or "-webkit-animation-duration"
            or "-webkit-animation-timing-function" or "-webkit-animation-delay"
            or "-webkit-animation-iteration-count" or "-webkit-animation-direction"
            or "-webkit-animation-fill-mode" or "-webkit-animation-play-state" => name[8..],
        // Logical sizing, corner radii and overflow map directly to their physical longhands
        // under FactsPDF's horizontal writing mode (another writing-mode fails FPDF1202). A corner radius
        // is marked as a left-to-right side (CssDeclaration.LeftToRight), which right-to-left content refuses.
        "inline-size" => "width",
        "block-size" => "height",
        "min-inline-size" => "min-width",
        "max-inline-size" => "max-width",
        "min-block-size" => "min-height",
        "max-block-size" => "max-height",
        "border-start-start-radius" => "border-top-left-radius",
        "border-start-end-radius" => "border-top-right-radius",
        "border-end-start-radius" => "border-bottom-left-radius",
        "border-end-end-radius" => "border-bottom-right-radius",
        "overflow-inline" => "overflow-x",
        "overflow-block" => "overflow-y",
        // Legacy -webkit- aliases that Chromium maps directly to standard properties already
        // modeled by FactsPDF.
        "-webkit-border-top-left-radius" or "-webkit-border-top-right-radius"
            or "-webkit-border-bottom-right-radius" or "-webkit-border-bottom-left-radius"
            or "-webkit-background-clip" or "-webkit-background-origin" or "-webkit-background-size"
            or "-webkit-align-content" or "-webkit-align-items" or "-webkit-align-self"
            or "-webkit-justify-content" or "-webkit-order"
            or "-webkit-flex" or "-webkit-flex-basis" or "-webkit-flex-direction"
            or "-webkit-flex-flow" or "-webkit-flex-grow" or "-webkit-flex-shrink" or "-webkit-flex-wrap"
            or "-webkit-transform-style" or "-webkit-perspective" => name[8..],
        _ => name
    };

    // Keeps the pooled array small; a larger declaration block allocates its own list.
    private const int MaxPooledDeclarations = 1024;
    [ThreadStatic] private static List<CssDeclaration>? pooledDeclarations;

    // The normalised value of a font matching longhand and the offset its declaration is reported
    // at (the first value token). font-family: the canonical list (FontFamilyNames). font-style:
    // normal, italic or oblique (oblique 0deg is upright; negative angles are unsupported).
    // font-stretch: a percentage ("75%"). font-weight: normal, bold, bolder, lighter or a number
    // from 1 to 1000. CSS-wide keywords pass through.
    // font-synthesis: none | [weight || style || small-caps || position]; the longhands: auto | none.
    // Returns the weight and style longhand values (null when the declaration does not set one).
    // small-caps and position are accepted: no small-caps or super/subscript face is ever synthesized.
    private static (string? Weight, string? Style, int Offset) SynthesisValues(string name, CssDeclarationNode node)
    {
        var words = new List<string>();
        var offset = node.Span.Start;
        foreach (var component in node.Values)
        {
            if (component is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) continue;
            if (words.Count == 0) offset = component.Span.Start;
            words.Add(component is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } word } ? word.Value.ToLowerInvariant() : "");
        }
        if (words.Count == 1 && Wide(words[0]))
            return name switch { "font-synthesis-weight" => (words[0], null, offset), "font-synthesis-style" => (null, words[0], offset), _ => (words[0], words[0], offset) };
        if (name != "font-synthesis")
        {
            if (words.Count == 1 && words[0] is "auto" or "none")
                return name == "font-synthesis-weight" ? (words[0], null, offset) : (null, words[0], offset);
            throw new FactsPdfException("FPDF1202", $"{name} requires auto or none.", offset);
        }
        if (words.Count == 1 && words[0] == "none") return ("none", "none", offset);
        if (words.Count is >= 1 and <= 4 && words.All(w => w is "weight" or "style" or "small-caps" or "position") && words.Distinct().Count() == words.Count)
            return (words.Contains("weight") ? "auto" : "none", words.Contains("style") ? "auto" : "none", offset);
        throw new FactsPdfException("FPDF1202", "font-synthesis requires none or one or more of weight, style, small-caps and position.", offset);
    }

    private static (string Value, int Offset) FontMatchingValue(string name, CssDeclarationNode node)
    {
        var values = new List<CssSyntaxComponent>(node.Values.Count);
        foreach (var component in node.Values)
            if (component is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) values.Add(component);
        if (values.Count == 0) throw new FactsPdfException("FPDF1202", "Empty CSS declaration.", node.Span.Start);
        var offset = values[0].Span.Start;
        var first = values[0] is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } word } ? word.Value.ToLowerInvariant() : null;
        if (values.Count == 1 && first is not null && Wide(first)) return (first, offset);
        switch (name)
        {
            case "font-family":
                if (!FamilyList(node))
                    throw new FactsPdfException("FPDF1202",
                        "font-family supports only a comma-separated list of family names (strings or identifiers) and generic families.", offset);
                var entries = new List<(string Name, bool Quoted)>();
                var words = new List<string>();
                foreach (var component in values)
                {
                    var token = ((CssTokenComponent)component).Token;
                    if (token.Kind == CssSyntaxTokenKind.String) entries.Add((FontFamilyNames.Fold(token.Value), true));
                    else if (token.Kind == CssSyntaxTokenKind.Ident) words.Add(FontFamilyNames.Fold(token.Value));
                    else if (token.Kind == CssSyntaxTokenKind.Comma && words.Count > 0) { entries.Add((string.Join(' ', words), false)); words.Clear(); }
                }
                if (words.Count > 0) entries.Add((string.Join(' ', words), false));
                return (FontFamilyNames.Format(entries), offset);
            case "font-style":
                if (values.Count == 1 && first is "normal" or "italic") return (first, offset);
                if (first == "oblique" && values.Count <= 2)
                {
                    if (values.Count == 1) return ("oblique", offset);
                    var angle = CssFontFace.Angle(values[1]);
                    if (angle is >= -90 and <= 90)
                    {
                        if (angle < 0)
                            throw new FactsPdfException("FPDF1202", "font-style: oblique with a negative angle (a backslant) is not supported.", values[1].Span.Start);
                        return (angle > 0 ? "oblique" : "normal", offset);
                    }
                }
                throw new FactsPdfException("FPDF1202", "font-style requires normal, italic or oblique with an optional angle from 0deg to 90deg.", offset);
            case "font-stretch":
                if (values.Count == 1 && first is not null && CssFontFace.StretchKeyword(first) is { } keyword)
                    return (keyword.ToString(System.Globalization.CultureInfo.InvariantCulture) + "%", offset);
                if (values.Count == 1 && values[0] is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Percentage } percent }
                    && double.TryParse(percent.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var stretch)
                    && stretch is >= 0 and <= 1000)
                    return (stretch.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "%", offset);
                throw new FactsPdfException("FPDF1202", "font-stretch requires a keyword (ultra-condensed to ultra-expanded) or a non-negative percentage.", offset);
            default: // font-weight
                if (values.Count == 1 && first is "normal" or "bold" or "bolder" or "lighter") return (first, offset);
                if (values.Count == 1 && values[0] is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Number } number }
                    && double.TryParse(number.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var weight)
                    && weight is >= 1 and <= 1000)
                    return (weight.ToString("R", System.Globalization.CultureInfo.InvariantCulture), offset);
                throw new FactsPdfException("FPDF1202", "font-weight requires normal, bold, bolder, lighter or a number from 1 to 1000.", offset);
        }
    }

    // revert and revert-layer (no cascade layers exist, so it reverts like revert) roll back the
    // author origin; the cascade discards such a winner (CssStylesheets.Compute).
    private static bool Wide(string text) => text is "inherit" or "initial" or "unset" or "revert" or "revert-layer";

    // The only value each property accepts: the initial value, which the report renderer's
    // normal flow already produces (no positioning, floats, clipping, hiding, stacking,
    // transparency, shadows, transforms, filters or background images). CSS-wide keywords
    // also compute to it, since nothing else can be declared.
    private static string? InitialOnlyValue(string name) => name switch
    {
        // position, the box offsets, z-index, float and clear are compiled below.
        "filter" => "none",
        // Compositing and clipping resets: nothing is blended, isolated or clipped.
        "backdrop-filter" => "none",
        "mix-blend-mode" => "normal",
        "isolation" => "auto",
        // Font tuning resets (Tailwind preflight writes font-feature-settings and
        // font-variation-settings as normal on html): the renderer applies no OpenType
        // features, variation axes, optical sizing or aspect adjustment beyond the font as
        // given, which is exactly what these initial values ask for.
        "font-feature-settings" or "font-variation-settings" or "font-variant-ligatures"
            or "font-variant-numeric" => "normal",
        // The remaining font-variant longhands and the font-variant shorthand at normal
        // (email and print templates reset them) ask for no small caps, East Asian forms,
        // alternates or sub/superscript glyphs, which the renderer never substitutes.
        "font-variant" or "font-variant-east-asian"
            or "font-variant-alternates" or "font-variant-position" => "normal",
        // Font language, emoji and colour-palette selection at normal (the font's own default)
        // and no emphasis marks are handled by their own compiler branch: the renderer applies no
        // language-specific glyph forms, emoji presentation switches or palettes.
        "font-language-override" or "font-variant-emoji" or "font-palette" => "normal",
        "font-optical-sizing" => "auto",
        "font-size-adjust" => "none",
        // Writing-mode resets at their initial value: text is laid out in horizontal lines and never
        // isolated, overridden, rotated or combined, so normal, horizontal-tb, mixed and none ask
        // for exactly that; isolate, vertical-rl and the rest fail FPDF1202.
        "unicode-bidi" => "normal",
        "writing-mode" => "horizontal-tb",
        "text-orientation" => "mixed",
        "text-combine-upright" => "none",
        // Overflow and fragment resets: no box clips its overflow (overflow stays visible), so
        // text-overflow:clip and line-clamp:none ask for nothing, and a box split across pages
        // already paints as slices, which is what box-decoration-break:slice describes.
        "line-clamp" or "-webkit-line-clamp" => "none",
        "box-decoration-break" or "-webkit-box-decoration-break" => "slice",
        // Named pages: every page has the one geometry and furniture of the writer's options (and the
        // unnamed @page rule), so only the initial page:auto asks for what is printed; a page name would
        // force a page break wherever it changes and apply its own @page size and margins.

        // Transform, masking and float-shape resets: like transform:none, the individual
        // transforms and perspective at none and transform-style:flat move nothing; no mask or
        // float shape is ever applied, so none asks for exactly what is drawn.
        "rotate" or "perspective" => "none",
        "transform-style" => "flat",
        "mask" or "mask-image" or "-webkit-mask" or "-webkit-mask-image" => "none",
        "shape-outside" => "none",
        // Typography resets: no hanging punctuation, no hyphenation character choice (nothing
        // is hyphenated automatically), no CJK spacing trim beyond the font and underlines at
        // the renderer's own position are exactly what is drawn.
        "hanging-punctuation" => "none",
        "hyphenate-character" or "text-underline-position" => "auto",
        "text-spacing-trim" => "normal",
        // Background and container resets: no background image is ever painted (only
        // background-image:none is accepted), so it neither stays fixed across pages, nor blends,
        // nor needs an origin box; no container query is evaluated, so no element is a container.
        "background-attachment" => "scroll",
        "background-blend-mode" => "normal",
        "background-origin" => "padding-box",
        "container-type" => "normal",
        "container" => "none",
        // Aspect-ratio and mask longhand resets: images always keep their pixel ratio and other
        // boxes have none, which is aspect-ratio:auto; with no mask ever applied (only mask:none
        // is accepted), the mask longhands at their initial values describe exactly that.
        "mask-size" => "auto",
        "mask-repeat" => "repeat",
        "mask-origin" or "mask-clip" => "border-box",
        "mask-mode" => "match-source",
        "mask-composite" => "add",
        "mask-type" => "luminance",
        // Animation timeline and view-transition resets: no animation ever runs (animations are
        // validated and dropped) and the page is never scrolled or navigated, so the default
        // document timeline, no named scroll or view timeline and no view-transition name are
        // exactly what is drawn.
        "animation-composition" => "replace",
        "animation-timeline" or "view-timeline-inset" => "auto",
        "animation-range" or "animation-range-start" or "animation-range-end" => "normal",
        "scroll-timeline" or "scroll-timeline-name" or "view-timeline" or "view-timeline-name"
            or "timeline-scope" or "view-transition-name" or "view-transition-class" => "none",
        "scroll-timeline-axis" or "view-timeline-axis" => "block",
        // Anchor positioning and top-layer resets: every box stays in normal flow (only
        // position:static is accepted) and nothing is promoted to a top layer, so no anchor name,
        // anchor scope, position area or fallback list and overlay:none describe what is drawn.
        "anchor-name" or "anchor-scope" or "position-area" or "position-try"
            or "position-try-fallbacks" or "overlay" => "none",
        "position-try-order" => "normal",
        // Screen and UI resets: no size is ever interpolated (nothing animates), focus and
        // reading order follow the document, form fields keep their fixed sizing, colours are
        // never mapped to a high-dynamic-range display and no text caret is drawn.
        "interpolate-size" => "numeric-only",
        "reading-flow" => "normal",
        "field-sizing" => "fixed",
        "dynamic-range-limit" => "no-limit",
        "caret" or "caret-animation" or "caret-shape" => "auto",
        // Text box and paint resets: lines break greedily (text-wrap-style:auto), line boxes
        // keep the font's full ascent and descent (no text-box trimming), glyphs are filled
        // without a stroke to reorder and no MathML layout is applied.
        "text-wrap-style" or "text-box-edge" => "auto",
        "text-box-trim" => "none",
        "text-box" or "paint-order" or "math-style" or "math-shift" => "normal",
        // Intrinsic-size and transform-box resets: size containment never applies (only
        // contain:none and content-visibility:visible are accepted), so no fallback intrinsic
        // size is used, and with only transform:none accepted the transform box is never consulted.
        "contain-intrinsic-size" or "contain-intrinsic-width" or "contain-intrinsic-height"
            or "contain-intrinsic-block-size" or "contain-intrinsic-inline-size" => "none",
        "transform-box" => "view-box",
        // Border images: with no border image every border is painted from its style, width and
        // colour, which is what none asks for.
        "border-image" or "border-image-source" => "none",
        // Legacy and containment resets: zoom:normal (or 1/100%, below) scales nothing;
        // contain:none and content-visibility:visible skip nothing; line breaking, justification
        // and image interpolation at auto are already the renderer's own choice.
        "zoom" => "normal",
        "contain" => "none",
        "content-visibility" => "visible",
        "image-rendering" => "auto",
        // Motion path and drop cap resets: no box is ever placed along a path (only transform:none
        // and position:static are accepted) and no first letter is enlarged into a drop cap.
        // text-emphasis-color is compiled by the emphasis branch instead.
        "offset-path" => "none",
        "offset-rotate" or "offset-anchor" => "auto",
        "initial-letter" => "normal",
        _ => null
    };

    // The value of a counter-reset, counter-increment or counter-set: none, a CSS-wide keyword, or one or
    // more counter names (case-sensitive custom identifiers) each with an optional integer, as "name value"
    // pairs separated by spaces.
    private static string CounterList(CssDeclarationNode node, int defaultValue)
    {
        var pairs = new System.Text.StringBuilder();
        string? name = null;
        var count = 0;
        var any = false;
        void Finish(int value)
        {
            if (name is null) return;
            if (pairs.Length > 0) pairs.Append(' ');
            pairs.Append(name).Append(' ').Append(value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            name = null;
        }
        for (var i = 0; i < node.Values.Count; i++)
        {
            var component = node.Values[i];
            if (component is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) continue;
            any = true;
            if (component is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } word })
            {
                Finish(defaultValue);
                var lower = word.Value.ToLowerInvariant();
                if (Wide(lower) || lower is "none" or "default")
                {
                    if (count == 0 && i == LastValue(node) && lower != "default") return lower;
                    throw new FactsPdfException("FPDF1202", "A counter name cannot be none, default or a CSS-wide keyword; none and the CSS-wide keywords stand alone.", component.Span.Start);
                }
                if (word.Value.Any(char.IsWhiteSpace))
                    throw new FactsPdfException("FPDF1202", "A counter name cannot contain white space.", component.Span.Start);
                name = word.Value;
                count++;
                continue;
            }
            if (component is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Number, IsInteger: true } number } && name is not null
                && long.TryParse(number.Value, System.Globalization.NumberStyles.AllowLeadingSign,
                    System.Globalization.CultureInfo.InvariantCulture, out var parsed))
            {
                Finish((int)Math.Clamp(parsed, int.MinValue, int.MaxValue));
                continue;
            }
            throw new FactsPdfException("FPDF1202",
                "Counter properties take none or counter names with optional integers.", component.Span.Start);
        }
        if (!any) throw new FactsPdfException("FPDF1202", "Empty CSS declaration.", node.Span.Start);
        Finish(defaultValue);
        return pairs.ToString();
    }

    // The index of the last non-whitespace component of a declaration value.
    private static int LastValue(CssDeclarationNode node)
    {
        for (var i = node.Values.Count - 1; i >= 0; i--)
            if (node.Values[i] is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) return i;
        return -1;
    }

    // Every property the cascade models, by a name Property() maps to its slot. Properties FactsPDF does not
    // model are never anything but their initial value, which is what all would give them.
    private static readonly string[] AllProperties =
    [
        "position", "top", "right", "bottom", "left", "z-index",
        "font-size", "font-weight", "font-style", "font-stretch", "font-variant-caps", "font-family", "font-synthesis-weight", "font-synthesis-style", "font-kerning", "text-rendering", "color", "line-height", "text-align", "text-align-last",
        "border-collapse", "border-spacing", "caption-side", "empty-cells", "orphans", "widows", "white-space", "overflow-wrap", "word-break", "text-indent",
        "letter-spacing", "word-spacing", "text-transform", "hyphens", "display", "content", "quotes", "flex-direction",
        "flex-wrap", "justify-content", "align-items", "align-self", "align-content", "flex-grow", "flex-shrink", "flex-basis",
        "column-gap", "row-gap", "order", "grid-template-columns", "justify-items", "justify-self", "clip-path", "-webkit-text-stroke-width", "-webkit-text-stroke-color", "text-emphasis-style", "text-emphasis-color",
        "grid-template-rows", "grid-template-areas", "grid-auto-rows", "grid-auto-columns", "grid-auto-flow",
        "grid-row-start", "grid-row-end", "grid-column-start", "grid-column-end",
        "column-count", "column-width", "column-rule-width", "column-rule-style", "column-rule-color", "column-span", "column-fill",
        "list-style-type", "list-style-position", "text-decoration-line", "text-decoration-color", "text-shadow",
        "text-decoration-style", "text-decoration-thickness", "text-underline-offset", "border-top-left-radius",
        "border-top-right-radius", "border-bottom-right-radius", "border-bottom-left-radius", "margin-top",
        "margin-bottom", "margin-left", "margin-right", "break-before", "break-after", "break-inside", "width",
        "min-width", "max-width", "min-height", "height", "max-height", "box-sizing", "outline-width",
        "outline-style", "outline-color", "outline-offset", "padding-top", "padding-right", "padding-bottom",
        "padding-left", "background-color", "background-clip", "background-image", "background-size", "background-position", "background-repeat", "border-top-width", "border-right-width",
        "border-bottom-width", "border-left-width", "border-top-style", "border-right-style",
        "border-bottom-style", "border-left-style", "border-top-color", "border-right-color",
        "border-bottom-color", "border-left-color", "table-layout", "float", "clear", "object-fit", "object-position",
        "counter-reset", "counter-increment", "counter-set", "vertical-align",
        "opacity", "transform", "transform-origin", "box-shadow", "translate", "scale", "overflow-clip-margin"
    ];

    private static void CompileAll(CssDeclarationNode node, CssBudget budget, int fixedOrder, List<CssDeclaration> output)
    {
        var keyword = FirstIdent(node);
        var components = 0;
        for (var i = 0; i < node.Values.Count; i++)
            if (node.Values[i] is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) components++;
        if (components != 1 || keyword is null || !Wide(keyword))
            throw new FactsPdfException("FPDF1202",
                "all takes initial, inherit, unset, revert or revert-layer.", node.Span.Start);
        var order = fixedOrder != 0 ? fixedOrder : budget.Declaration(node.Span.Start);
        foreach (var property in AllProperties)
            output.Add(CssDeclaration.Create(Property(property, node.Span.Start), "all", keyword, node.Important, order, node.Span.Start));
    }

    // A background layer property is valid when its grammar (a superset of Chrome's) matches; a
    // value it proves invalid is dropped by every browser, so strict mode fails it.
    private static void ValidateBackgroundLayer(CssDeclarationNode node, string name)
    {
        if (CssSpecValidity.InvalidDeclaration(node.Name, name, node.Values))
            throw new FactsPdfException("FPDF1202", $"Invalid {name} value.", node.Span.Start);
    }

    // The computed clip keyword of a validated background-clip value: the first list item, or the
    // CSS-wide keyword that is the whole value. text and border-area paint the colour in glyph or
    // border shapes, which no report box does.
    private static string BackgroundClipKeyword(CssDeclarationNode node)
    {
        var keyword = FirstIdent(node) ?? throw new FactsPdfException("FPDF1202", "Invalid background-clip value.", node.Span.Start);
        if (keyword is "border-box" or "padding-box" or "content-box" || Wide(keyword)) return keyword;
        throw new FactsPdfException("FPDF1202",
            $"background-clip supports border-box, padding-box and content-box; '{keyword}' is not rendered.", node.Span.Start);
    }

    private static void ValidateInitialOnly(string name, string initial, CssDeclarationNode node)
    {
        // Exactly one component, a token; checked on the raw values so a function such as
        // rotate() or url() gets this message rather than a colour or box-value one.
        CssSyntaxComponent? value = null;
        var count = 0;
        for (var i = 0; i < node.Values.Count; i++)
            if (node.Values[i] is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace })
            { value ??= node.Values[i]; count++; }
        if (count == 1 && value is CssTokenComponent { Token: var token })
        {
            if (token.Kind == CssSyntaxTokenKind.Ident)
            {
                var term = token.Value.ToLowerInvariant();
                if (Wide(term) || term == initial) return;
            }
            if (name is "opacity" or "zoom" && OpaqueAlpha(token)) return;
        }
        throw new FactsPdfException("FPDF1202",
            $"{name} supports only {initial}: the report renderer does not implement other values.",
            value?.Span.Start ?? node.Span.Start);
    }

    private static bool IsInteractionOnly(string name) =>
        name is "cursor" or "pointer-events" or "user-select" or "resize" or "print-color-adjust"
            or "-webkit-font-smoothing" or "-moz-osx-font-smoothing"
            or "text-size-adjust" or "appearance" or "backface-visibility" or "touch-action"
            or "will-change" or "transition" or "transition-property" or "transition-duration"
            or "transition-timing-function" or "transition-delay" or "transition-behavior"
            or "animation" or "animation-name" or "animation-duration" or "animation-timing-function"
            or "animation-delay" or "animation-iteration-count" or "animation-direction"
            or "animation-fill-mode" or "animation-play-state"
            or "scroll-behavior" or "overscroll-behavior" or "overscroll-behavior-x"
            or "overscroll-behavior-y" or "overscroll-behavior-inline" or "overscroll-behavior-block"
            or "overflow-anchor" or "-webkit-overflow-scrolling" or "scrollbar-width"
            or "caret-color" or "accent-color" or "-webkit-tap-highlight-color" or "scrollbar-color"
            or "scrollbar-gutter" or "color-scheme" or "forced-color-adjust"
            or "-webkit-user-drag" or "-webkit-touch-callout" or "-ms-overflow-style"
            // Aural rendering only (CSS Speech); icon-font stylesheets write speak:none or never.
            or "speak"
            // Hints the renderer already satisfies: it synthesizes no small-caps or super/subscript
            // face and never breaks an underline around descenders (see the keyword arms).
            or "font-synthesis-small-caps" or "font-synthesis-position"
            or "text-decoration-skip-ink" or "text-decoration-skip"
            // Validated with the keyword arm and pairs below, then compiled for the cascade (QuotesValue).
            or "quotes"
        // Scroll-into-view offsets (docs and utility stylesheets write scroll-margin-top on
        // anchored headings): a PDF page is never scrolled, so the offsets are validated and
        // dropped.
        || ScrollOffsetSides(name) > 0
        // Scroll snapping only steers where a scroll container comes to rest.
        || name is "scroll-snap-type" or "scroll-snap-align" or "scroll-snap-stop";

    // The keyword values of each interaction-only property (CSS UI 4; pointer-events also
    // takes the SVG keywords). cursor images (url(...) with a fallback) are not accepted.
    private static bool InteractionKeyword(string name, string term) => name switch
    {
        "cursor" => term is "auto" or "default" or "none" or "context-menu" or "help" or "pointer"
            or "progress" or "wait" or "cell" or "crosshair" or "text" or "vertical-text" or "alias"
            or "copy" or "move" or "no-drop" or "not-allowed" or "grab" or "grabbing" or "e-resize"
            or "n-resize" or "ne-resize" or "nw-resize" or "s-resize" or "se-resize" or "sw-resize"
            or "w-resize" or "ew-resize" or "ns-resize" or "nesw-resize" or "nwse-resize"
            or "col-resize" or "row-resize" or "all-scroll" or "zoom-in" or "zoom-out",
        "pointer-events" => term is "auto" or "none" or "visiblepainted" or "visiblefill"
            or "visiblestroke" or "visible" or "painted" or "fill" or "stroke" or "all",
        "user-select" => term is "auto" or "text" or "none" or "contain" or "all",
        "resize" => term is "none" or "both" or "horizontal" or "vertical" or "block" or "inline",
        // economy only permits a user agent to adjust colours; backgrounds and colours are
        // always painted exactly as declared, which both keywords allow.
        "print-color-adjust" => term is "exact" or "economy",
        // Screen rasteriser hints (the WebKit and Gecko macOS font-smoothing switches). A PDF
        // stores glyph outlines and the viewer chooses anti-aliasing and hinting, so no keyword
        // changes the file. text-rendering is a real property (optimizeSpeed turns ligatures off).
        "-webkit-font-smoothing" => term is "auto" or "none" or "antialiased" or "subpixel-antialiased",
        "-moz-osx-font-smoothing" => term is "auto" or "grayscale",
        // Mobile browsers' automatic font inflation; a PDF page is never inflated.
        "text-size-adjust" => term is "auto" or "none",
        // Native form-control styling (CSS UI 4 keywords and compat values). The renderer
        // draws no native widgets, so every element already paints as appearance:none.
        "appearance" => term is "none" or "auto" or "base" or "menulist-button" or "textfield"
            or "searchfield" or "textarea" or "push-button" or "slider-horizontal" or "checkbox"
            or "radio" or "square-button" or "menulist" or "listbox" or "meter"
            or "progress-bar" or "button",
        // Only a 3D-transformed element can show its back face; transform accepts only none.
        "backface-visibility" => term is "visible" or "hidden",
        // Which touch gestures a screen handles; a PDF page has no touch input.
        "touch-action" => term is "auto" or "none" or "manipulation" or "pan-x" or "pan-y"
            or "pan-left" or "pan-right" or "pan-up" or "pan-down" or "pinch-zoom",
        // Scroll-container behaviour (CSSOM View, Overscroll Behavior, Scroll Anchoring,
        // Scrollbars Styling, WebKit momentum scrolling). A PDF page never scrolls: overflow
        // accepts only visible, so no box is a scroll container and no keyword changes the page.
        // The overscroll-behavior shorthand takes one keyword here, like touch-action.
        "scroll-behavior" => term is "auto" or "smooth",
        "overscroll-behavior" or "overscroll-behavior-x" or "overscroll-behavior-y"
            or "overscroll-behavior-inline" or "overscroll-behavior-block" => term is "auto" or "contain" or "none",
        "overflow-anchor" => term is "auto" or "none",
        "-webkit-overflow-scrolling" => term is "auto" or "touch",
        "scrollbar-width" => term is "auto" or "thin" or "none",
        // Screen-only UI colours and scrollbar space: the text caret, native form-control
        // accents, the WebKit tap flash and scrollbar paint. A PDF page has no caret, native
        // control, tap or scrollbar, so auto and any colour (validated, never painted) are dropped.
        "caret-color" or "accent-color" or "scrollbar-color" => term == "auto",
        "scrollbar-gutter" => term is "auto" or "stable",
        // Screen colour-scheme hints: color-scheme lets a browser pick dark UA defaults and
        // forced-color-adjust opts out of a forced high-contrast palette. A PDF page has no
        // preferred or forced scheme and paints every colour exactly as declared.
        "color-scheme" => term is "normal" or "light" or "dark",
        "forced-color-adjust" => term is "auto" or "none" or "preserve-parent-color",
        // WebKit drag-and-drop and the iOS long-press callout, and the legacy Edge/IE scrollbar
        // style: a PDF page has no pointer drag, touch callout or scrollbar.
        "-webkit-user-drag" => term is "auto" or "element" or "none",
        "-webkit-touch-callout" => term is "default" or "none",
        "-ms-overflow-style" => term is "auto" or "none" or "scrollbar" or "-ms-autohiding-scrollbar",
        // CSS Speech keywords plus the CSS 2 aural values icon fonts still write; a PDF page is
        // not spoken by the renderer.
        "speak" => term is "auto" or "never" or "always" or "none" or "normal" or "spell-out",
        // Only the values the renderer already honours: skip-ink auto leaves ink skipping to the
        // renderer (which does none) and none forbids it. text-decoration-skip-ink:all still fails.
        "text-decoration-skip-ink" => term is "auto" or "none",
        // font-synthesis-small-caps and -position (CSS Fonts 4): none forbids a synthesized
        // small-caps or super/subscript face, and none is ever made; auto asks for one and fails.
        // font-synthesis, -weight and -style are real properties (FontMatchingValue).
        "font-synthesis-small-caps" or "font-synthesis-position" => term == "none",
        "quotes" => term is "auto" or "none" or "match-parent",
        // Legacy text-decoration-skip, which Chrome does not implement: an inline image never
        // carries its parent's decoration (objects), and Chrome paints none and auto the same way.
        // ink, spaces, edges and box-decoration ask for gaps the renderer never draws, so they fail.
        "text-decoration-skip" => term is "none" or "auto" or "objects",
        "scroll-snap-type" => term is "none" or "x" or "y" or "block" or "inline" or "both",
        "scroll-snap-align" => term is "none" or "start" or "end" or "center",
        "scroll-snap-stop" => term is "normal" or "always",
        _ => false
    };

    private static bool OnlyStrings(CssDeclarationNode node)
    {
        for (var i = 0; i < node.Values.Count; i++)
            if (node.Values[i] is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace or CssSyntaxTokenKind.String })
                return false;
        return true;
    }

    private static void ValidateInteractionOnly(string name, CssDeclarationNode node)
    {
        CssSyntaxComponent? value = null;
        var count = 0;
        for (var i = 0; i < node.Values.Count; i++)
            if (node.Values[i] is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace })
            { value ??= node.Values[i]; count++; }
        if (count == 1 && value is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } token })
        {
            var term = token.Value.ToLowerInvariant();
            if (Wide(term) || InteractionKeyword(name, term)) return;
        }
        // will-change is a compositor hint: auto, or a comma list of animateable features
        // (transform, opacity, scroll-position, contents, ...). A static page never changes.
        if (name == "will-change" && WillChangeList(node)) return;
        // transform-origin only moves the point a transform pivots around; the only accepted
        // transform is none, so no box is ever moved and a well-formed origin changes nothing.
        if (name == "transform-origin" && TransformOrigin(node)) return;
        // Transitions only animate a change of computed value on screen; a written PDF page
        // is never restyled, so a well-formed transition list is validated and dropped.
        if (IsTransition(name) && TransitionList(name, node)) return;
        // Animations only run on screen; a written PDF page shows no keyframe, so a well-formed
        // animation list is validated and dropped (@keyframes rules are dropped likewise).
        if (IsAnimation(name) && AnimationList(name, node)) return;
        if (name is "caret-color" or "accent-color" or "-webkit-tap-highlight-color" or "scrollbar-color"
            && UiColours(node, name == "scrollbar-color" ? 2 : 1)) return;
        // color-scheme also takes a list of scheme names with one leading or trailing "only".
        if (name == "color-scheme" && ColorSchemeList(node)) return;
        // scrollbar-gutter also takes stable both-edges (either order).
        if (name == "scrollbar-gutter" && ScrollbarGutterBothEdges(node)) return;
        // scroll-margin* take one to four lengths (one or two for the axis pairs, one for a side);
        // scroll-padding* take auto or non-negative lengths and percentages.
        if (ScrollOffsetSides(name) is > 0 and var sides && count >= 1 && count <= sides && ScrollOffsets(name, node)) return;
        // scroll-snap-type also takes an axis then mandatory or proximity; scroll-snap-align
        // also takes a block then an inline alignment.
        if (count == 2 && name is "scroll-snap-type" or "scroll-snap-align" && ScrollSnapPair(name, node)) return;
        // quotes also takes one or more pairs of strings (open and close marks per level).
        if (name == "quotes" && count >= 2 && count % 2 == 0 && OnlyStrings(node)) return;
        // tab-size takes a non-negative number of spaces or a non-negative length.
        if (count == 1 && name == "tab-size" && value is CssTokenComponent { Token: var tab } && TabSize(tab)) return;
        // text-size-adjust also takes a non-negative percentage (text-size-adjust:100%).
        if (count == 1 && name == "text-size-adjust"
            && value is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Percentage } percentage }
            && double.TryParse(percentage.Value, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var amount)
            && amount >= 0 && double.IsFinite(amount))
            return;
        throw new FactsPdfException("FPDF1202",
            $"{name} supports only {(name is "caret-color" or "accent-color" ? "auto or a colour" : name == "-webkit-tap-highlight-color" ? "a colour" : name == "scrollbar-color" ? "auto or two colours (thumb and track)" : name == "scrollbar-gutter" ? "auto, stable or stable both-edges" : name == "color-scheme" ? "normal, or scheme names such as light dark with an optional only" : name == "text-size-adjust" ? "auto, none or a non-negative percentage" : name == "tab-size" ? "a non-negative number or length" : ScrollOffsetSides(name) > 0 ? ScrollOffsetForm(name) : name == "scroll-snap-type" ? "none, or an axis with an optional mandatory or proximity" : name == "scroll-snap-align" ? "one or two of none, start, end or center" : name == "text-decoration-skip-ink" ? "auto or none" : name == "text-decoration-skip" ? "none, auto or objects" : name.StartsWith("font-synthesis", StringComparison.Ordinal) ? "none" : name == "font-kerning" ? "auto or none" : name == "quotes" ? "auto, none, match-parent or pairs of strings" : name == "font-family" ? "a comma-separated list of family names (strings or identifiers) and generic families" : name == "will-change" ? "auto or a comma-separated list of property names" : name == "transform-origin" ? "one or two positions (left, center, right, top, bottom, a length or a percentage) and an optional length" : IsTransition(name) ? TransitionForm(name) : IsAnimation(name) ? AnimationForm(name) : "a single keyword")}: it does not change the PDF page, so the declaration is validated and dropped.",
            value?.Span.Start ?? node.Span.Start);
    }

    private static bool ScrollSnapPair(string name, CssDeclarationNode node)
    {
        string? first = null;
        for (var i = 0; i < node.Values.Count; i++)
        {
            if (node.Values[i] is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) continue;
            if (node.Values[i] is not CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } token }) return false;
            var term = token.Value.ToLowerInvariant();
            if (first is null) { first = term; continue; }
            return name == "scroll-snap-type"
                ? first is "x" or "y" or "block" or "inline" or "both" && term is "mandatory" or "proximity"
                : first is "none" or "start" or "end" or "center" && term is "none" or "start" or "end" or "center";
        }
        return false;
    }

    // How many components a scroll-margin or scroll-padding name takes (0: not one of them).
    private static int ScrollOffsetSides(string name)
    {
        if (!name.StartsWith("scroll-margin", StringComparison.Ordinal)
            && !name.StartsWith("scroll-padding", StringComparison.Ordinal)) return 0;
        var side = name[(name[7] == 'm' ? "scroll-margin".Length : "scroll-padding".Length)..];
        return side switch
        {
            "" => 4,
            "-inline" or "-block" => 2,
            "-top" or "-right" or "-bottom" or "-left" or "-inline-start" or "-inline-end"
                or "-block-start" or "-block-end" => 1,
            _ => 0
        };
    }

    private static string ScrollOffsetForm(string name)
    {
        var sides = ScrollOffsetSides(name);
        var many = sides switch { 1 => "one", 2 => "one or two", _ => "one to four" };
        return name[7] == 'm'
            ? $"{many} length{(sides == 1 ? "" : "s")}"
            : $"{many} of auto or a non-negative length or percentage";
    }

    // Each component of a scroll-margin (any length or zero) or scroll-padding (auto, zero, a
    // non-negative length or percentage) declaration; the caller has checked the count.
    private static bool ScrollOffsets(string name, CssDeclarationNode node)
    {
        var padding = name[7] == 'p';
        for (var i = 0; i < node.Values.Count; i++)
        {
            if (node.Values[i] is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) continue;
            if (node.Values[i] is not CssTokenComponent { Token: var token }) return false;
            if (padding && token.Kind == CssSyntaxTokenKind.Ident && token.Value.Equals("auto", StringComparison.OrdinalIgnoreCase))
                continue;
            var length = token.Kind == CssSyntaxTokenKind.Dimension
                && token.Unit?.ToLowerInvariant() is "px" or "pt" or "pc" or "in" or "cm" or "mm" or "q"
                    or "em" or "rem" or "ex" or "ch" or "lh" or "rlh" or "vh" or "vw" or "vmin" or "vmax";
            var kind = token.Kind == CssSyntaxTokenKind.Number || length
                || padding && token.Kind == CssSyntaxTokenKind.Percentage;
            if (!kind || !double.TryParse(token.Value, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var amount) || !double.IsFinite(amount))
                return false;
            // A bare number is only allowed as zero; padding is never negative.
            if (token.Kind == CssSyntaxTokenKind.Number && !ZeroNumber(token.Value) || padding && amount < 0) return false;
        }
        return true;
    }

    // One or two positions (a horizontal then a vertical, or keywords in either order) and an
    // optional third length (the z offset).
    private static bool TransformOrigin(CssDeclarationNode node)
    {
        var count = 0;
        var first = 0;
        for (var i = 0; i < node.Values.Count; i++)
        {
            if (node.Values[i] is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) continue;
            if (node.Values[i] is not CssTokenComponent { Token: var token } || ++count > 3) return false;
            // 1 horizontal keyword, 2 vertical keyword, 3 center, 4 length, 5 percentage.
            var kind = OriginComponent(token);
            if (kind == 0) return false;
            if (count == 3) { if (kind != 4) return false; continue; }
            if (count == 1) { first = kind; continue; }
            // After a vertical keyword the second is horizontal (a keyword or center); after
            // center anything goes; otherwise the second is vertical.
            if (first == 2 ? kind is 2 or 4 or 5 : first != 3 && kind == 1) return false;
        }
        return count > 0;
    }

    private static int FirstComponentOffset(CssDeclarationNode node)
    {
        for (var i = 0; i < node.Values.Count; i++)
            if (node.Values[i] is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) return node.Values[i].Span.Start;
        return node.Span.Start;
    }

    private static int NonWhitespaceCount(CssDeclarationNode node)
    {
        var count = 0;
        for (var i = 0; i < node.Values.Count; i++)
            if (node.Values[i] is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) count++;
        return count;
    }

    // The lower-cased terms of a validated transform-origin (see TransformOrigin), a bare zero as 0.
    private static List<string> OriginTerms(CssDeclarationNode node)
    {
        var terms = new List<string>(3);
        for (var i = 0; i < node.Values.Count; i++)
        {
            if (node.Values[i] is not CssTokenComponent { Token: var token } || token.Kind == CssSyntaxTokenKind.Whitespace) continue;
            terms.Add(token.Kind switch
            {
                CssSyntaxTokenKind.Number => "0",
                CssSyntaxTokenKind.Percentage => token.Value + "%",
                CssSyntaxTokenKind.Dimension => (token.Value + token.Unit).ToLowerInvariant(),
                _ => token.Value.ToLowerInvariant()
            });
        }
        return terms;
    }

    private static int OriginComponent(CssSyntaxToken token)
    {
        if (token.Kind == CssSyntaxTokenKind.Ident)
            return token.Value.ToLowerInvariant() switch
            {
                "left" or "right" => 1,
                "top" or "bottom" => 2,
                "center" => 3,
                _ => 0,
            };
        var length = token.Kind == CssSyntaxTokenKind.Dimension
            && token.Unit?.ToLowerInvariant() is "px" or "pt" or "pc" or "in" or "cm" or "mm" or "q"
                or "em" or "rem" or "ex" or "ch" or "lh" or "rlh" or "vh" or "vw" or "vmin" or "vmax";
        if (!length && token.Kind is not (CssSyntaxTokenKind.Number or CssSyntaxTokenKind.Percentage)) return 0;
        if (!double.TryParse(token.Value, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var amount) || !double.IsFinite(amount))
            return 0;
        // A bare number is only allowed as zero (a length).
        if (token.Kind == CssSyntaxTokenKind.Number) return ZeroNumber(token.Value) ? 4 : 0;
        return length ? 4 : 5;
    }

    // A bare number is zero only when its mantissa has no nonzero digit: 1e-999 parses to 0 but
    // is not zero, so it must not pass as the unitless zero length.
    private static bool ZeroNumber(string text)
    {
        for (var i = 0; i < text.Length && text[i] is not ('e' or 'E'); i++)
            if (text[i] is >= '1' and <= '9') return false;
        return true;
    }

    private static bool TabSize(CssSyntaxToken token) =>
        (token.Kind == CssSyntaxTokenKind.Number
            || token.Kind == CssSyntaxTokenKind.Dimension
                && token.Unit?.ToLowerInvariant() is "px" or "pt" or "pc" or "in" or "cm" or "mm" or "q"
                    or "em" or "rem" or "ex" or "ch" or "lh" or "rlh")
        && double.TryParse(token.Value, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var size)
        && double.IsFinite(size) && size >= 0;

    // A color-scheme that resolves to dark repaints the canvas and the default text colours in Chrome's
    // print, so it is honoured on the root element (html or :root rules, or the html style attribute),
    // where it decides the document's scheme (the last declaration wins), and fails everywhere else, where
    // the colours it would change inside the page cannot be followed.
    private static void NoteColorScheme(CssDeclarationNode node, CssBudget budget, CssSelector[]? hostSelectors, string? hostElement)
    {
        var words = new List<string>();
        foreach (var value in node.Values)
            if (value is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } word }) words.Add(word.Value);
        var dark = HtmlMeta.ResolvesToDark(string.Join(' ', words));
        var root = hostElement is not null
            ? hostElement.Equals("html", StringComparison.OrdinalIgnoreCase)
            : hostSelectors is { Length: > 0 } && Array.TrueForAll(hostSelectors, selector => selector.IsRootOnly);
        if (root) budget.RootDark = dark;
        else if (dark)
            throw new FactsPdfException("FPDF1202",
                "A dark color-scheme is supported only on html or :root (it repaints the canvas and default colours); Chrome's colours inside the page cannot be followed.",
                node.Span.Start);
    }

    // appearance:base replaces a form control's native look with its CSS boxes, and accent-color recolours a
    // checked checkbox or radio button or a progress bar's value; neither changes any other box, so both are validated
    // and dropped, and the first declaration that could reach a control is noted for FormControls to fail on. appearance
    // is not inherited, so a rule counts only when its subject can be a drawn control (input, button, select, textarea,
    // meter, progress); accent-color is inherited, so
    // any rule counts. A rule whose subject never matches (a never-matching pseudo-class or pseudo-element such as
    // ::-webkit-search-decoration) counts for neither. The other appearance keywords cascade.
    // (appearance:none paints the control's box, see StyledControls).
    private static void NoteFormLook(string name, CssDeclarationNode node, CssBudget budget, CssSelector[]? hostSelectors, string? hostElement)
    {
        var accent = name == "accent-color";
        if (accent ? budget.AccentColorOffset >= 0 : budget.AppearanceOffset >= 0) return;
        string? keyword = null;
        var count = 0;
        foreach (var value in node.Values)
        {
            if (value is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) continue;
            count++;
            keyword = value is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } word } ? word.Value.ToLowerInvariant() : null;
        }
        if (count == 1 && keyword is not null && (accent
                ? keyword is "auto" or "inherit" or "initial" or "unset" or "revert" or "revert-layer"
                : keyword is not "base"))
            return;
        if (!ReachesControl(accent, hostSelectors, hostElement)) return;
        if (accent) budget.AccentColorOffset = node.Span.Start;
        else budget.AppearanceOffset = node.Span.Start;
    }

    private static bool ReachesControl(bool accent, CssSelector[]? hostSelectors, string? hostElement)
    {
        bool Reaches(CssSelector selector) => (accent || selector.PseudoElement == CssPseudoElement.None)
            && !Array.Exists(selector.Rightmost.PseudoClasses, pseudo => pseudo.Kind == CssPseudoKind.Never)
            && (accent || selector.Rightmost.Type is not { } type || type == "*" || FormControls.Tag(type));
        return hostElement is not null
            ? accent || FormControls.Tag(hostElement.ToLowerInvariant())
            : hostSelectors is null || Array.Exists(hostSelectors, Reaches);
    }

    // color-scheme: normal, or one or more scheme names (light, dark or custom identifiers)
    // with at most one "only" at the start or end; normal, only and CSS-wide keywords cannot
    // be scheme names.
    private static bool ColorSchemeList(CssDeclarationNode node)
    {
        var count = 0; var onlyAt = -1; var bad = false;
        for (var i = 0; i < node.Values.Count; i++)
        {
            if (node.Values[i] is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) continue;
            if (node.Values[i] is not CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } token }) return false;
            var term = token.Value.ToLowerInvariant();
            if (term == "only")
            {
                if (onlyAt >= 0) return false;
                onlyAt = count;
            }
            else if (term is "normal" or "default" || Wide(term)) bad = true;
            count++;
        }
        var names = onlyAt >= 0 ? count - 1 : count;
        return !bad && names > 0 && (onlyAt < 0 || onlyAt == 0 || onlyAt == count - 1);
    }

    // Exactly `count` colours: a named colour, transparent, currentColor, #rgb, #rgba, #rrggbb,
    // #rrggbbaa or any colour function the color property accepts (see CanonicalColor). Alpha is
    // allowed because the colour is validated and dropped, never painted.
    private static bool UiColours(CssDeclarationNode node, int count)
    {
        var colours = 0;
        for (var i = 0; i < node.Values.Count; i++)
        {
            var component = node.Values[i];
            if (component is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) continue;
            if (++colours > count || !UiColour(component)) return false;
        }
        return colours == count;
    }

    private static bool UiColour(CssSyntaxComponent component)
    {
        if (component is CssTokenComponent { Token: var token })
        {
            if (token.Kind == CssSyntaxTokenKind.Ident)
            {
                var term = token.Value.ToLowerInvariant();
                return term is "transparent" or "currentcolor" || CssNamedColors.Hex(term) is not null;
            }
            if (token.Kind != CssSyntaxTokenKind.Hash || token.Value.Length is not (3 or 4 or 6 or 8)) return false;
            for (var i = 0; i < token.Value.Length; i++)
                if (!char.IsAsciiHexDigit(token.Value[i])) return false;
            return true;
        }
        if (component is not CssFunctionComponent) return false;
        // A colour function is valid exactly when the color property would accept it.
        try
        {
            return CanonicalColor(component) is CssTokenComponent;
        }
        catch (FactsPdfException error) when (error.Code == "FPDF1202")
        {
            return false;
        }
    }

    private static bool ScrollbarGutterBothEdges(CssDeclarationNode node)
    {
        string? first = null, second = null;
        for (var i = 0; i < node.Values.Count; i++)
        {
            if (node.Values[i] is not CssTokenComponent { Token: var token }) return false;
            if (token.Kind == CssSyntaxTokenKind.Whitespace) continue;
            if (token.Kind != CssSyntaxTokenKind.Ident || second is not null) return false;
            if (first is null) first = token.Value.ToLowerInvariant();
            else second = token.Value.ToLowerInvariant();
        }
        return (first, second) is ("stable", "both-edges") or ("both-edges", "stable");
    }

    // CSS Fonts 4 <family-name>#: each entry is one string or a sequence of identifiers (a
    // generic family such as sans-serif is a single identifier); entries are comma-separated and
    // none may be empty, a CSS-wide keyword or the reserved default.
    private static bool FamilyList(CssDeclarationNode node)
    {
        var entries = 0;
        var inEntry = false;
        var stringEntry = false;
        for (var i = 0; i < node.Values.Count; i++)
        {
            if (node.Values[i] is not CssTokenComponent { Token: var token }) return false;
            switch (token.Kind)
            {
                case CssSyntaxTokenKind.Whitespace:
                    continue;
                case CssSyntaxTokenKind.Comma:
                    if (!inEntry) return false;
                    inEntry = false;
                    continue;
                case CssSyntaxTokenKind.String:
                    if (inEntry || token.Value.Length == 0) return false;
                    inEntry = stringEntry = true;
                    entries++;
                    continue;
                case CssSyntaxTokenKind.Ident:
                    var term = token.Value.ToLowerInvariant();
                    if (Wide(term) || term == "default") return false;
                    if (inEntry && stringEntry) return false;
                    if (!inEntry) { entries++; inEntry = true; stringEntry = false; }
                    continue;
                default:
                    return false;
            }
        }
        return entries > 0 && inEntry;
    }

    private static bool WillChangeList(CssDeclarationNode node)
    {
        var expectIdent = true;
        var idents = 0;
        for (var i = 0; i < node.Values.Count; i++)
        {
            if (node.Values[i] is not CssTokenComponent { Token: var token }) return false;
            if (token.Kind == CssSyntaxTokenKind.Whitespace) continue;
            if (expectIdent)
            {
                if (token.Kind != CssSyntaxTokenKind.Ident) return false;
                var term = token.Value.ToLowerInvariant();
                // auto stands alone; CSS-wide keywords, none and will-change are excluded idents.
                if (term is "will-change" or "none" || Wide(term) || (term == "auto" && idents > 0)) return false;
                if (idents > 0 && FirstIdent(node) == "auto") return false;
                idents++;
            }
            else if (token.Kind != CssSyntaxTokenKind.Comma) return false;
            expectIdent = !expectIdent;
        }
        return idents > 0 && !expectIdent;
    }

    private static bool IsTransition(string name) => name.StartsWith("transition", StringComparison.Ordinal);

    private static bool IsAnimation(string name) => name.StartsWith("animation", StringComparison.Ordinal);

    private static string AnimationForm(string name) => name switch
    {
        "animation" => "none or a comma-separated list of animations (name, times, easing, count, direction, fill mode, play state)",
        "animation-name" => "a comma-separated list of none or keyframes names",
        "animation-duration" => "a comma-separated list of auto or non-negative times",
        "animation-delay" => "a comma-separated list of times",
        "animation-timing-function" => "a comma-separated list of easing functions",
        "animation-iteration-count" => "a comma-separated list of infinite or non-negative numbers",
        "animation-direction" => "a comma-separated list of normal, reverse, alternate or alternate-reverse",
        "animation-fill-mode" => "a comma-separated list of none, forwards, backwards or both",
        _ => "a comma-separated list of running or paused"
    };

    // CSS Animations 1: each comma-separated layer of a longhand is one value; a shorthand layer
    // has at most one each of name, easing, iteration count, direction, fill mode and play state
    // and two times (duration then delay). CSS-wide keywords are accepted only as the whole value.
    private static bool AnimationList(string name, CssDeclarationNode node)
    {
        int components = 0, names = 0, times = 0, easings = 0, counts = 0, directions = 0, fills = 0, states = 0;
        for (var i = 0; i <= node.Values.Count; i++)
        {
            var component = i < node.Values.Count ? node.Values[i] : null;
            if (component is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) continue;
            if (component is null or CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Comma })
            {
                if (components == 0 || (name != "animation" && components != 1)) return false;
                if (component is null) break;
                components = names = times = easings = counts = directions = fills = states = 0;
                continue;
            }
            components++;
            if (component is CssFunctionComponent function)
            {
                if (name is not ("animation" or "animation-timing-function") || !EasingFunction(function)
                    || ++easings > 1) return false;
                continue;
            }
            if (component is not CssTokenComponent { Token: var token }) return false;
            switch (token.Kind)
            {
                case CssSyntaxTokenKind.Dimension:
                    if (!(name switch
                        {
                            "animation" => Time(token, nonNegative: times == 0),
                            "animation-duration" => Time(token, nonNegative: true),
                            "animation-delay" => Time(token, nonNegative: false),
                            _ => false
                        }) || ++times > 2) return false;
                    continue;
                case CssSyntaxTokenKind.Number:
                    if (name is not ("animation" or "animation-iteration-count")
                        || !double.TryParse(token.Value, System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out var iterations)
                        || !double.IsFinite(iterations) || iterations < 0 || ++counts > 1) return false;
                    continue;
                case CssSyntaxTokenKind.String:
                    // A keyframes name may be a string (animation-name:"slide").
                    if (name is not ("animation" or "animation-name") || token.Value.Length == 0 || ++names > 1)
                        return false;
                    continue;
                case CssSyntaxTokenKind.Ident:
                    break;
                default:
                    return false;
            }
            var term = token.Value.ToLowerInvariant();
            if (Wide(term) || term is "revert" or "revert-layer" or "default") return false;
            // auto is the duration keyword (CSS Animations 2); in the shorthand it takes the duration slot.
            if (term == "auto" && name == "animation")
            {
                if (times > 0) return false;
                times = 1;
                continue;
            }
            var isEasing = EasingKeyword(term);
            var isCount = term == "infinite";
            var isDirection = term is "normal" or "reverse" or "alternate" or "alternate-reverse";
            var isFill = term is "none" or "forwards" or "backwards" or "both";
            var isState = term is "running" or "paused";
            var ok = name switch
            {
                "animation" => true,
                "animation-name" => true,
                "animation-duration" => term == "auto",
                "animation-timing-function" => isEasing,
                "animation-iteration-count" => isCount,
                "animation-direction" => isDirection,
                "animation-fill-mode" => isFill,
                "animation-play-state" => isState,
                _ => false
            };
            if (!ok) return false;
            if (name != "animation") continue;
            // In the shorthand a keyword is taken by the first slot it can fill; the name is
            // whatever identifier is left (CSS Animations 1, 'animation' shorthand).
            if (isEasing && easings == 0) easings++;
            else if (isCount && counts == 0) counts++;
            else if (isDirection && directions == 0) directions++;
            else if (isFill && fills == 0) fills++;
            else if (isState && states == 0) states++;
            else if (++names > 1) return false;
        }
        return true;
    }

    private static string TransitionForm(string name) => name switch
    {
        "transition" => "none or a comma-separated list of transitions (property, times, easing)",
        "transition-property" => "none or a comma-separated list of property names",
        "transition-duration" => "a comma-separated list of non-negative times",
        "transition-delay" => "a comma-separated list of times",
        "transition-timing-function" => "a comma-separated list of easing functions",
        _ => "a comma-separated list of normal or allow-discrete"
    };

    private static bool EasingKeyword(string term) =>
        term is "ease" or "linear" or "ease-in" or "ease-out" or "ease-in-out" or "step-start" or "step-end";

    // cubic-bezier(x1, y1, x2, y2) with x1 and x2 in [0, 1], or steps(n[, position]) with n >= 1.
    private static bool EasingFunction(CssFunctionComponent function)
    {
        if (function.Name.Equals("linear", StringComparison.OrdinalIgnoreCase)) return LinearEasing(function);
        var steps = function.Name.Equals("steps", StringComparison.OrdinalIgnoreCase);
        if (!steps && !function.Name.Equals("cubic-bezier", StringComparison.OrdinalIgnoreCase)) return false;
        CssSyntaxToken first = default, second = default;
        var count = 0;
        var expectValue = true;
        for (var i = 0; i < function.Values.Count; i++)
        {
            if (function.Values[i] is not CssTokenComponent { Token: var token }) return false;
            if (token.Kind == CssSyntaxTokenKind.Whitespace) continue;
            if (expectValue == (token.Kind == CssSyntaxTokenKind.Comma)) return false;
            expectValue = !expectValue;
            if (token.Kind == CssSyntaxTokenKind.Comma) continue;
            count++;
            if (count == 1) first = token;
            else if (count == 2) second = token;
            // cubic-bezier: four finite numbers, the x values (1st and 3rd) within [0, 1].
            if (!steps && (token.Kind != CssSyntaxTokenKind.Number || !double.TryParse(token.Value,
                    System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture,
                    out var number) || !double.IsFinite(number) || (count % 2 == 1 && number is < 0 or > 1)))
                return false;
        }
        if (expectValue) return false;
        if (!steps) return count == 4;
        // steps(n[, position]): n an integer >= 1; jump-none needs at least two steps.
        if (count is < 1 or > 2 || first.Kind != CssSyntaxTokenKind.Number || !first.IsInteger
            || !double.TryParse(first.Value, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var stepCount) || stepCount < 1) return false;
        if (count == 1) return true;
        var position = second.Kind == CssSyntaxTokenKind.Ident ? second.Value.ToLowerInvariant() : "";
        return position is "jump-start" or "jump-end" or "jump-both" or "start" or "end"
            || (position == "jump-none" && stepCount >= 2);
    }

    // CSS Easing 2 linear(): two or more comma-separated stops, each one finite number with up to two
    // percentages in either order (linear(0, 0.25 75%, 1)).
    private static bool LinearEasing(CssFunctionComponent function)
    {
        int stops = 0, numbers = 0, percentages = 0;
        var empty = true;
        for (var i = 0; i <= function.Values.Count; i++)
        {
            var component = i < function.Values.Count ? function.Values[i] : null;
            if (component is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) continue;
            if (component is null or CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Comma })
            {
                if (empty || numbers != 1) return false;
                stops++;
                if (component is null) break;
                numbers = percentages = 0;
                empty = true;
                continue;
            }
            if (component is not CssTokenComponent { Token: var token }
                || token.Kind is not (CssSyntaxTokenKind.Number or CssSyntaxTokenKind.Percentage)
                || !double.TryParse(token.Value, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
                return false;
            empty = false;
            if (token.Kind == CssSyntaxTokenKind.Number ? ++numbers > 1 : ++percentages > 2) return false;
        }
        return stops >= 2;
    }

    private static bool Time(CssSyntaxToken token, bool nonNegative) =>
        token.Kind == CssSyntaxTokenKind.Dimension
        && (token.Unit?.ToLowerInvariant() is "s" or "ms")
        && double.TryParse(token.Value, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var time)
        && double.IsFinite(time) && (!nonNegative || time >= 0);

    // CSS Transitions 1/2: each comma-separated layer of a longhand is one value; a shorthand
    // layer has at most one property name, two times (duration then delay), one easing and one
    // behavior. none stands alone. CSS-wide keywords are accepted only as the whole value.
    private static bool TransitionList(string name, CssDeclarationNode node)
    {
        var layers = 1;
        int components = 0, properties = 0, times = 0, easings = 0, behaviors = 0;
        var sawNone = false;
        for (var i = 0; i <= node.Values.Count; i++)
        {
            var component = i < node.Values.Count ? node.Values[i] : null;
            if (component is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) continue;
            if (component is null or CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Comma })
            {
                if (components == 0 || (name != "transition" && components != 1)) return false;
                if (component is null) break;
                layers++;
                components = properties = times = easings = behaviors = 0;
                continue;
            }
            components++;
            if (component is CssFunctionComponent function)
            {
                if (name is not ("transition" or "transition-timing-function") || !EasingFunction(function)
                    || ++easings > 1) return false;
                continue;
            }
            if (component is not CssTokenComponent { Token: var token }) return false;
            if (token.Kind == CssSyntaxTokenKind.Dimension)
            {
                var allowed = name switch
                {
                    "transition" => Time(token, nonNegative: times == 0),
                    "transition-duration" => Time(token, nonNegative: true),
                    "transition-delay" => Time(token, nonNegative: false),
                    _ => false
                };
                if (!allowed || ++times > 2) return false;
                continue;
            }
            if (token.Kind != CssSyntaxTokenKind.Ident) return false;
            var term = token.Value.ToLowerInvariant();
            // CSS-wide keywords stand alone (handled before this list), and default is reserved.
            if (Wide(term) || term is "revert" or "revert-layer" or "default") return false;
            var isEasing = EasingKeyword(term);
            var isBehavior = term is "normal" or "allow-discrete";
            var ok = name switch
            {
                "transition-timing-function" => isEasing,
                "transition-behavior" => isBehavior,
                "transition-property" or "transition" => true,
                _ => false
            };
            if (!ok) return false;
            if (name == "transition" && isEasing) { if (++easings > 1) return false; }
            else if (name == "transition" && isBehavior) { if (++behaviors > 1) return false; }
            else if (name is "transition" or "transition-property")
            {
                if (++properties > 1) return false;
                if (term == "none") sawNone = true;
            }
        }
        // none is valid only as the single transitioned property of a single layer.
        return !sawNone || layers == 1;
    }

    private static string? FirstIdent(CssDeclarationNode node)
    {
        for (var i = 0; i < node.Values.Count; i++)
            if (node.Values[i] is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } token })
                return token.Value.ToLowerInvariant();
        return null;
    }

    // opacity: 1 or 100% (or any spelling of them, such as 1.0 or 100.00%).
    private static bool OpaqueAlpha(CssSyntaxToken token) =>
        (token.Kind == CssSyntaxTokenKind.Number || token.Kind == CssSyntaxTokenKind.Percentage)
        && double.TryParse(token.Value, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var alpha)
        && alpha == (token.Kind == CssSyntaxTokenKind.Number ? 1 : 100);

    private static CssProperty Property(string name, int offset) => name switch
    {
        "font-size" => CssProperty.FontSize, "color" => CssProperty.Color, "-webkit-text-fill-color" => CssProperty.TextFillColor,
        "font-weight" => CssProperty.FontWeight, "font-style" => CssProperty.FontStyle,
        "font-stretch" => CssProperty.FontStretch, "font-variant-caps" => CssProperty.FontVariantCaps, "font-family" => CssProperty.FontFamily,
        "font-synthesis-weight" or "font-synthesis" => CssProperty.FontSynthesisWeight, "font-synthesis-style" => CssProperty.FontSynthesisStyle,
        "font-kerning" => CssProperty.FontKerning, "text-rendering" => CssProperty.TextRendering,
        "-webkit-text-stroke" => CssProperty.WebkitTextStrokeWidth, "-webkit-text-stroke-width" => CssProperty.WebkitTextStrokeWidth, "-webkit-text-stroke-color" => CssProperty.WebkitTextStrokeColor,
        "text-emphasis" => CssProperty.TextEmphasisStyle, "text-emphasis-style" => CssProperty.TextEmphasisStyle, "text-emphasis-color" => CssProperty.TextEmphasisColor,
        "line-height" => CssProperty.LineHeight, "text-align" => CssProperty.TextAlign,
        "text-align-last" => CssProperty.TextAlignLast, "text-justify" => CssProperty.TextJustify, "text-shadow" => CssProperty.TextShadow, "clip-path" => CssProperty.ClipPath,
        "border-collapse" => CssProperty.BorderCollapse,
        "border-spacing" => CssProperty.BorderSpacing, "caption-side" => CssProperty.CaptionSide, "direction" => CssProperty.Direction, "empty-cells" => CssProperty.EmptyCells,
        "orphans" => CssProperty.Orphans, "widows" => CssProperty.Widows,
        "vertical-align" => CssProperty.VerticalAlign,
        "white-space" => CssProperty.WhiteSpaceCollapse, "white-space-collapse" => CssProperty.WhiteSpaceCollapse,
        "text-wrap-mode" => CssProperty.TextWrapMode, "text-wrap" => CssProperty.TextWrapMode, "tab-size" => CssProperty.TabSize,
        "line-break" => CssProperty.LineBreak, "visibility" => CssProperty.Visibility, "hyphens" => CssProperty.Hyphens, "overflow" => CssProperty.OverflowX, "overflow-x" => CssProperty.OverflowX, "overflow-y" => CssProperty.OverflowY,
        "overflow-clip-margin" => CssProperty.OverflowClipMargin,
        "text-overflow" => CssProperty.TextOverflow, "overflow-wrap" => CssProperty.OverflowWrap,
        // Box offsets: horizontal-tb left-to-right writing (the only one laid out) maps the block
        // start and end to top and bottom and the inline start and end to left and right.
        "position" => CssProperty.Position, "z-index" => CssProperty.ZIndex,
        "top" or "inset" or "inset-block" or "inset-block-start" => CssProperty.InsetTop,
        "bottom" or "inset-block-end" => CssProperty.InsetBottom,
        "left" or "inset-inline" or "inset-inline-start" => CssProperty.InsetLeft,
        "right" or "inset-inline-end" => CssProperty.InsetRight,
        "word-break" => CssProperty.WordBreak, "text-indent" => CssProperty.TextIndent,
        "letter-spacing" => CssProperty.LetterSpacing, "word-spacing" => CssProperty.WordSpacing,
        "text-transform" => CssProperty.TextTransform,
        "display" => CssProperty.Display,
        "content" => CssProperty.Content,
        "quotes" => CssProperty.Quotes,
        "flex-direction" => CssProperty.FlexDirection, "flex-wrap" => CssProperty.FlexWrap,
        "justify-content" => CssProperty.JustifyContent, "align-items" => CssProperty.AlignItems,
        "align-self" => CssProperty.AlignSelf, "align-content" => CssProperty.AlignContent, "flex-grow" => CssProperty.FlexGrow,
        "flex-shrink" => CssProperty.FlexShrink, "flex-basis" => CssProperty.FlexBasis,
        "column-gap" => CssProperty.ColumnGap, "row-gap" => CssProperty.RowGap, "order" => CssProperty.Order,
        "grid-template-columns" => CssProperty.GridTemplateColumns,
        "justify-items" => CssProperty.JustifyItems, "justify-self" => CssProperty.JustifySelf,
        "grid-template-rows" or "grid-template" or "grid" => CssProperty.GridTemplateRows,
        "grid-template-areas" => CssProperty.GridTemplateAreas,
        "grid-auto-rows" => CssProperty.GridAutoRows, "grid-auto-columns" => CssProperty.GridAutoColumns,
        "grid-auto-flow" => CssProperty.GridAutoFlow,
        "grid-row-start" or "grid-row" or "grid-area" => CssProperty.GridRowStart, "grid-row-end" => CssProperty.GridRowEnd,
        "grid-column-start" or "grid-column" => CssProperty.GridColumnStart, "grid-column-end" => CssProperty.GridColumnEnd,
        "column-count" or "columns" => CssProperty.ColumnCount, "column-width" => CssProperty.ColumnWidth,
        "column-rule-width" or "column-rule" => CssProperty.ColumnRuleWidth, "column-rule-style" => CssProperty.ColumnRuleStyle,
        "column-rule-color" => CssProperty.ColumnRuleColor, "column-span" => CssProperty.ColumnSpan, "column-fill" => CssProperty.ColumnFill,
        // Shorthands, lowered to their longhands where they are compiled.
        "flex" => CssProperty.FlexGrow, "flex-flow" => CssProperty.FlexDirection, "gap" => CssProperty.RowGap,
        "place-content" => CssProperty.AlignContent, "place-items" => CssProperty.AlignItems, "place-self" => CssProperty.AlignSelf,
        "list-style-type" or "list-style" => CssProperty.ListStyleType,
        "list-style-position" => CssProperty.ListStylePosition,
        "text-decoration" or "text-decoration-line" => CssProperty.TextDecoration,
        "text-decoration-color" => CssProperty.TextDecorationColor,
        "text-decoration-style" => CssProperty.TextDecorationStyle,
        "text-decoration-thickness" => CssProperty.TextDecorationThickness,
        "text-underline-offset" => CssProperty.TextUnderlineOffset,
        "border-radius" => CssProperty.BorderRadius,
        "border-top-left-radius" => CssProperty.BorderTopLeftRadius,
        "border-top-right-radius" => CssProperty.BorderTopRightRadius,
        "border-bottom-right-radius" => CssProperty.BorderBottomRightRadius,
        "border-bottom-left-radius" => CssProperty.BorderBottomLeftRadius,
        "margin" or "margin-top" or "margin-block" or "margin-block-start" => CssProperty.MarginTop,
        "margin-bottom" or "margin-block-end" => CssProperty.MarginBottom,
        "margin-left" or "margin-inline" or "margin-inline-start" => CssProperty.MarginLeft,
        "margin-right" or "margin-inline-end" => CssProperty.MarginRight,
        "break-before" => CssProperty.BreakBefore, "break-after" => CssProperty.BreakAfter,
        "break-inside" => CssProperty.BreakInside,
        "width" => CssProperty.Width, "min-width" => CssProperty.MinWidth, "max-width" => CssProperty.MaxWidth,
        "min-height" => CssProperty.MinHeight, "height" => CssProperty.Height,
        "max-height" => CssProperty.MaxHeight, "aspect-ratio" => CssProperty.AspectRatio, "page" => CssProperty.Page,
        "box-sizing" => CssProperty.BoxSizing,
        "outline" or "outline-width" => CssProperty.OutlineWidth,
        "outline-style" => CssProperty.OutlineStyle,
        "outline-color" => CssProperty.OutlineColor,
        "outline-offset" => CssProperty.OutlineOffset,
        "padding" or "padding-top" or "padding-block" or "padding-block-start" => CssProperty.PaddingTop,
        "padding-right" or "padding-inline-end" => CssProperty.PaddingRight,
        "padding-bottom" or "padding-block-end" => CssProperty.PaddingBottom,
        "padding-left" or "padding-inline" or "padding-inline-start" => CssProperty.PaddingLeft,
        "background" or "background-color" => CssProperty.BackgroundColor,
        "background-clip" => CssProperty.BackgroundClip, "background-image" => CssProperty.BackgroundImage,
        "background-size" => CssProperty.BackgroundSize, "background-position" => CssProperty.BackgroundPosition,
        "background-repeat" => CssProperty.BackgroundRepeat,
        "opacity" => CssProperty.Opacity, "transform" => CssProperty.Transform, "translate" => CssProperty.Translate, "scale" => CssProperty.Scale,
        "transform-origin" => CssProperty.TransformOrigin, "box-shadow" => CssProperty.BoxShadow,
        "object-fit" => CssProperty.ObjectFit,
        "table-layout" => CssProperty.TableLayout,
        "float" => CssProperty.Float, "clear" => CssProperty.Clear,
        "counter-reset" => CssProperty.CounterReset,
        "counter-increment" => CssProperty.CounterIncrement,
        "counter-set" => CssProperty.CounterSet,
        "object-position" => CssProperty.ObjectPosition,
        "border-inline-width" or "border-inline-start-width" => CssProperty.BorderLeftWidth,
        "border-inline-end-width" => CssProperty.BorderRightWidth,
        "border-block-width" or "border-block-start-width" => CssProperty.BorderTopWidth,
        "border-block-end-width" => CssProperty.BorderBottomWidth,
        "border-inline-style" or "border-inline-start-style" => CssProperty.BorderLeftStyle,
        "border-inline-end-style" => CssProperty.BorderRightStyle,
        "border-block-style" or "border-block-start-style" => CssProperty.BorderTopStyle,
        "border-block-end-style" => CssProperty.BorderBottomStyle,
        "border-inline-color" or "border-inline-start-color" => CssProperty.BorderLeftColor,
        "border-inline-end-color" => CssProperty.BorderRightColor,
        "border-block-color" or "border-block-start-color" => CssProperty.BorderTopColor,
        "border-block-end-color" => CssProperty.BorderBottomColor,
        "border" or "border-top" or "border-width" or "border-top-width"
            or "border-inline" or "border-block" or "border-inline-start" or "border-inline-end"
            or "border-block-start" or "border-block-end" => CssProperty.BorderTopWidth,
        "border-right" or "border-right-width" => CssProperty.BorderRightWidth,
        "border-bottom" or "border-bottom-width" => CssProperty.BorderBottomWidth,
        "border-left" or "border-left-width" => CssProperty.BorderLeftWidth,
        "border-style" or "border-top-style" => CssProperty.BorderTopStyle,
        "border-right-style" => CssProperty.BorderRightStyle,
        "border-bottom-style" => CssProperty.BorderBottomStyle,
        "border-left-style" => CssProperty.BorderLeftStyle,
        "border-color" or "border-top-color" => CssProperty.BorderTopColor,
        "border-right-color" => CssProperty.BorderRightColor,
        "border-bottom-color" => CssProperty.BorderBottomColor,
        "border-left-color" => CssProperty.BorderLeftColor,
        _ => throw new FactsPdfException("FPDF1201", $"CSS property '{name}' is not supported.", offset)
    };

    // rgb()/rgba(), hsl()/hsla() and hwb() (CSS Color 4) lowered to the hex colour Chrome paints:
    // #rrggbb, or #rrggbbaa when translucent. Both legacy forms (comma-separated, channels of one
    // type, no none) and modern forms (space-separated, numbers and percentages mixed freely, none
    // for a missing channel, optional "/ alpha") are read; hwb() has only the modern form. Channels
    // clamp to their range as Chrome clamps them (rgb 0-255 or 0-100%, saturation, lightness,
    // whiteness and blackness 0-100%) and round half up to a byte; any finite hue is reduced modulo
    // 360 degrees. calc(), min(), max() and clamp() of numbers and percentages fold into a channel.
    // Relative colour syntax (from), color-mix(), light-dark() and other functions fail FPDF1202.
    internal static CssSyntaxComponent CanonicalColor(CssSyntaxComponent component)
    {
        if (component is not CssFunctionComponent function) return component;
        var name = function.Name.ToLowerInvariant();
        if (name is "light-dark" or "color-mix") return ColorMixFunction(name, function);
        if (name is "lab" or "lch" or "oklab" or "oklch" or "color") return ModernColor(name, function);
        if (name is not ("rgb" or "rgba" or "hsl" or "hsla" or "hwb"))
            throw new FactsPdfException("FPDF1202",
                "Only rgb()/rgba(), hsl()/hsla(), hwb(), lab(), lch(), oklab(), oklch() and color() colour functions are supported (color-mix(), light-dark() and other functions are not).",
                function.Span.Start);

        var tokens = ColorChannelTokens(function);
        if (tokens.Count > 0 && tokens[0] is { Kind: CssSyntaxTokenKind.Ident } first
            && first.Value.Equals("from", StringComparison.OrdinalIgnoreCase))
            throw new FactsPdfException("FPDF1202", "Relative colour syntax (from) is not supported.", first.Span.Start);

        // The legacy comma form: three channels and an optional alpha, separated by commas. The modern
        // form: three channels and an optional "/ alpha", without commas.
        var commaForm = name != "hwb" && tokens.Count is 5 or 7;
        if (commaForm)
            for (var i = 1; i < tokens.Count; i += 2)
                commaForm &= tokens[i].Kind == CssSyntaxTokenKind.Comma;
        var spaceForm = !commaForm && (tokens.Count == 3
            || tokens.Count == 5 && tokens[3] is { Kind: CssSyntaxTokenKind.Delim, Value: "/" });
        if (spaceForm)
            foreach (var token in tokens)
                spaceForm &= token.Kind != CssSyntaxTokenKind.Comma;
        if (!commaForm && !spaceForm)
            throw new FactsPdfException("FPDF1202", name switch
                {
                    "hsl" or "hsla" => "hsl() needs a hue, a saturation and a lightness, comma- or space-separated, with optional alpha.",
                    "hwb" => "hwb() needs a hue, a whiteness and a blackness, space-separated, with an optional / alpha.",
                    _ => "rgb() needs three channels, comma- or space-separated, with optional alpha."
                },
                function.Span.Start);
        CssSyntaxToken Channel(int index) => tokens[commaForm ? 2 * index : index];
        static bool IsNone(CssSyntaxToken token) => token.Kind == CssSyntaxTokenKind.Ident
            && token.Value.Equals("none", StringComparison.OrdinalIgnoreCase);
        var alphaByte = 255;
        if (tokens.Count > 3 + (commaForm ? 2 : 0))
        {
            var alpha = tokens[^1];
            // none is a missing alpha, which paints as zero; the legacy form has no none.
            alphaByte = spaceForm && IsNone(alpha) ? 0 : AlphaByte(alpha);
        }
        // A translucent colour lowers to #rrggbbaa; an opaque one keeps the exact #rrggbb token.
        CssTokenComponent Lowered(decimal red, decimal green, decimal blue)
        {
            var hex = $"{ColorByte(red):x2}{ColorByte(green):x2}{ColorByte(blue):x2}";
            if (alphaByte != 255) hex += alphaByte.ToString("x2", System.Globalization.CultureInfo.InvariantCulture);
            return new CssTokenComponent(new CssSyntaxToken(CssSyntaxTokenKind.Hash, hex, "#" + hex, function.Span));
        }

        if (name is "rgb" or "rgba")
        {
            // The legacy form takes three numbers or three percentages; the modern form mixes them freely.
            var percentage = Channel(0).Kind == CssSyntaxTokenKind.Percentage;
            Span<decimal> channels = stackalloc decimal[3];
            for (var i = 0; i < channels.Length; i++)
            {
                var token = Channel(i);
                if (spaceForm && IsNone(token)) continue;
                if (token.Kind is not (CssSyntaxTokenKind.Number or CssSyntaxTokenKind.Percentage)
                    || commaForm && (token.Kind == CssSyntaxTokenKind.Percentage) != percentage)
                    throw new FactsPdfException("FPDF1202", commaForm
                            ? "Comma-separated rgb() channels must be all numbers or all percentages."
                            : "rgb() channels are numbers, percentages or none.",
                        token.Span.Start);
                channels[i] = token.Kind == CssSyntaxTokenKind.Percentage
                    ? Math.Clamp(ColorNumber(token), 0m, 100m) * 255m / 100m
                    : Math.Clamp(ColorNumber(token), 0m, 255m);
            }
            return Lowered(channels[0], channels[1], channels[2]);
        }

        // HSL and HWB share the hue. A plain number is degrees.
        decimal Hue(CssSyntaxToken token)
        {
            if (spaceForm && IsNone(token)) return 0m;
            var degreesPerUnit = token.Kind == CssSyntaxTokenKind.Number ? 1m
                : token.Kind != CssSyntaxTokenKind.Dimension ? 0m
                : token.Unit?.ToLowerInvariant() switch
                {
                    "deg" => 1m,
                    "grad" => 0.9m,
                    "turn" => 360m,
                    "rad" => 180m / 3.1415926535897932384626433833m,
                    _ => 0m
                };
            if (degreesPerUnit == 0m)
                throw new FactsPdfException("FPDF1202",
                    $"The {name}() hue must be a number or an angle in deg, grad, rad or turn.", token.Span.Start);
            // Exact decimal arithmetic for ordinary hues keeps the byte midpoints of the earlier
            // bounded path; a hue beyond ten turns is reduced modulo 360 in binary first.
            if (decimal.TryParse(token.Value, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var exact)
                && Math.Abs(exact) <= 3600m / degreesPerUnit && Math.Abs(exact * degreesPerUnit) <= 3600m)
                return exact * degreesPerUnit;
            if (!double.TryParse(token.Value, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var wide)
                || !double.IsFinite(wide *= (double)degreesPerUnit))
                throw new FactsPdfException("FPDF1202", $"The {name}() hue must be finite.", token.Span.Start);
            return (decimal)(wide % 360d);
        }
        // Saturation, lightness, whiteness and blackness: percentages (numbers too in the modern
        // form, 50 meaning 50%), clamped to 0-100% and returned as a fraction. Chrome does not clamp an
        // hsl() saturation above 100% (hsl(15 150% 50%) prints as #ff2000, not #ff4000): only the
        // resulting channels are clamped, in ColorByte.
        decimal Percent(int index, bool unboundedAbove = false)
        {
            var token = Channel(index);
            if (spaceForm && IsNone(token)) return 0m;
            if (token.Kind != CssSyntaxTokenKind.Percentage && !(spaceForm && token.Kind == CssSyntaxTokenKind.Number))
                throw new FactsPdfException("FPDF1202", commaForm
                        ? "Comma-separated hsl() saturation and lightness must be percentages."
                        : $"{name}() channels after the hue are percentages, numbers or none.",
                    token.Span.Start);
            var percent = ColorNumber(token);
            return (unboundedAbove ? Math.Max(percent, 0m) : Math.Clamp(percent, 0m, 100m)) / 100m;
        }
        var hue = Hue(Channel(0));
        var normalizedHue = ((hue % 360m) + 360m) % 360m;
        // The fully saturated, half-lightness colour of a hue (CSS Color 4 hslToRgb), scaled into
        // [low, low + span] per channel. Decimal arithmetic keeps exact .5 byte midpoints exact.
        (decimal R, decimal G, decimal B) Hsl(decimal saturation, decimal lightness)
        {
            var chroma = (1m - Math.Abs(2m * lightness - 1m)) * saturation;
            var sector = normalizedHue / 60m;
            var x = chroma * (1m - Math.Abs(sector % 2m - 1m));
            var m = lightness - chroma / 2m;
            var (red, green, blue) = sector switch
            {
                < 1m => (chroma, x, 0m),
                < 2m => (x, chroma, 0m),
                < 3m => (0m, chroma, x),
                < 4m => (0m, x, chroma),
                < 5m => (x, 0m, chroma),
                _ => (chroma, 0m, x)
            };
            return (red + m, green + m, blue + m);
        }
        if (name is "hsl" or "hsla")
        {
            var (red, green, blue) = Hsl(Percent(1, unboundedAbove: true), Percent(2));
            return Lowered(red * 255m, green * 255m, blue * 255m);
        }
        // hwb(): whiteness and blackness that add up to 100% or more give the grey w / (w + b);
        // otherwise the pure hue is scaled by (1 - w - b) and lifted by w.
        var whiteness = Percent(1);
        var blackness = Percent(2);
        if (whiteness + blackness >= 1m)
        {
            var grey = whiteness / (whiteness + blackness) * 255m;
            return Lowered(grey, grey, grey);
        }
        var (pureRed, pureGreen, pureBlue) = Hsl(1m, 0.5m);
        var scale = 1m - whiteness - blackness;
        return Lowered((pureRed * scale + whiteness) * 255m, (pureGreen * scale + whiteness) * 255m,
            (pureBlue * scale + whiteness) * 255m);
    }

    // The non-whitespace tokens of a colour function, with each calc(), min(), max() or clamp() of
    // numbers and percentages folded into the one number or percentage token it resolves to. A math
    // result of another type (a length) stays a token the channel then rejects; any other nested
    // function fails.
    private static List<CssSyntaxToken> ColorChannelTokens(CssFunctionComponent function)
    {
        var tokens = new List<CssSyntaxToken>();
        foreach (var entry in function.Values)
        {
            var item = entry;
            if (CssMath.IsMathFunction(item))
                item = CssMath.Resolve([item], new CssMathContext(0, 0, 0, 0, null), "-color-channel")[0];
            if (item is not CssTokenComponent token)
                throw new FactsPdfException("FPDF1202", "Nested colour functions are unsupported.", entry.Span.Start);
            if (token.Token.Kind != CssSyntaxTokenKind.Whitespace) tokens.Add(token.Token);
        }
        return tokens;
    }

    // A colour channel number, exact in decimal; a magnitude decimal cannot hold saturates (every
    // channel clamps to a small range) and an underflow is zero.
    private static decimal ColorNumber(CssSyntaxToken token)
    {
        if (decimal.TryParse(token.Value, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var exact))
            return exact;
        if (!double.TryParse(token.Value, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var wide) || double.IsNaN(wide))
            throw new FactsPdfException("FPDF1202", "A colour channel must be a finite number.", token.Span.Start);
        return wide > 1 ? decimal.MaxValue : wide < -1 ? decimal.MinValue : 0m;
    }

    // A channel in 0-255 rounded half up to a byte, as Chrome stores a legacy sRGB colour.
    private static byte ColorByte(decimal channel)
        => (byte)decimal.Round(Math.Clamp(channel, 0m, 255m), 0, MidpointRounding.AwayFromZero);

    // lab(), lch(), oklab(), oklch() and color() (CSS Color 4): space-separated channels with an optional
    // "/ alpha", converted to sRGB as Chrome paints them (CssModernColors) and lowered to #rrggbb[aa]. The
    // keyword none is a missing channel, which paints as zero. Relative colour syntax (from) and
    // dashed colour spaces need CSS Color 5 and @color-profile and fail.
    private static CssTokenComponent ModernColor(string name, CssFunctionComponent function)
    {
        var tokens = ColorChannelTokens(function);
        var at = 0;
        CssModernColors.Space space = default;
        if (name == "color")
        {
            if (tokens.Count == 0 || tokens[0].Kind != CssSyntaxTokenKind.Ident)
                throw new FactsPdfException("FPDF1202", "color() starts with a colour space name.", function.Span.Start);
            if (tokens[0].Value.Equals("from", StringComparison.OrdinalIgnoreCase))
                throw new FactsPdfException("FPDF1202", "Relative colour syntax (from) is not supported.", tokens[0].Span.Start);
            if (!CssModernColors.TrySpace(tokens[0].Value, out space))
                throw new FactsPdfException("FPDF1202",
                    "color() supports srgb, srgb-linear, display-p3, a98-rgb, prophoto-rgb, rec2020, xyz, xyz-d50 and xyz-d65; other names need @color-profile.",
                    tokens[0].Span.Start);
            at = 1;
        }
        else if (tokens.Count > 0 && tokens[0].Kind == CssSyntaxTokenKind.Ident
            && tokens[0].Value.Equals("from", StringComparison.OrdinalIgnoreCase))
            throw new FactsPdfException("FPDF1202", "Relative colour syntax (from) is not supported.", tokens[0].Span.Start);
        var rest = tokens.Count - at;
        var hasAlpha = rest == 5 && tokens[at + 3] is { Kind: CssSyntaxTokenKind.Delim, Value: "/" };
        if (rest != 3 && !hasAlpha)
            throw new FactsPdfException("FPDF1202",
                $"{name}() needs three space-separated channels with an optional / alpha.", function.Span.Start);
        // percent: the value one hundred percent stands for, or 0 when percentages are not allowed.
        double Channel(int index, double percent, bool angle = false)
        {
            var token = tokens[at + index];
            if (token.Kind == CssSyntaxTokenKind.Ident && token.Value.Equals("none", StringComparison.OrdinalIgnoreCase)) return 0;
            if (!double.TryParse(token.Value, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
                throw new FactsPdfException("FPDF1202", $"{name}() channels are numbers, percentages or none.", token.Span.Start);
            switch (token.Kind)
            {
                case CssSyntaxTokenKind.Number: return value;
                case CssSyntaxTokenKind.Percentage when percent != 0 && !angle: return value * percent / 100;
                case CssSyntaxTokenKind.Dimension when angle:
                    return token.Unit?.ToLowerInvariant() switch
                    {
                        "deg" => value,
                        "grad" => value * 0.9,
                        "turn" => value * 360,
                        "rad" => value * 180 / Math.PI,
                        _ => throw new FactsPdfException("FPDF1202", "A hue angle uses deg, grad, rad or turn.", token.Span.Start)
                    };
                default:
                    throw new FactsPdfException("FPDF1202", $"{name}() channel is not valid here.", token.Span.Start);
            }
        }
        var (r, g, b) = name switch
        {
            "lab" => CssModernColors.FromLab(Channel(0, 100), Channel(1, 125), Channel(2, 125)),
            "lch" => CssModernColors.FromLch(Channel(0, 100), Channel(1, 150), Channel(2, 0, angle: true)),
            "oklab" => CssModernColors.FromOklab(Channel(0, 1), Channel(1, 0.4), Channel(2, 0.4)),
            "oklch" => CssModernColors.FromOklch(Channel(0, 1), Channel(1, 0.4), Channel(2, 0, angle: true)),
            _ => CssModernColors.FromColor(space, Channel(0, 1), Channel(1, 1), Channel(2, 1))
        };
        var alpha = 255;
        if (hasAlpha)
        {
            var token = tokens[^1];
            alpha = token.Kind == CssSyntaxTokenKind.Ident && token.Value.Equals("none", StringComparison.OrdinalIgnoreCase)
                ? 0 : AlphaByte(token);
        }
        static int Byte(double channel) => (int)Math.Round(channel * 255, MidpointRounding.AwayFromZero);
        var hex = $"{Byte(r):x2}{Byte(g):x2}{Byte(b):x2}";
        if (alpha != 255) hex += alpha.ToString("x2", System.Globalization.CultureInfo.InvariantCulture);
        return new CssTokenComponent(new CssSyntaxToken(CssSyntaxTokenKind.Hash, hex, "#" + hex, function.Span));
    }

    // light-dark() picks the light colour in print (which prefers the light scheme unless the root
    // overrides it) after validating both branches. color-mix() implements the common opaque or
    // translucent in srgb mix, including percentage normalisation and premultiplied alpha.
    private static CssTokenComponent ColorMixFunction(string name, CssFunctionComponent function)
    {
        var arguments = new List<List<CssSyntaxComponent>>();
        var current = new List<CssSyntaxComponent>();
        foreach (var component in function.Values)
        {
            if (component is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) continue;
            if (component is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Comma })
            {
                arguments.Add(current);
                current = new List<CssSyntaxComponent>();
                continue;
            }
            current.Add(component);
        }
        arguments.Add(current);
        if (name == "light-dark")
        {
            if (arguments.Count != 2 || arguments[0].Count != 1 || arguments[1].Count != 1)
                throw new FactsPdfException("FPDF1202", "light-dark() needs two colour arguments.", function.Span.Start);
            var light = CanonicalColor(arguments[0][0]);
            var dark = CanonicalColor(arguments[1][0]);
            if (!IsColorComponent(light) || !IsColorComponent(dark))
                throw new FactsPdfException("FPDF1202", "light-dark() needs two colour arguments.", function.Span.Start);
            return (CssTokenComponent)light;
        }
        if (arguments.Count != 3 || arguments[0].Count != 2
            || arguments[0][0] is not CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } inWord }
            || !inWord.Value.Equals("in", StringComparison.OrdinalIgnoreCase)
            || arguments[0][1] is not CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } spaceWord }
            || !spaceWord.Value.Equals("srgb", StringComparison.OrdinalIgnoreCase))
            throw new FactsPdfException("FPDF1202", "color-mix() supports only in srgb with two colour percentages.", function.Span.Start);
        var mixed = new (int R, int G, int B, int A, double Percent, bool HasPercent)[2];
        for (var i = 0; i < 2; i++)
        {
            var argument = arguments[i + 1];
            var hasPercent = argument.Count == 2 && argument[1] is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Percentage };
            if (argument.Count - (hasPercent ? 1 : 0) != 1)
                throw new FactsPdfException("FPDF1202", "color-mix() colour stops are one colour with optional percentage.", function.Span.Start);
            var percent = 50d;
            if (hasPercent)
            {
                var token = ((CssTokenComponent)argument[1]).Token;
                if (!double.TryParse(token.Value, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out percent) || percent is < 0 or > 100)
                    throw new FactsPdfException("FPDF1202", "color-mix() percentages must be from 0% to 100%.", token.Span.Start);
            }
            var colour = CanonicalColor(argument[0]);
            if (colour is not CssTokenComponent tokenColour || !IsColorComponent(tokenColour))
                throw new FactsPdfException("FPDF1202", "color-mix() needs two valid colours.", function.Span.Start);
            mixed[i] = (0, 0, 0, 0, percent, hasPercent);
            mixed[i] = DecodeColour(tokenColour) is { } decoded
                ? (decoded.R, decoded.G, decoded.B, decoded.A, percent, hasPercent)
                : throw new FactsPdfException("FPDF1202", "color-mix() needs opaque or translucent sRGB colours.", function.Span.Start);
        }
        var p0 = mixed[0].HasPercent ? mixed[0].Percent : mixed[1].HasPercent ? 100 - mixed[1].Percent : 50;
        var p1 = mixed[1].HasPercent ? mixed[1].Percent : mixed[0].HasPercent ? 100 - mixed[0].Percent : 50;
        if (p0 + p1 <= 0)
            throw new FactsPdfException("FPDF1202", "color-mix() percentages cannot both be zero.", function.Span.Start);
        var sum = p0 + p1;
        var w0 = p0 / sum;
        var w1 = p1 / sum;
        var a0 = mixed[0].A / 255d;
        var a1 = mixed[1].A / 255d;
        var alpha = Math.Min(1, sum / 100d) * (a0 * w0 + a1 * w1);
        if (alpha <= 0)
            return HexColorToken("#00000000", function.Span);
        static int Byte(double value) => Math.Clamp((int)Math.Round(value, MidpointRounding.AwayFromZero), 0, 255);
        var red = Byte((mixed[0].R * a0 * w0 + mixed[1].R * a1 * w1) / (a0 * w0 + a1 * w1));
        var green = Byte((mixed[0].G * a0 * w0 + mixed[1].G * a1 * w1) / (a0 * w0 + a1 * w1));
        var blue = Byte((mixed[0].B * a0 * w0 + mixed[1].B * a1 * w1) / (a0 * w0 + a1 * w1));
        var alphaByte = Byte(alpha * 255);
        var hex = $"{red:x2}{green:x2}{blue:x2}" + (alphaByte < 255 ? alphaByte.ToString("x2", System.Globalization.CultureInfo.InvariantCulture) : "");
        return HexColorToken("#" + hex, function.Span);
    }

    private static CssTokenComponent HexColorToken(string raw, CssSourceSpan span) =>
        new(new CssSyntaxToken(CssSyntaxTokenKind.Hash, raw[1..], raw, span));

    private static bool IsColorComponent(CssSyntaxComponent component)
    {
        if (component is not CssTokenComponent { Token: var token }) return false;
        if (token.Kind == CssSyntaxTokenKind.Ident)
        {
            var word = token.Value.ToLowerInvariant();
            return word is "transparent" or "currentcolor" || CssNamedColors.Hex(word) is not null;
        }
        if (token.Kind != CssSyntaxTokenKind.Hash || token.Value.Length is not (3 or 4 or 6 or 8)) return false;
        foreach (var ch in token.Value.AsSpan())
            if (!char.IsAsciiHexDigit(ch)) return false;
        return true;
    }

    private static (int R, int G, int B, int A)? DecodeColour(CssTokenComponent component)
    {
        var token = component.Token;
        string? hex = token.Kind switch
        {
            CssSyntaxTokenKind.Hash => token.Value,
            CssSyntaxTokenKind.Ident when token.Value.Equals("transparent", StringComparison.OrdinalIgnoreCase) => "00000000",
            CssSyntaxTokenKind.Ident => CssNamedColors.Hex(token.Value.ToLowerInvariant())?[1..],
            _ => null
        };
        if (hex is null) return null;
        if (hex.Length is 3 or 4)
        {
            var expanded = string.Concat(hex.Select(ch => new string(ch, 2)));
            hex = expanded;
        }
        static int Part(string value) => int.Parse(value, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);
        return hex.Length switch
        {
            6 => (Part(hex[..2]), Part(hex[2..4]), Part(hex[4..6]), 255),
            8 => (Part(hex[..2]), Part(hex[2..4]), Part(hex[4..6]), Part(hex[6..8])),
            _ => null
        };
    }
    // CSS clamps colour alpha (a number or a percentage) to [0, 1]. Chrome paints it as one
    // byte, rounded in single precision exactly as Skia's SkPaint::getAlpha does, so the same
    // byte drives the PDF /ca and /CA values.
    private static int AlphaByte(CssSyntaxToken alpha)
    {
        if (alpha.Kind is not (CssSyntaxTokenKind.Number or CssSyntaxTokenKind.Percentage) ||
            !double.TryParse(alpha.Value, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var value) || double.IsNaN(value))
            throw new FactsPdfException("FPDF1202",
                "Colour alpha must be a number or a percentage.", alpha.Span.Start);
        if (alpha.Kind == CssSyntaxTokenKind.Percentage) value /= 100;
        var clamped = (float)Math.Clamp(value, 0d, 1d);
        return (int)MathF.Floor(clamped * 255f + 0.5f);
    }

    // The declaration with colour functions lowered (see CanonicalColor); the node
    // itself when it has no function value.
    private static bool HasEnv(IReadOnlyList<CssSyntaxComponent> values)
    {
        for (var i = 0; i < values.Count; i++)
            if (values[i] is CssFunctionComponent function && function.Name.Equals("env", StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    private static CssDeclarationNode SubstituteEnv(CssDeclarationNode node)
    {
        var expanded = new List<CssSyntaxComponent>(node.Values.Count);
        foreach (var component in node.Values)
        {
            if (component is CssFunctionComponent function && function.Name.Equals("env", StringComparison.OrdinalIgnoreCase))
            {
                var comma = -1;
                CssSyntaxToken? envName = null;
                for (var i = 0; i < function.Values.Count; i++)
                {
                    if (function.Values[i] is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Comma }) { comma = i; break; }
                    if (function.Values[i] is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } name }) envName ??= name;
                }
                var known = envName is { } ident && ident.Value.ToLowerInvariant() is
                    "safe-area-inset-top" or "safe-area-inset-right" or "safe-area-inset-bottom" or "safe-area-inset-left"
                    or "safe-area-max-inset-top" or "safe-area-max-inset-right" or "safe-area-max-inset-bottom" or "safe-area-max-inset-left";
                if (known)
                {
                    // Chrome defines the safe-area environment variables as zero in a desktop print viewport;
                    // a defined variable is zero even when env() carries a fallback.
                    expanded.Add(new CssTokenComponent(new CssSyntaxToken(CssSyntaxTokenKind.Dimension, "0", "0px", function.Span, Unit: "px")));
                    continue;
                }
                if (comma < 0 || comma == function.Values.Count - 1)
                {
                    // Unknown variables without a fallback stay for the property parser to reject with its own message.
                    expanded.Add(component);
                    continue;
                }
                for (var i = comma + 1; i < function.Values.Count; i++) expanded.Add(function.Values[i]);
                continue;
            }
            expanded.Add(component);
        }
        return node with { Values = expanded };
    }

    private static CssDeclarationNode CanonicalValues(CssDeclarationNode node)
    {
        var values = node.Values;
        for (var i = 0; i < values.Count; i++)
        {
            if (values[i] is not CssFunctionComponent) continue;
            var lowered = new CssSyntaxComponent[values.Count];
            for (var j = 0; j < lowered.Length; j++) lowered[j] = CanonicalColor(values[j]);
            return node with { Values = lowered };
        }
        return node;
    }

    // The string and position of a list-style-type or list-style declaration whose marker type is a string,
    // or null when it holds no string (a keyword type is compiled with the other keywords).
    private static (string Text, string Position)? StringListStyle(CssDeclarationNode node, string name, CssBudget budget)
    {
        string? text = null;
        string? position = null;
        foreach (var component in node.Values)
        {
            if (component is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) continue;
            if (text is null && component is CssFunctionComponent symbols && symbols.Name.Equals("symbols", StringComparison.OrdinalIgnoreCase))
            {
                // Chrome's symbols() counter style with one cyclic or fixed symbol; the default suffix is a space.
                var arguments = new List<CssSyntaxComponent>();
                foreach (var part in symbols.Values)
                    if (part is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) arguments.Add(part);
                if (arguments.Count == 2
                    && arguments[0] is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } systemWord }
                    && systemWord.Value.ToLowerInvariant() is "cyclic" or "fixed"
                    && arguments[1] is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.String } symbol })
                {
                    text = symbol.Value + " ";
                    continue;
                }
                throw new FactsPdfException("FPDF1202", "symbols() supports one cyclic or fixed string symbol.", symbols.Span.Start);
            }
            if (text is null && component is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } styleName }
                && budget.CounterStyles is { } counterStyles && counterStyles.TryGetValue(styleName.Value, out var customMarker))
            {
                text = customMarker;
                continue;
            }
            if (component is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.String } literal } && text is null)
            {
                text = literal.Value;
                continue;
            }
            if (name == "list-style" && position is null
                && component is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } word }
                && word.Value.ToLowerInvariant() is "inside" or "outside")
            {
                position = word.Value.ToLowerInvariant();
                continue;
            }
            if (text is null && component is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.String }) return null;
            throw new FactsPdfException("FPDF1202", name == "list-style"
                ? "list-style accepts one marker type and optional inside/outside; list-style-image is not supported."
                : "list-style-type takes one keyword or one string.", component.Span.Start);
        }
        return text is null ? null : (text, position ?? "outside");
    }

    // The compiled value of a validated quotes declaration: its keyword in lower case, or a leading quote
    // and the decoded strings joined by NUL (open and close of each level in turn).
    private static string QuotesValue(CssDeclarationNode node)
    {
        var strings = new System.Text.StringBuilder();
        var count = 0;
        foreach (var component in node.Values)
        {
            if (component is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) continue;
            if (component is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.String } text })
            {
                strings.Append(count++ == 0 ? "\"" : "\0").Append(text.Value);
                continue;
            }
            if (component is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } word }) return word.Value.ToLowerInvariant();
        }
        return strings.ToString();
    }

    private static void CompileContent(CssDeclarationNode node, CssBudget budget, List<CssDeclaration> output)
    {
        // The items in order: literal text, counter references, attr() and quotes. Strings alone are the
        // plain joined text; with any other item the value is encoded (see CounterContent).
        var items = new List<(char Kind, string A, string B, string C)>();
        string? keyword = null;
        var encoded = false;
        var start = node.Span.Start;
        var first = true;
        for (var i = 0; i < node.Values.Count; i++)
        {
            var component = node.Values[i];
            if (component is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) continue;
            if (first) { start = component.Span.Start; first = false; }
            if (component is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.String } literal } && keyword is null)
            {
                items.Add(('T', literal.Value, "", ""));
                continue;
            }
            if (component is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } word } && items.Count == 0 && keyword is null
                && word.Value.ToLowerInvariant() is "none" or "normal" or "inherit" or "initial" or "unset")
            {
                keyword = word.Value.ToLowerInvariant();
                continue;
            }
            // open-quote, close-quote, no-open-quote and no-close-quote insert (or only count) quotation marks.
            if (component is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } quote } && keyword is null
                && quote.Value.ToLowerInvariant() is "open-quote" or "close-quote" or "no-open-quote" or "no-close-quote")
            {
                items.Add(('Q', quote.Value.ToLowerInvariant() switch
                {
                    "open-quote" => "o", "close-quote" => "c", "no-open-quote" => "no", _ => "nc"
                }, "", ""));
                encoded = true;
                continue;
            }
            if (component is CssFunctionComponent function && keyword is null
                && function.Name.ToLowerInvariant() is "counter" or "counters")
            {
                items.Add(CounterReference(function));
                encoded = true;
                continue;
            }
            // attr(name): the originating element's attribute as a string. The typed and fallback forms of
            // CSS Values 5 (attr(name type, fallback)) are not supported.
            if (component is CssFunctionComponent attr && keyword is null && attr.Name.Equals("attr", StringComparison.OrdinalIgnoreCase))
            {
                string? name = null;
                foreach (var part in attr.Values)
                {
                    if (part is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) continue;
                    if (name is null && part is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } ident }) { name = ident.Value; continue; }
                    throw new FactsPdfException("FPDF1202",
                        "attr() supports only an attribute name; a type or fallback is not supported.", part.Span.Start);
                }
                if (name is null)
                    throw new FactsPdfException("FPDF1202", "attr() needs an attribute name.", attr.Span.Start);
                items.Add(('A', name.ToLowerInvariant(), "", ""));
                encoded = true;
                continue;
            }
            throw new FactsPdfException("FPDF1202",
                "content supports only none, normal, strings, counter(), counters(), attr() and open-quote, close-quote, no-open-quote and no-close-quote; url() and other values are not supported.",
                component.Span.Start);
        }
        if (keyword is null && items.Count == 0)
            throw new FactsPdfException("FPDF1202", "Empty CSS declaration.", node.Span.Start);
        string value;
        if (keyword is not null) value = keyword;
        else if (!encoded)
        {
            var text = new System.Text.StringBuilder();
            foreach (var item in items) text.Append(item.A);
            value = "\"" + text;
        }
        else
        {
            budget.UsesCounters = true;
            var content = new System.Text.StringBuilder().Append(CounterContent.Marker);
            foreach (var (kind, a, b, c) in items)
            {
                switch (kind)
                {
                    case 'T': CounterContent.AppendText(content, a); break;
                    case 'C': CounterContent.AppendCounter(content, a, c); break;
                    case 'S': CounterContent.AppendCounters(content, a, b, c); break;
                    case 'A': CounterContent.AppendAttribute(content, a); break;
                    default: CounterContent.AppendQuote(content, a); break;
                }
            }
            value = content.ToString();
        }
        output.Add(CssDeclaration.Create(CssProperty.Content, "content", value,
            node.Important, budget.Declaration(start), start));
    }

    // counter(name, style?) or counters(name, separator, style?): the counter name is case-sensitive, the
    // style one of the supported counter styles (decimal by default).
    private static (char Kind, string A, string B, string C) CounterReference(CssFunctionComponent function)
    {
        var arguments = new List<List<CssSyntaxComponent>> { new() };
        foreach (var part in function.Values)
        {
            if (part is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) continue;
            if (part is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Comma }) arguments.Add([]);
            else arguments[^1].Add(part);
        }
        var plural = function.Name.Equals("counters", StringComparison.OrdinalIgnoreCase);
        var expected = plural ? 2 : 1;
        if (arguments.Count is < 1 || arguments.Count < expected || arguments.Count > expected + 1
            || arguments.Any(argument => argument.Count != 1))
            throw new FactsPdfException("FPDF1202", plural
                ? "counters() takes a counter name, a separator string and an optional counter style."
                : "counter() takes a counter name and an optional counter style.", function.Span.Start);
        string Name(List<CssSyntaxComponent> argument) =>
            argument[0] is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } token } && !Wide(token.Value.ToLowerInvariant())
                && token.Value.ToLowerInvariant() is not ("none" or "default") && !token.Value.Any(char.IsWhiteSpace)
                ? token.Value
                : throw new FactsPdfException("FPDF1202", "A counter name must be an identifier.", argument[0].Span.Start);
        var name = Name(arguments[0]);
        var separator = "";
        if (plural)
            separator = arguments[1][0] is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.String } text } ? text.Value
                : throw new FactsPdfException("FPDF1202", "counters() needs a separator string.", arguments[1][0].Span.Start);
        var style = "decimal";
        if (arguments.Count == expected + 1)
        {
            var argument = arguments[^1][0];
            style = argument is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } token } ? token.Value.ToLowerInvariant()
                : throw new FactsPdfException("FPDF1202", "A counter style must be an identifier.", argument.Span.Start);
            if (!CounterStyles.Supported(style))
                throw new FactsPdfException("FPDF1202",
                    $"counter styles supported are {CounterStyles.SupportedList}.",
                    argument.Span.Start);
        }
        return plural ? ('S', name, separator, style) : ('C', name, "", style);
    }

    // Lowers flex, flex-flow and gap to their longhands through the normal cascade, so a later
    // longhand overrides one component and the shorthand resets every omitted one.
    private static List<(CssProperty Target, string Value, int Offset, string Name)> CompileFlexShorthand(string name,
        List<string> terms, CssTokenComponent[] tokens)
    {
        var longhands = new List<(CssProperty Target, string Value, int Offset, string Name)>(3);
        void emit(CssProperty target, string value, int offset, string longhand) => longhands.Add((target, value, offset, longhand));
        var start = tokens.Length > 0 ? tokens[0].Token.Span.Start : 0;
        if (terms.Count == 1 && Wide(terms[0]))
        {
            switch (name)
            {
                case "flex":
                    emit(CssProperty.FlexGrow, terms[0], start, "flex-grow");
                    emit(CssProperty.FlexShrink, terms[0], start, "flex-shrink");
                    emit(CssProperty.FlexBasis, terms[0], start, "flex-basis");
                    break;
                case "flex-flow":
                    emit(CssProperty.FlexDirection, terms[0], start, "flex-direction");
                    emit(CssProperty.FlexWrap, terms[0], start, "flex-wrap");
                    break;
                default:
                    emit(CssProperty.RowGap, terms[0], start, "row-gap");
                    emit(CssProperty.ColumnGap, terms[0], start, "column-gap");
                    break;
            }
            return longhands;
        }
        for (var i = 0; i < terms.Count; i++)
            if (Wide(terms[i]))
                throw new FactsPdfException("FPDF1202", "CSS-wide keyword must be the only shorthand value.",
                    tokens[i].Token.Span.Start);
        if (name == "gap")
        {
            if (terms.Count > 2)
                throw new FactsPdfException("FPDF1202", "gap accepts a row gap and an optional column gap.", start);
            CssFlexValues.Validate("row-gap", terms[0], tokens[0].Token.Span.Start);
            var column = terms.Count == 2 ? 1 : 0;
            CssFlexValues.Validate("column-gap", terms[column], tokens[column].Token.Span.Start);
            emit(CssProperty.RowGap, terms[0], tokens[0].Token.Span.Start, "row-gap");
            emit(CssProperty.ColumnGap, terms[column], tokens[column].Token.Span.Start, "column-gap");
            return longhands;
        }
        if (name == "flex-flow")
        {
            if (terms.Count > 2)
                throw new FactsPdfException("FPDF1202", "flex-flow accepts a direction and a wrap keyword.", start);
            string direction = "row", wrap = "nowrap";
            bool sawDirection = false, sawWrap = false;
            for (var i = 0; i < terms.Count; i++)
            {
                var at = tokens[i].Token.Span.Start;
                if (terms[i] is "row" or "row-reverse" or "column" or "column-reverse" && !sawDirection)
                {
                    CssFlexValues.Validate("flex-direction", terms[i], at);
                    direction = terms[i]; sawDirection = true;
                }
                else if (terms[i] is "nowrap" or "wrap" or "wrap-reverse" && !sawWrap)
                {
                    CssFlexValues.Validate("flex-wrap", terms[i], at);
                    wrap = terms[i]; sawWrap = true;
                }
                else throw new FactsPdfException("FPDF1202", "flex-flow accepts one direction and one wrap keyword.", at);
            }
            emit(CssProperty.FlexDirection, direction, start, "flex-direction");
            emit(CssProperty.FlexWrap, wrap, start, "flex-wrap");
            return longhands;
        }
        // flex: none | auto | [ <grow> <shrink>? || <basis> ]. A number omitted from the
        // shorthand is 1 for shrink and the basis becomes 0%, unlike the longhand initial values.
        string grow = "1", shrink = "1", basis = "0%";
        if (terms.Count == 1 && terms[0] is "none" or "auto")
        {
            (grow, shrink, basis) = terms[0] == "none" ? ("0", "0", "auto") : ("1", "1", "auto");
        }
        else
        {
            if (terms.Count > 3)
                throw new FactsPdfException("FPDF1202", "flex accepts a grow factor, a shrink factor and a basis.", start);
            var numbers = 0;
            var sawBasis = false;
            var basisBeforeNumbers = false;
            for (var i = 0; i < terms.Count; i++)
            {
                var at = tokens[i].Token.Span.Start;
                // A unitless zero is a basis only where no further factor can stand (after two numbers).
                var isNumber = tokens[i].Token.Kind == CssSyntaxTokenKind.Number
                    && !(numbers == 2 && !sawBasis);
                if (isNumber)
                {
                    if (numbers == 2 || sawBasis && numbers > 0 && !basisBeforeNumbers)
                        throw new FactsPdfException("FPDF1202", "flex factors must be adjacent.", at);
                    CssFlexValues.Validate("flex-grow", terms[i], at);
                    if (numbers == 0) grow = terms[i]; else shrink = terms[i];
                    numbers++;
                }
                else
                {
                    if (sawBasis)
                        throw new FactsPdfException("FPDF1202", "flex accepts one basis.", at);
                    CssFlexValues.Validate("flex-basis", terms[i], at);
                    basis = terms[i]; sawBasis = true;
                    basisBeforeNumbers = numbers == 0;
                }
            }
            if (numbers == 0) grow = "1";
        }
        emit(CssProperty.FlexGrow, grow, start, "flex-grow");
        emit(CssProperty.FlexShrink, shrink, start, "flex-shrink");
        emit(CssProperty.FlexBasis, basis, start, "flex-basis");
        return longhands;
    }

    // Lowers place-content, place-items and place-self (CSS Box Alignment 3) to their
    // align-* and justify-* longhands through the normal cascade.
    private static List<(CssProperty Target, string Value, int Offset, string Name)> CompilePlaceShorthand(string name,
        List<string> terms, CssTokenComponent[] tokens)
    {
        var (alignProp, alignName, justifyProp, justifyName) = name switch
        {
            "place-content" => (CssProperty.AlignContent, "align-content", CssProperty.JustifyContent, "justify-content"),
            "place-items" => (CssProperty.AlignItems, "align-items", CssProperty.JustifyItems, "justify-items"),
            _ => (CssProperty.AlignSelf, "align-self", CssProperty.JustifySelf, "justify-self")
        };
        var start = tokens.Length > 0 ? tokens[0].Token.Span.Start : 0;
        if (tokens.Length != terms.Count)
            throw new FactsPdfException("FPDF1202", $"{name} accepts one or two alignment keywords.", start);
        for (var i = 0; i < tokens.Length; i++)
            if (tokens[i].Token.Kind != CssSyntaxTokenKind.Ident)
                throw new FactsPdfException("FPDF1202", $"{name} accepts alignment keywords.", tokens[i].Token.Span.Start);
        if (terms.Count == 1 && Wide(terms[0]))
            return [(alignProp, terms[0], start, alignName), (justifyProp, terms[0], start, justifyName)];
        for (var i = 0; i < terms.Count; i++)
            if (Wide(terms[i]))
                throw new FactsPdfException("FPDF1202", "CSS-wide keyword must be the only shorthand value.",
                    tokens[i].Token.Span.Start);
        string? first = null, second = null;
        int firstOffset = start, secondOffset = start;
        var index = 0;
        while (index < terms.Count)
        {
            var valueOffset = tokens[index].Token.Span.Start;
            string value;
            if (terms[index] is "first" or "last" && index + 1 < terms.Count && terms[index + 1] == "baseline")
            {
                value = terms[index] + " baseline";
                index += 2;
            }
            else if (terms[index] is "safe" or "unsafe" && index + 1 < terms.Count)
            {
                value = terms[index] + " " + terms[index + 1];
                index += 2;
            }
            else
            {
                value = terms[index];
                index++;
            }
            if (first is null) { first = value; firstOffset = valueOffset; }
            else if (second is null) { second = value; secondOffset = valueOffset; }
            else throw new FactsPdfException("FPDF1202", $"{name} accepts at most two alignment values.", valueOffset);
        }
        var resolvedFirst = first ?? throw new FactsPdfException("FPDF1202", $"Empty {name} declaration.", start);
        var resolvedSecond = second ?? resolvedFirst;
        if (second is null) secondOffset = firstOffset;
        CssFlexValues.Validate(alignName, resolvedFirst, firstOffset);
        CssFlexValues.Validate(justifyName, resolvedSecond, secondOffset);
        return [(alignProp, resolvedFirst, firstOffset, alignName), (justifyProp, resolvedSecond, secondOffset, justifyName)];
    }

    private static CssTokenComponent[] NonWhitespaceTokens(IReadOnlyList<CssSyntaxComponent> values)
    {
        var count = 0;
        for (var i = 0; i < values.Count; i++)
            if (values[i] is CssTokenComponent { Token.Kind: not CssSyntaxTokenKind.Whitespace }) count++;
        if (count == 0) return [];
        var tokens = new CssTokenComponent[count];
        count = 0;
        for (var i = 0; i < values.Count; i++)
            if (values[i] is CssTokenComponent { Token.Kind: not CssSyntaxTokenKind.Whitespace } token) tokens[count++] = token;
        return tokens;
    }

    private static bool NoEscapes(CssSyntaxToken token) => !token.Raw.Contains('\\');

    private static List<string> Terms(CssDeclarationNode node)
    {
        // Sized to the non-whitespace components (each becomes one term or throws), and walked by
        // index so no array enumerator is boxed per declaration.
        var values = node.Values;
        var capacity = 0;
        for (var i = 0; i < values.Count; i++)
            if (values[i] is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) capacity++;
        var terms = new List<string>(capacity);
        var whitespace = true;
        for (var i = 0; i < values.Count; i++)
        {
            var component = values[i];
            if (component is CssTokenComponent x && x.Token.Kind == CssSyntaxTokenKind.Whitespace)
            { whitespace = true; continue; }
            if (!whitespace) throw new FactsPdfException("FPDF1202", "CSS terms require whitespace separators.", component.Span.Start);
            if (component is not CssTokenComponent t)
                throw new FactsPdfException("FPDF1202", "CSS functions/blocks are unsupported in box values.", component.Span.Start);
            var token = t.Token;
            var value = token.Kind switch
            {
                CssSyntaxTokenKind.Ident or CssSyntaxTokenKind.Number => token.Value,
                // Without escapes the source text is exactly the joined value, so reuse it.
                CssSyntaxTokenKind.Dimension => NoEscapes(token) ? token.Raw : token.Value + token.Unit,
                CssSyntaxTokenKind.Percentage => NoEscapes(token) ? token.Raw : token.Value + "%",
                CssSyntaxTokenKind.Hash => NoEscapes(token) ? token.Raw : "#" + token.Value,
                _ => throw new FactsPdfException("FPDF1202", "Unsupported CSS value token.", token.Span.Start)
            };
            terms.Add(value.ToLowerInvariant());
            whitespace = false;
        }
        return terms;
    }

    private static readonly (CssProperty Property, string Name)[] CornerProperties =
    [
        (CssProperty.BorderTopLeftRadius, "border-top-left-radius"), (CssProperty.BorderTopRightRadius, "border-top-right-radius"),
        (CssProperty.BorderBottomRightRadius, "border-bottom-right-radius"), (CssProperty.BorderBottomLeftRadius, "border-bottom-left-radius")
    ];

    // The four corners (top-left, top-right, bottom-right, bottom-left) of a border-radius value: one to four
    // radii, or one to four horizontal and one to four vertical ones around a slash.
    private static string[] CornerValues(CssDeclarationNode node)
    {
        var slash = -1;
        for (var i = 0; i < node.Values.Count && slash < 0; i++)
            if (node.Values[i] is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Delim, Value: "/" } }) slash = i;
        if (slash >= 0)
        {
            var horizontal = ExpandFour(Radii(node with { Values = [.. node.Values.Take(slash)] }, 4));
            var vertical = ExpandFour(Radii(node with { Values = [.. node.Values.Skip(slash + 1)] }, 4));
            if (Wide(horizontal[0]) || Wide(vertical[0])) throw InvalidRadius(node.Span.Start);
            return [.. horizontal.Zip(vertical, Corner)];
        }
        var radii = Radii(node, 4);
        // -webkit-border-radius: a b is the legacy spelling of a / b.
        if (radii.Length == 2 && node.Name.StartsWith('-'))
        {
            var corner = Corner(radii[0], radii[1]);
            return [corner, corner, corner, corner];
        }
        return ExpandFour(radii);
    }

    // The value of one corner longhand: one radius, or a horizontal and a vertical one.
    private static string CornerValue(CssDeclarationNode node)
    {
        var radii = Radii(node, 2);
        return radii.Length == 1 ? radii[0] : Corner(radii[0], radii[1]);
    }

    private static string Corner(string horizontal, string vertical) =>
        horizontal == vertical ? horizontal : horizontal + " " + vertical;

    private static string[] Radii(CssDeclarationNode node, int most)
    {
        var radii = Terms(node).ToArray();
        if (radii.Length == 0 || radii.Length > most) throw InvalidRadius(node.Span.Start);
        var tokens = NonWhitespaceTokens(node.Values);
        for (var i = 0; i < radii.Length; i++)
        {
            if (Wide(radii[i]) && radii.Length == 1) continue;
            if (tokens[i].Token.Kind == CssSyntaxTokenKind.Number && CssBoxValues.IsExactlyUnitlessZero(radii[i])) radii[i] = "0";
            _ = CssPaintValues.BorderRadius(radii[i], tokens[i].Token.Span.Start);
        }
        return radii;
    }

    private static FactsPdfException InvalidRadius(int offset) => new("FPDF1202",
        "border-radius takes one to four lengths or percentages, optionally followed by a slash and one to four more; a corner longhand takes one or two.", offset);

    // The term a one-to-four value shorthand gives side i (TRBL), as CSS expands it.
    private static int SideSource(int count, int side) => count switch
    {
        1 => 0,
        2 => side % 2,
        3 => side == 3 ? 1 : side,
        _ => side
    };

    private static string[] ExpandFour(string[] parts) => parts.Length switch
    {
        1 => [parts[0], parts[0], parts[0], parts[0]],
        2 => [parts[0], parts[1], parts[0], parts[1]],
        3 => [parts[0], parts[1], parts[2], parts[1]],
        4 => parts,
        _ => throw new InvalidOperationException("Invalid shorthand arity.")
    };

    /// <summary>
    /// Break values as Chrome prints them. Chrome 158 inserts no blank page for a page side, so
    /// left, right, recto and verso break exactly like page (measured: <c>break-before:right</c>
    /// after a first page prints two pages, never a blank one) and only choose the page's
    /// <c>:left</c>/<c>:right</c> rules, which follow the page number anyway. avoid-page is avoid on
    /// paged media. The column values act only inside a multi-column container, which a report never
    /// has (column-count and column-width accept only auto), so they break and avoid nothing.
    /// </summary>
    // Whether a later display declaration of the same block wins over the one at index: one that is not less
    // important and whose value Chrome knows (a prefixed -ms- or -moz- value is no declaration to it).
    private static bool LaterDisplay(IReadOnlyList<CssDeclarationNode> nodes, int index)
    {
        for (var i = index + 1; i < nodes.Count; i++)
        {
            if (!nodes[i].Name.Equals("display", StringComparison.OrdinalIgnoreCase) || nodes[index].Important && !nodes[i].Important) continue;
            string? value = null;
            var single = true;
            foreach (var component in nodes[i].Values)
                if (component is not CssTokenComponent { Token: var part }) single = false;
                else if (part.Kind == CssSyntaxTokenKind.Whitespace) continue;
                else if (part.Kind != CssSyntaxTokenKind.Ident || value is not null) single = false;
                else value = part.Value.ToLowerInvariant();
            if (single && value is not null && !value.StartsWith("-ms-", StringComparison.Ordinal) && !value.StartsWith("-moz-", StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    internal static string BreakValue(string name, string token) => name switch
    {
        "break-before" or "break-after" => token switch
        {
            "left" or "right" or "recto" or "verso" => "page",
            "avoid-page" => "avoid",
            _ => token
        },
        _ => token
    };

    private static void ValidateComponent(string name, string token, int offset)
    {
        if (name == "font-size")
        {
            // Parse relative syntax even for a rule that does not match any
            // element. Actual parent-relative resolution happens after cascade.
            if (!InlineCss.KeywordFontSize(token, ValidationStyle.FontSize).HasValue
                && !InlineCss.RootRelativeScale(token, offset, double.MaxValue).HasValue
                && !InlineCss.RelativeFontSizeScale(token, offset).HasValue)
                _ = InlineCss.Apply(ValidationStyle with { }, name, token,
                    paragraph: true, inline: false, offset);
        }
        else if (name == "line-height")
        {
            // A valid relative value may fit a computed 30pt element but not
            // the static 12pt validation style. Defer computed-height bounds
            // to the winning declaration, as for relative font-size.
            if (CssBoxValues.UsesFontMetricUnit(token))
                _ = CssBoxValues.Length(token, offset, allowRem: true, allowEm: true);
            else if (!InlineCss.RootRelativeScale(token, offset, double.MaxValue).HasValue
                && !InlineCss.RelativeLineHeightScale(token, offset).HasValue)
                _ = InlineCss.Apply(ValidationStyle with { }, name, token,
                    paragraph: true, inline: false, offset);
        }
        else if (name is ("text-indent" or "letter-spacing" or "word-spacing")
            && (token.EndsWith("em", StringComparison.Ordinal) || CssBoxValues.UsesFontMetricUnit(token)))
        {
            // Check syntax even for an unmatched selector, but resolve the
            // final font and bounded glyph advance only for the CSS winner.
            // word-spacing may be negative; the magnitude is checked.
            _ = CssBoxValues.Length(name == "word-spacing" && token.StartsWith('-') ? token[1..] : token,
                offset, allowRem: true, allowEm: true, allowNegative: name == "text-indent");
        }
        else if (name == "text-decoration-thickness")
        {
            if (token != "auto")
            {
                var length = CssBoxValues.Length(token, offset, allowRem: true, allowEm: true);
                // Relative widths may change when a selector wins the cascade.
                // Absolute out-of-range values fail even in unmatched rules.
                var relative = token.EndsWith("em", StringComparison.Ordinal);
                // Never silently accept an unmatched relative length that cannot
                // become valid at any supported 1–144pt font size.
                if (length.IsPercent ||
                    (relative && (length.Value <= 0 || length.Value > 12 || length.Value * 144 < 0.2)) ||
                    (!relative && length.Value is < 0.2 or > 12))
                    throw new FactsPdfException("FPDF1202",
                        "Text-decoration thickness requires auto or a bounded positive length (0.2pt to 12pt after resolving em/rem).", offset);
            }
        }
        else if (name == "text-underline-offset")
        {
            if (token != "auto")
            {
                var length = CssBoxValues.Length(token, offset, allowRem: true, allowEm: true);
                // Validate unmatched rules as well as winners. Relative lengths
                // will be range-checked again against the computed font.
                if (length.IsPercent || length.Value > 24)
                    throw new FactsPdfException("FPDF1202",
                        "Text-underline-offset requires auto or a nonnegative 0–24pt physical/em/rem length.", offset);
            }
        }
        else if (name is "flex-direction" or "flex-wrap" or "justify-content" or "align-items" or "align-self" or "align-content"
            or "flex-grow" or "flex-shrink" or "flex-basis" or "column-gap" or "row-gap" or "order"
            or "justify-items" or "justify-self")
            CssFlexValues.Validate(name, token, offset);
        else if (name == "list-style-type")
            _ = ListMarkerTypes.Parse(token, offset);
        else if (name == "list-style-position")
        {
            if (token is not ("inside" or "outside"))
                throw new FactsPdfException("FPDF1202",
                    "list-style-position supports only inside or outside.", offset);
        }
        else if (name == "break-inside")
        {
            if (token is not ("auto" or "avoid" or "avoid-page" or "avoid-column"))
                throw new FactsPdfException("FPDF1202",
                    "Report break-inside accepts only auto, avoid, avoid-page or avoid-column.", offset);
        }
        else if (name == "vertical-align")
        {
            // baseline passes here; the cascade drops it outside cells and img/svg and rejects it
            // on td/th. text-top, text-bottom and lengths pass for inline img/svg; the cascade
            // rejects them on td/th.
            if (!InlineVerticalAlign.TryParse(token, out _))
                throw new FactsPdfException("FPDF1202",
                    "vertical-align supports baseline, middle, top, bottom, text-top, text-bottom, lengths and percentages (table cells: top, middle and bottom).", offset);
        }
        else if (name == "object-fit") _ = CssObjectValues.Fit(token, offset);
        else if (name == "float")
        {
            if (token is not ("none" or "left" or "right" or "inline-start" or "inline-end"))
                throw new FactsPdfException("FPDF1202", "float requires none, left, right, inline-start or inline-end.", offset);
        }
        else if (name == "clear")
        {
            if (token is not ("none" or "left" or "right" or "both" or "inline-start" or "inline-end"))
                throw new FactsPdfException("FPDF1202", "clear requires none, left, right, both, inline-start or inline-end.", offset);
        }
        else if (name == "table-layout")
        {
            if (token is not ("auto" or "fixed"))
                throw new FactsPdfException("FPDF1202", "table-layout requires auto or fixed.", offset);
        }
        else if (name == "hyphens")
        {
            if (token == "auto")
                throw new FactsPdfException("FPDF1202",
                    "hyphens:auto needs a hyphenation dictionary for the language, which Chrome loads at run time; use none or manual (soft hyphens).", offset);
            if (token is not ("none" or "manual"))
                throw new FactsPdfException("FPDF1202", "hyphens requires none or manual.", offset);
        }
        else if (name is "overflow-x" or "overflow-y")
        {
            if (token is not ("visible" or "hidden" or "clip" or "scroll" or "auto"))
                throw new FactsPdfException("FPDF1202", "overflow supports visible, hidden, clip, scroll and auto.", offset);
        }
        else if (name == "text-overflow")
        {
            if (token is not ("clip" or "ellipsis"))
                throw new FactsPdfException("FPDF1202", "text-overflow supports clip and ellipsis.", offset);
        }
        else if (name == "outline-width") _ = CssPaintValues.OutlineWidth(token, offset);
        else if (name == "outline-offset") _ = CssPaintValues.OutlineOffset(token, offset);
        else if (name == "outline-style") _ = CssPaintValues.OutlineStyle(token, offset);
        else if (name == "outline-color") _ = CssPaintValues.BorderColor(token, offset);
        else if (name == "box-sizing")
        {
            if (token is not ("content-box" or "border-box"))
                throw new FactsPdfException("FPDF1202", "box-sizing requires content-box or border-box.", offset);
        }
        // width, min-width and max-width also take the sizing keywords (min-content, max-content,
        // fit-content, stretch); heights take percentages, which refer to the containing block's height.
        else if (name == "width")
        {
            if (CssBoxValues.SizeKeyword(token) == SizeKeyword.None && !DeferUnitlessLength(token)) _ = CssBoxValues.Width(token, offset);
        }
        else if (name == "min-width")
        {
            if (token != "auto" && CssBoxValues.SizeKeyword(token) == SizeKeyword.None && !DeferUnitlessLength(token))
                _ = CssBoxValues.Length(token, offset, allowRem: true, allowEm: true);
        }
        else if (name == "max-width")
        {
            if (token != "none" && CssBoxValues.SizeKeyword(token) == SizeKeyword.None && !DeferUnitlessLength(token))
                _ = CssBoxValues.Length(token, offset, allowRem: true, allowEm: true);
        }
        else if (name == "min-height")
        {
            if (token != "auto" && !DeferUnitlessLength(token)) _ = CssBoxValues.Length(token, offset, allowRem: true, allowEm: true);
        }
        else if (name == "max-height")
        {
            if (token != "none" && !DeferUnitlessLength(token)) _ = CssBoxValues.Length(token, offset, allowRem: true, allowEm: true);
        }
        else if (name == "height")
        {
            if (token != "auto" && !DeferUnitlessLength(token)) _ = CssBoxValues.Length(token, offset, allowRem: true, allowEm: true);
        }
        else if (name is "margin-left" or "margin-right")
        {
            // Negative on a block in block flow (CssStylesheets decides where the box is).
            if (token != "auto" && !DeferUnitlessLength(token)) _ = CssBoxValues.Length(token, offset, allowRem: true, allowEm: true, allowNegative: true);
        }
        else if (name is "margin-top" or "margin-bottom")
        {
            // auto computes to zero in block flow; quirks-mode bare numbers defer to layout.
            if (token != "auto" && !DeferUnitlessLength(token)) _ = CssBoxValues.Length(token, offset, allowRem: true, allowEm: true);
        }
        else if (name is "padding" or "padding-top" or "padding-right" or "padding-bottom" or "padding-left")
        {
            if (!DeferUnitlessLength(token)) _ = CssBoxValues.Length(token, offset, allowRem: true, allowEm: true);
        }
        else if (name is "background" or "background-color") _ = CssPaintValues.Background(token, offset);
        else if (name == "page")
        {
            if (token != "auto" && (token.Length == 0 || !(char.IsAsciiLetter(token[0]) || token[0] is '_' or '-')))
                throw new FactsPdfException("FPDF1202", "page supports auto or a custom identifier.", offset);
        }
        else if (name == "border-collapse")
        {
            if (token is not ("separate" or "collapse"))
                throw new FactsPdfException("FPDF1202", "border-collapse supports only separate and collapse.", offset);
        }
        else if (name.Contains("border", StringComparison.Ordinal))
        {
            if (name.EndsWith("width", StringComparison.Ordinal))
                _ = CssPaintValues.BorderWidth(token, offset, allowRelative: true);
            else if (name.EndsWith("style", StringComparison.Ordinal)) _ = CssPaintValues.EdgeStyle(token, offset);
            else if (name.EndsWith("color", StringComparison.Ordinal)) _ = CssPaintValues.EdgeColor(token, offset);
            else throw new InvalidOperationException("Shorthand validation should be handled separately.");
        }
        else
            _ = InlineCss.Apply(ValidationStyle with { }, name, token,
                paragraph: true, inline: false, offset);
    }

    private const string InvalidCssNote = "Invalid CSS (browsers drop this declaration; --strict false drops it with a warning)";

    // The padding and border-width declarations that no value of the property can satisfy: padding
    // never takes auto, and a border width is never a percentage. Browsers drop them as invalid CSS.
    private static bool NeverValid(CssDeclarationNode node)
    {
        var name = node.Name.ToLowerInvariant();
        var padding = name.StartsWith("padding", StringComparison.Ordinal);
        var width = name.StartsWith("border", StringComparison.Ordinal) && !name.Contains("radius", StringComparison.Ordinal)
            && !name.Contains("spacing", StringComparison.Ordinal) && !name.Contains("collapse", StringComparison.Ordinal)
            && !name.Contains("image", StringComparison.Ordinal) && !name.EndsWith("style", StringComparison.Ordinal)
            && !name.EndsWith("color", StringComparison.Ordinal);
        if (!padding && !width) return false;
        foreach (var value in node.Values)
            if (padding && value is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } ident }
                    && ident.Value.Equals("auto", StringComparison.OrdinalIgnoreCase)
                || width && value is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Percentage })
                return true;
        return false;
    }

    private static FactsPdfException NamedInvalid(FactsPdfException error, CssDeclarationNode node)
        => NeverValid(node) && !error.Message.Contains(InvalidCssNote, StringComparison.Ordinal)
            ? new(error.Code, $"{InvalidCssNote}: {error.Message[(error.Code.Length + 2)..]}", error.SourceOffset)
            : error;

    internal static CssSelector[] CompileSelectors(
        IReadOnlyList<CssSyntaxComponent> prelude, CssBudget budget, int offset, bool nested = false,
        CssNamespaces? namespaces = null)
        => CssSelectorParser.Compile(prelude, budget, offset, nested, namespaces);

    // A bare nonzero CSS number is invalid in standards mode (layout rejects it with FPDF1202)
    // but CSS quirks mode accepts it as pixels; keep it for the runtime check instead of rejecting here.
    private static bool DeferUnitlessLength(string token)
        => double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            && double.IsFinite(number) && number != 0;
}
