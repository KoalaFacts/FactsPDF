using FactsPDF.CssSyntax;

namespace FactsPDF;

/// <summary>
/// A style attribute's declarations as the cascade sees them. A fresh compile (<see cref="FirstOrder"/>
/// 0) is used as it is; a replayed one shares an earlier compile's declarations, seen at
/// <see cref="FirstOrder"/> + index and at each declaration's offset plus <see cref="OffsetShift"/>.
/// </summary>
internal readonly record struct InlineStyle(CssDeclaration[]? Declarations, int OffsetShift, int FirstOrder)
{
    // The attribute holds a will-change that makes the element's box a containing block (CssBudget). Such a
    // text is always a fresh compile, which a negative FirstOrder says without another field on every token.
    internal bool ContainsHint => FirstOrder < 0;
}

/// <summary>Per-conversion compiled rules. No static mutable cache, network access or public DOM dependency.</summary>
internal sealed class CssStylesheets
{
    // Refused: the first declaration of the rule that is valid CSS the renderer does not implement. It is
    // not among Declarations; an element the selector matches fails with it, and a rule that selects no
    // element (most of a CSS framework on a business document) cannot change the page, so it is accepted.
    private sealed record Rule(CssSelector Selector, CssDeclaration[] Declarations, Layer? Layer = null, FactsPdfException? Refused = null);
    // Layer: where the declaration's cascade layer sorts (see LayerOrder), compared after importance and
    // the style attribute and before specificity, as the cascade orders them.
    private readonly record struct Winner(CssDeclaration Declaration, bool Inline, CssSpecificity Specificity, int Layer = 0, bool UserAgent = false)
    {
        internal bool Beats(Winner other)
        {
            var c = Declaration.Important.CompareTo(other.Declaration.Important); if (c != 0) return c > 0;
            c = Inline.CompareTo(other.Inline); if (c != 0) return c > 0;
            c = Layer.CompareTo(other.Layer); if (c != 0) return c > 0;
            c = Specificity.CompareTo(other.Specificity); return c != 0 ? c > 0 : Declaration.Order >= other.Declaration.Order;
        }
    }
    private readonly Dictionary<string, List<Rule>> ids = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Rule>> classes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Rule>> types = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Rule> universal = [];
    // Style attribute texts already compiled in this conversion, with the value offset they were
    // compiled at. Bounded so a page of distinct styles keeps no more than a small table.
    private const int MaxCompiledStyles = 256, MaxCompiledStyleLength = 1_024;
    private readonly Dictionary<string, (CssDeclaration[] Declarations, int ValueOffset)> compiledStyles = new(StringComparer.Ordinal);
    // The views Compute offers a replayed style attribute through, one per declaration position,
    // retargeted for every element (see CssDeclaration.Slot). Nothing keeps them past Compute:
    // the box cache stores the shared compiled declarations.
    private readonly List<CssDeclaration.Slot> inlineSlots = [];
    // Allocate for every accepted CSS property; new bounded components must
    // not index past the last legacy enum member in Native AOT or managed builds.
    // The cascade tables are pooled per thread like the token list: they are taken by a sheet and returned when the
    // document has been read (ReturnPooled), so a conversion allocates them only the first time.
    private readonly Winner?[] winners;
    [ThreadStatic] private static Winner?[]? pooledWinners, pooledUserAgentWinners;
    [ThreadStatic] private static CssStylesheets? lastCreated;

    /// <summary>Returns the calling thread's most recent sheet's cascade tables to the pool; call once its document is read.</summary>
    internal static void ReturnPooled()
    {
        if (lastCreated is not { } sheet) return;
        lastCreated = null;
        Array.Clear(sheet.winners); Array.Clear(sheet.userAgentWinners);
        pooledWinners = sheet.winners; pooledUserAgentWinners = sheet.userAgentWinners;
    }
    // The user-agent declarations that won for the element being computed (see UserAgentStyleSheet),
    // merged into winners for every property no author declaration (or a revert) decided.
    private readonly Winner?[] userAgentWinners;
    // Matching the user-agent rules is no author work: it never charges the conversion's CSS budgets.
    private readonly CssBudget userAgentBudget;
    // Text styles computed from nothing but user-agent declarations on a shared parent style, by parent,
    // element and root font size: siblings of one element name share one style, as they share the box.
    private const int MaxUserAgentTextStyles = 64;
    internal const string FloatHosts = "float is supported on report panels (div, section, ...), paragraphs and headings, not on inline elements, images, form controls, tables and their parts, lists, list items, body, html or pseudo-elements.";
    private readonly Dictionary<UserAgentTextKey, TextStyle> userAgentTextStyles = [];
    // Compared by the parent style's identity, not by its value: hashing a whole style per element would cost more than it saves.
    // Matched is the set of the element name's user-agent rules that matched (a bit per rule, in sheet order):
    // an attribute or ancestor condition (abbr[title]) makes elements of one name differ.
    private readonly record struct UserAgentTextKey(TextStyle Parent, string Element, double RootFontSize, ulong Matched) : IEquatable<UserAgentTextKey>
    {
        public bool Equals(UserAgentTextKey other) => ReferenceEquals(Parent, other.Parent)
            && string.Equals(Element, other.Element, StringComparison.Ordinal) && RootFontSize.Equals(other.RootFontSize)
            && Matched == other.Matched;
        public override int GetHashCode() => HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Parent), Element, RootFontSize, Matched);
    }

    /// <summary>The value of the text-align declaration that won the cascade for the element the
    /// last <see cref="Compute"/> call computed, or null when none applied to it.</summary>
    /// <summary>The offset of a declaration that won on the last computed element with an inline-start or
    /// inline-end side, which the compiler took as left or right; -1 without one.</summary>
    internal int LastLeftToRightSide()
    {
        foreach (var winner in winners)
            if (winner is { Declaration.LeftToRightSide: true } side) return side.Declaration.Offset;
        // One that lost its left-to-right side may still win the side it names in right-to-left text.
        if (lostSides is not null)
            foreach (var lost in lostSides)
                if (winners[(int)Opposite(lost.Declaration.Property)] is not { UserAgent: false } other || lost.Beats(other)) return lost.Declaration.Offset;
        return -1;

        static CssProperty Opposite(CssProperty side) => side switch
        {
            CssProperty.MarginLeft => CssProperty.MarginRight, CssProperty.MarginRight => CssProperty.MarginLeft,
            CssProperty.PaddingLeft => CssProperty.PaddingRight, CssProperty.PaddingRight => CssProperty.PaddingLeft,
            CssProperty.BorderLeftWidth => CssProperty.BorderRightWidth, CssProperty.BorderRightWidth => CssProperty.BorderLeftWidth,
            CssProperty.BorderLeftStyle => CssProperty.BorderRightStyle, CssProperty.BorderRightStyle => CssProperty.BorderLeftStyle,
            CssProperty.BorderLeftColor => CssProperty.BorderRightColor, CssProperty.BorderRightColor => CssProperty.BorderLeftColor,
            CssProperty.BorderTopLeftRadius => CssProperty.BorderTopRightRadius, CssProperty.BorderTopRightRadius => CssProperty.BorderTopLeftRadius,
            CssProperty.BorderBottomLeftRadius => CssProperty.BorderBottomRightRadius, CssProperty.BorderBottomRightRadius => CssProperty.BorderBottomLeftRadius,
            _ => side,
        };
    }
    // The inline-start and inline-end sides of this element that a declaration of the physical side beat.
    private List<Winner>? lostSides;
    internal string? LastTextAlign => winners[(int)CssProperty.TextAlign]?.Declaration.Value;
    // Boxes computed earlier in this conversion, keyed by everything their box declarations read
    // (see Compute). Bounded so a page of distinct styles keeps no more than a small table.
    private const int MaxComputedBoxes = 256;
    private readonly Dictionary<int, ComputedBox> computedBoxes = [];
    private sealed record ComputedBox(string Element, BoxStyle ParentBox, double RootFontSize, double FontSize,
        Rgb Color, ListMarkerKind? ListTypeHint, CssDeclaration[] Writes, bool UserAgentVerticalAlign, BoxStyle Box);
    private readonly CssBudget budget;
    private readonly PdfOptions options;
    /// <summary>The html element's computed text style once it is read, for rlh.</summary>
    internal TextStyle? ComputedRoot { get; set; }
    private readonly CssSyntaxLimits syntaxLimits;
    // What the element being computed gives em, rem and font-size percentages in math functions.
    // State only math, animations, layers and revert-layer need, allocated on first use.
    private sealed class Extras
    {
        internal double MathParentFontSize, MathElementFontSize, MathRootFontSize;
        internal (double Width, double Height)? Viewport;
        internal Dictionary<string, List<(Layer? Layer, CssAtRuleNode Rule)>>? KeyframesByName;
        internal Dictionary<(string Name, int Offset), CssDeclaration[]>? KeyframeStates;
        internal List<Winner>? Offered;
        internal Layer? LayerRoot;
        // The animation longhands' cascade winners, apart from the main table, which they would only enlarge.
        internal readonly Winner?[] Animation = new Winner?[(int)CssProperty.AnimationTimingFunction - (int)CssProperty.AnimationName + 1];
        // The position and offset winners of a panel that is laid out as static whatever they say.
        internal readonly Winner?[] Unplaced = new Winner?[(int)CssProperty.ZIndex - (int)CssProperty.Position + 1];
    }
    private Extras? extras;
    private Extras X => extras ??= new();
    // Whether a selector reads sibling positions or emptiness, and the script and template elements
    // collection dropped (each with the token index it preceded), which still count as siblings.
    private bool usesStructure;
    private List<(int Token, string Name, HtmlToken Source)>? dropped;

    /// <summary>The script, template and noscript elements collection dropped, each with the token index it
    /// preceded: they are in the DOM (an in-document link can name one) but never get a box.</summary>
    internal IReadOnlyList<(int Token, string Name, HtmlToken Source)>? Dropped => dropped;

    /// <summary>The text of the document's first title element, normalised as <c>document.title</c>
    /// is, or null when the page has no title element or its title is blank.</summary>
    internal string? DocumentTitle { get; private set; }

    private bool metaDark;

    /// <summary>Whether the document prints on Chrome's dark scheme: the root element's color-scheme
    /// (stylesheet or style attribute) if declared, else the first valid meta color-scheme.</summary>
    internal bool Dark => budget.RootDark ?? metaDark;

    /// <summary>Where an appearance:base or var() declaration that could reach a form control was written, or -1.</summary>
    internal int AppearanceOffset => budget.AppearanceOffset;

    /// <summary>Where an accent-color declaration other than auto was written, or -1.</summary>
    internal int AccentColorOffset => budget.AccentColorOffset;

    /// <summary>The document's element positions, built by <see cref="TrackPositions"/> only when a
    /// selector needs them.</summary>
    internal HtmlElementPositions? Positions { get; private set; }

    /// <summary>Builds <see cref="Positions"/> from the collected tokens when a selector uses a
    /// structural pseudo-class.</summary>
    internal void TrackPositions(List<HtmlToken> tokens, CancellationToken cancellation)
    {
        if (usesStructure) Positions = HtmlElementPositions.Build(tokens, dropped, cancellation);
    }
    // Custom property and var() declarations an element matched, kept until every other declaration
    // has been offered: custom properties cascade by name, then each var() declaration is compiled
    // against the element's computed custom properties and offered at its own cascade position.
    private readonly record struct Deferral(CssDeclaration Shared, int Order, int Offset, bool Inline, CssSpecificity Specificity, int Layer = 0)
    {
        internal bool Beats(Deferral other)
        {
            var c = Shared.Important.CompareTo(other.Shared.Important); if (c != 0) return c > 0;
            c = Inline.CompareTo(other.Inline); if (c != 0) return c > 0;
            c = Layer.CompareTo(other.Layer); if (c != 0) return c > 0;
            c = Specificity.CompareTo(other.Specificity); return c != 0 ? c > 0 : Order >= other.Order;
        }
    }
    private readonly List<Deferral> customDeclarations = [], pendingDeclarations = [];
    // Every declaration offered to the element being computed, kept only when a stylesheet uses revert-layer.
    private List<Winner> offered => X.Offered ??= [];
    // The computed custom properties of each element on the current ancestor path, by depth.
    private readonly List<CssCustomEnvironment> environments = [];
    private readonly List<CssDeclaration.Slot> substitutionSlots = [];
    // var() declarations already compiled for a computed custom property set (and, for a style
    // attribute, its element). Bounded like the other per-conversion tables, by entries and by the
    // substituted syntax nodes the entries were compiled from (at most MaxCssSyntaxNodes in all).
    private const int MaxSubstitutions = 256;
    private readonly Dictionary<(CssDeclaration Declaration, CssCustomEnvironment Environment, string? Element), (CssDeclaration[] Declarations, FactsPdfException? Warning)> substitutions = [];
    private long substitutionNodes;
    /// <summary>The compiled <c>@page</c> rules, or null when the stylesheets have none.</summary>
    internal CssPageRules? PageRules { get; private set; }

    // The @font-face rules in source order, and the conversion's resolver of font-family lists over
    // them and the caller's registered families (created when the first list is resolved, after
    // every stylesheet has been collected).
    private List<FontFaceRule>? fontFaceRules;
    private FontFamilyResolver? fonts;
    internal FontFamilyResolver Fonts => fonts ??= new(options, fontFaceRules ?? []);

    /// <summary>Whether any declaration sets a counter or prints one, so the reader tracks counters.</summary>
    internal bool UsesCounters => budget.UsesCounters;

    private CssStylesheets(PdfOptions options, CancellationToken token)
    {
        if (options.MaxCssCharacters < 1 || options.MaxCssSelectors < 1 || options.MaxCssDeclarations < 1 || options.MaxCssMatchOperations < 1 || options.MaxCssCustomProperties < 1)
            throw new ArgumentOutOfRangeException(nameof(options), "CSS budgets must be positive.");
        this.options = options;
        // Every cascade slot before the animation longhands, which have their own table (Extras.Animation).
        winners = pooledWinners ?? new Winner?[(int)CssProperty.AnimationName];
        userAgentWinners = pooledUserAgentWinners ?? new Winner?[UserAgentStyleSheet.Properties.Length];
        pooledWinners = pooledUserAgentWinners = null;
        lastCreated = this;
        budget = new(options, token);
        userAgentBudget = new(UserAgentStyleSheet.Unlimited, token);
        syntaxLimits = new(options.MaxCssCharacters, options.MaxCssSyntaxNodes, options.MaxCssSyntaxDepth, Cancellation: token);
    }
    /// <summary>
    /// Compiles every style element and style attribute, and appends each HTML token it reads to
    /// <paramref name="tokens"/> so the document reader walks the same tokens instead of tokenizing
    /// the page again. The list is complete only when this method returns.
    /// </summary>
    internal static CssStylesheets Collect(string html, PdfOptions options, List<HtmlToken> tokens, CancellationToken token)
        => Collect(html, options, tokens, null, token);

    // mediaArea: the page area media queries read, when an @page size or margin found by a first pass
    // changes it (see the end of this method); null reads the writer's page area.
    private static CssStylesheets Collect(string html, PdfOptions options, List<HtmlToken> tokens,
        (double Width, double Height)? mediaArea, CancellationToken token)
    {
        var sheet = new CssStylesheets(options, token) { mediaAreaOverride = mediaArea }; var elements = 0;
        var depth = new HtmlDocumentReader.OpenElements(options.MaxDepth);
        // Sized once instead of doubling past the pooled capacity (each doubling copies every
        // reference so far). Within the element limit, so an input that fails it early pays for
        // no more slots than it may hold. Up to four more hold the html, head and body tags the HTML
        // parser implies (HtmlImpliedElements); a page that omits end tags grows the list as usual.
        tokens.EnsureCapacity((int)Math.Min(EstimateTokens(html), 3L * options.MaxElements + 2) + 4);
        // A template's contents are inert (HTML: a document fragment that is never rendered), so
        // its tokens, style elements and style attributes are counted against the element limit
        // and then dropped before any pass sees them; the page renders as if it were absent.
        var templates = 0; var templateOffset = -1; var insideTitle = false; string? insideScript = null; var insideColgroup = false;
        // The document's title is its first title element in tree order (also one in body, which
        // is dropped here like script because it is never rendered); only that element's text counts.
        var metaSchemes = new List<HtmlMeta.Scheme>();
        var titleSeen = false; var captureTitle = false; var svgDepth = 0;
        // A style element whose type is not CSS is not a stylesheet: non-strict mode ignores its text.
        var ignoredStyle = false;
        var shape = new HtmlImpliedElements();
        foreach (var item in HtmlTokens.Read(html, token))
        {
            token.ThrowIfCancellationRequested();
            if (item.Kind is HtmlTokenKind.Start or HtmlTokenKind.End && item.Value == "template")
            {
                if (item.Kind == HtmlTokenKind.End)
                {
                    if (templates == 0) throw new FactsPdfException("FPDF1101", "Unexpected end tag 'template'.", item.Offset);
                    templates--;
                    continue;
                }
                if (++elements > options.MaxElements) throw new FactsPdfException("FPDF1002", "Element limit exceeded.", item.Offset);
                // A declarative shadow root is rendered by browsers, so dropping it would lose content.
                if (item.Attributes!.ContainsKey("shadowrootmode"))
                    throw new FactsPdfException("FPDF1103", "Declarative shadow DOM (template shadowrootmode) is not supported.", item.Offset);
                if (templates++ == 0)
                {
                    templateOffset = item.Offset;
                    shape.Dropped(tokens, "template");
                    (sheet.dropped ??= []).Add((tokens.Count, "template", item));
                }
                continue;
            }
            if (templates > 0)
            {
                if (item.Kind == HtmlTokenKind.Start && ++elements > options.MaxElements)
                    throw new FactsPdfException("FPDF1002", "Element limit exceeded.", item.Offset);
                continue;
            }
            // FactsPDF runs no scripts, and a script element is never rendered (display:none in the
            // HTML user-agent sheet), so it is counted against the element limit and dropped with
            // its attributes; the tokenizer has already skipped its data (R5cj).
            // A noscript element is dropped the same way: with scripting enabled (as when a browser
            // prints a page) its content is raw text and the user-agent sheet gives it
            // display:none !important, so no author rule shows it.
            if (item.Kind is HtmlTokenKind.Start or HtmlTokenKind.End && item.Value is "script" or "noscript")
            {
                var raw = item.Value;
                if (item.Kind == HtmlTokenKind.End)
                {
                    if (insideScript != raw) throw new FactsPdfException("FPDF1101", $"Unexpected end tag '{raw}'.", item.Offset);
                    insideScript = null;
                    continue;
                }
                if (++elements > options.MaxElements) throw new FactsPdfException("FPDF1002", "Element limit exceeded.", item.Offset);
                // In a colgroup, HTML closes the column group before a script, so the following col
                // would start a new column group; dropping the script would shift the columns.
                if (insideColgroup) throw new FactsPdfException("FPDF1101", $"{raw} cannot be inside colgroup.", item.Offset);
                insideScript = raw;
                shape.Dropped(tokens, raw);
                (sheet.dropped ??= []).Add((tokens.Count, raw, item));
                continue;
            }
            // A title inside svg is the svg's own element, not the document title.
            if (item.Value == "svg")
            {
                if (item.Kind == HtmlTokenKind.Start && !item.SelfClosing) svgDepth++;
                else if (item.Kind == HtmlTokenKind.End && svgDepth > 0) svgDepth--;
            }
            // meta is judged once, in head or body (a browser accepts it in both and renders neither); the reader
            // keeps metadata in body where the parser leaves it and fails an author display that would show it.
            if (item.Kind == HtmlTokenKind.Start && item.Value == "meta" && svgDepth == 0)
            {
                var declared = HtmlMeta.Validate(item);
                if (declared != HtmlMeta.Scheme.None) metaSchemes.Add(declared);
            }
            var appended = tokens.Count;
            var kept = shape.Add(tokens, item);
            // The end tags written out (the omitted ones the parser implies, then the token itself)
            // close elements in the early depth check as they do in the reader. The parser holds an
            // explicit </head> back until body content starts, but the early depth check closes head
            // there: it may only under-count the reader's depth, never exceed it.
            for (var k = appended; k < tokens.Count; k++)
                if (tokens[k] is { Kind: HtmlTokenKind.End } closing and not ImpliedHtmlToken) depth.Read(closing);
            if (!kept && item.Kind == HtmlTokenKind.End && item.Value == "head") depth.Read(item);
            if (item.Kind is HtmlTokenKind.Start or HtmlTokenKind.End && item.Value == "title" && svgDepth == 0)
            {
                insideTitle = item.Kind == HtmlTokenKind.Start && !item.SelfClosing;
                if (item.Kind == HtmlTokenKind.Start) { captureTitle = !titleSeen; titleSeen = true; }
                else captureTitle = false;
            }
            else if (item.Kind == HtmlTokenKind.Text && insideTitle && captureTitle)
                sheet.DocumentTitle = PdfDocumentMetadata.NormalizeHtmlTitle(HtmlTokens.Decode(item.Value));
            else if (item.Kind is HtmlTokenKind.Start or HtmlTokenKind.End && item.Value is "colgroup" or "thead" or "tbody" or "tfoot" or "tr" or "table")
                insideColgroup = item.Kind == HtmlTokenKind.Start && !item.SelfClosing && item.Value == "colgroup";
            if (item.Kind == HtmlTokenKind.End && item.Value == "style") ignoredStyle = false;
            if (item.Kind == HtmlTokenKind.StyleText && ignoredStyle) ignoredStyle = false;
            else if (item.Kind == HtmlTokenKind.StyleText)
            {
                sheet.budget.Characters(item.Value.Length, item.Offset);
                sheet.ParseRules(sheet.ParseSource(item.Value, item.Offset, declarationsOnly: false).Rules);
            }
            else if (item.Kind == HtmlTokenKind.Start)
            {
                if (++elements > options.MaxElements) throw new FactsPdfException("FPDF1002", "Element limit exceeded.", item.Offset);
                if (kept) depth.Read(item);
                if (item.Value == "style")
                {
                    ignoredStyle = sheet.ValidateStyleElement(item);
                    if (item is StyledHtmlToken styledSheet)
                    {
                        var css = styledSheet.Attributes!["style"];
                        sheet.budget.Characters(css.Length, item.Offset);
                        styledSheet.InlineDeclarations = sheet.CompileStyleAttribute(css, item.Value, item.StyleValueOffset, item.StyleOriginOffsets);
                        if (CouldShowElement(styledSheet.InlineDeclarations))
                            throw new FactsPdfException("FPDF1103", "A style element with a display other than none would print its CSS text, which is not supported.", item.Offset);
                    }
                }
                else
                {
                    // A stylesheet link applies the caller-supplied stylesheet here, in document order.
                    if (item.Value == "link") sheet.LinkStylesheet(item);
                    if (item is StyledHtmlToken styled)
                    {
                        var css = styled.Attributes!["style"];
                        sheet.budget.Characters(css.Length, item.Offset);
                        styled.InlineDeclarations = sheet.CompileStyleAttribute(css, item.Value, item.StyleValueOffset, item.StyleOriginOffsets);
                    }
                }
            }
        }
        // The first valid meta color-scheme decides (Chrome 158); an invalid one next to a dark one leaves
        // it unclear which the browser reads, so that combination fails.
        if (metaSchemes.Contains(HtmlMeta.Scheme.Dark) && metaSchemes.Contains(HtmlMeta.Scheme.Invalid))
            throw new FactsPdfException("FPDF1103", "An invalid meta color-scheme next to a dark one is not supported.", 0);
        sheet.metaDark = metaSchemes.Find(scheme => scheme is HtmlMeta.Scheme.Light or HtmlMeta.Scheme.Dark) == HtmlMeta.Scheme.Dark;
        if (templates > 0) throw new FactsPdfException("FPDF1101", "template element is not closed.", templateOffset);
        shape.Finish(tokens, html.Length);
        // Chrome evaluates page-area media features against the page area the @page size and margins leave
        // (the viewport vw and vh also resolve against). A first pass reads the writer's page; when its
        // @page rules change the area, the stylesheets are collected again against that area. The area the
        // second pass's @page rules leave must be the one its queries read: otherwise the page size depends
        // on the queries that read it, which fails.
        if (sheet.pageAreaMediaOffset >= 0)
        {
            var area = sheet.PageRules is { ChangesPageArea: true } rules ? PageArea(rules.Apply(options, null, geometryOnly: true)) : PageArea(options);
            if (mediaArea is null && sheet.PageRules is { ChangesPageArea: true })
            {
                ReturnPooled();
                tokens.Clear();
                return Collect(html, options, tokens, area, token);
            }
            if (mediaArea is { } used && !SameArea(used, area))
                throw new FactsPdfException("FPDF1204",
                    "The @page size or margins depend on media queries that read the page area (width, height, aspect-ratio, orientation); Chrome's result for such a cycle is not modelled.",
                    sheet.pageAreaMediaOffset);
            sheet.MediaAreaUsed = area;
        }
        sheet.FinalizeLayers();
        return sheet;
    }
    /// <summary>
    /// Whether a compiled style attribute sets <c>display</c> to something other than <c>none</c> (or to a
    /// <c>var()</c> that could): the one declaration that can make a metadata element a browser keeps hidden
    /// by default paint something. Every other declaration on such an element changes nothing.
    /// </summary>
    internal static bool CouldShowElement(InlineStyle inline)
    {
        if (inline.Declarations is not { } declarations) return false;
        foreach (var declaration in declarations)
            if (declaration.Property == CssProperty.Display && declaration.Value != "none"
                || declaration.Property == CssProperty.Pending && declaration.Name.Equals("display", StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }
    /// <summary>
    /// Compiles one style attribute. A page usually repeats the same few style texts (every cell
    /// of a table column), so a text compiled before is not tokenized, parsed and compiled again:
    /// its declarations are replayed with this attribute's offsets. Parsing and compiling depend
    /// only on the text (the syntax limits are per source, and without character references the
    /// page offset of every code unit is the value start plus a function of the text), so the
    /// replay produces the same declarations, charges the same declaration budget in the same
    /// order and fails at the same offsets. Values with character references keep their origin
    /// map and are always compiled. A table-part display value depends on the element too, so the
    /// replay checks it against this element before charging its declaration, where compiling
    /// would have rejected it.
    /// </summary>
    private InlineStyle CompileStyleAttribute(string css, string element, int valueOffset, int[]? originOffsets)
    {
        if (originOffsets is null && compiledStyles.TryGetValue(css, out var compiled))
        {
            var declarations = compiled.Declarations;
            if (declarations.Length == 0) return new InlineStyle(declarations, 0, 0);
            var shift = valueOffset - compiled.ValueOffset; var firstOrder = 0;
            for (var i = 0; i < declarations.Length; i++)
            {
                budget.Token.ThrowIfCancellationRequested();
                if (TablePartDisplay(declarations[i]) && TablePartDisplayError(declarations[i].Value, null, element) is { } displayError)
                    throw new FactsPdfException("FPDF1202", displayError, declarations[i].Offset + shift);
                var order = budget.Declaration(declarations[i].Offset + shift);
                if (i == 0) firstOrder = order;
            }
            return new InlineStyle(declarations, shift, firstOrder);
        }
        var warned = budget.Warnings?.Total ?? 0;
        var hints = budget.WillChangeInline;
        var nodes = ParseSource(css, valueOffset, declarationsOnly: true, originOffsets).Declarations;
        var output = CssSyntaxAdapter.CompileKnownDeclarations(nodes, budget, hostElement: element);
        // The hint is dropped from the declarations, so a text that holds one is not shared either.
        if (budget.WillChangeInline != hints) return new InlineStyle(output, 0, -1);
        // A text that produced non-strict warnings is compiled again for every element, so each
        // element's dropped declarations are reported at its own offsets.
        if (originOffsets is null && compiledStyles.Count < MaxCompiledStyles && css.Length <= MaxCompiledStyleLength
            && (budget.Warnings?.Total ?? 0) == warned)
            compiledStyles.Add(css, (output, valueOffset));
        return new InlineStyle(output, 0, 0);
    }
    /// <summary>
    /// The tokens <see cref="HtmlTokens.Read"/> produces for a page where tags and text alternate:
    /// one per <c>&lt;</c> plus one per text run (leading, or after a <c>&gt;</c> that another tag
    /// does not follow at once). Only a capacity hint: a <c>&gt;</c> inside a comment, an attribute
    /// value or a stylesheet over-counts by one.
    /// </summary>
    internal static long EstimateTokens(ReadOnlySpan<char> html)
    {
        if (html.IsEmpty) return 0;
        long count = html.Count('<') + (html[0] == '<' ? 0 : 1);
        for (var at = html.IndexOf('>'); at >= 0;)
        {
            if (at + 1 < html.Length && html[at + 1] != '<') count++;
            var next = html[(at + 1)..].IndexOf('>');
            at = next < 0 ? -1 : at + 1 + next;
        }
        return count;
    }
    // Whether the element is ignored. A style whose type is neither empty nor text/css is not a
    // stylesheet (HTML "update a style block"): browsers skip it, its media never matters, and it
    // is no error. Strict and non-strict conversion both ignore it without a warning. A style whose
    // media query list does not match when printing is not applied either.
    private bool ValidateStyleElement(HtmlToken token)
    {
        if (token.SelfClosing) throw new FactsPdfException("FPDF1101", "style requires an HTML end tag.", token.Offset);
        var ignored = token.Attributes!.TryGetValue("type", out var type) && !CssType(type);
        foreach (var (name, value) in token.Attributes!)
        {
            if (name == "type") continue;
            // Compiled (and validated) by Collect like any style attribute; a display that would show the
            // sheet's own text is refused there.
            if (name == "style") continue;
            if (name == "media")
            {
                if (!ignored && !MediaAttributeMatches(value, token.Offset)) ignored = true;
            }
            // dir="ltr" is accepted on every element, as in the document reader (R5ci).
            else if (!(name is "id" or "class" or "lang" or "title" || HtmlAttributeNames.Ignored(name) || HtmlGlobalAttributes.NoEffect(name)
                || name == "dir" && value.Equals("ltr", StringComparison.OrdinalIgnoreCase)))
                throw new FactsPdfException("FPDF1103", $"Attribute '{name}' is not supported on style.", token.Offset);
        }
        return ignored;
    }

    private static bool CssType(string type) => type.Length == 0 || type.Equals("text/css", StringComparison.OrdinalIgnoreCase);
    private CssSyntaxResult ParseSource(string css, int offset, bool declarationsOnly,
        IReadOnlyList<int>? originalOffsets = null)
    {
        // The standard tokenizer records malformed comments with original
        // UTF-16 spans, including decoded HTML style-attribute origins.
        try
        {
            var source = CssSourceText.Create(css, offset, syntaxLimits, originalOffsets);
            // A stylesheet's top-level qualified rules each compile at least one selector, so the
            // tokenizer fails a rule flood with the selector budget before tokenizing the rest; each
            // declaration of such a rule compiles at least one counted declaration, so a declaration
            // flood fails with the declaration budget the same way.
            var result = declarationsOnly
                ? CssSyntaxParser.ParseDeclarations(source, syntaxLimits)
                : CssSyntaxParser.ParseStylesheet(source, syntaxLimits with
                {
                    MaxQualifiedRules = budget.SelectorsLeft,
                    MaxDeclarations = budget.DeclarationsLeft,
                });
            // Non-strict mode keeps the tree CSS Syntax error recovery produced (the parser drops
            // exactly the declaration, rule or at-rule a browser drops) and reports each error.
            if (budget.Warnings is { } warnings)
                foreach (var diagnostic in result.Diagnostics) warnings.Add("FPDF1203", diagnostic.Message, diagnostic.Span.Start);
            else CssSyntaxAdapter.ThrowIfRecovered(result);
            return result;
        }
        catch (CssSyntaxLimitException error)
        {
            throw new FactsPdfException("FPDF1205", error.Message, error.Span.Start);
        }
    }

    private static void ValidateKeyframes(CssAtRuleNode at)
    {
        CssSyntaxComponent? name = null;
        var count = 0;
        for (var i = 0; i < at.Prelude.Count; i++)
            if (at.Prelude[i] is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace })
            { name ??= at.Prelude[i]; count++; }
        var validName = count == 1 && name is CssTokenComponent { Token: var token }
            && ((token.Kind == CssSyntaxTokenKind.String && token.Value.Length > 0)
                || (token.Kind == CssSyntaxTokenKind.Ident && token.Value.ToLowerInvariant()
                    is not ("none" or "inherit" or "initial" or "unset" or "revert" or "revert-layer" or "default")));
        if (at.Contents is null || !validName)
            throw new FactsPdfException("FPDF1204",
                "@keyframes needs one keyframes name and a block of keyframes.", at.Span.Start);
        for (var r = 0; r < at.Contents.Count; r++)
        {
            if (at.Contents[r] is not CssQualifiedRuleNode keyframe || !KeyframeSelector(keyframe.Prelude))
                throw new FactsPdfException("FPDF1204",
                    "@keyframes blocks contain only from, to or percentage keyframes.", at.Contents[r].Span.Start);
            for (var d = 0; d < keyframe.Contents.Count; d++)
                if (keyframe.Contents[d] is not CssDeclarationNode)
                    throw new FactsPdfException("FPDF1204",
                        "A keyframe contains only declarations.", keyframe.Contents[d].Span.Start);
        }
    }

    // from, to or a percentage from 0% to 100%, comma-separated.
    private static bool KeyframeSelector(IReadOnlyList<CssSyntaxComponent> prelude)
    {
        var expectSelector = true;
        for (var i = 0; i < prelude.Count; i++)
        {
            if (prelude[i] is not CssTokenComponent { Token: var token }) return false;
            if (token.Kind == CssSyntaxTokenKind.Whitespace) continue;
            if (expectSelector)
            {
                var ok = token.Kind switch
                {
                    CssSyntaxTokenKind.Ident => token.Value.ToLowerInvariant() is "from" or "to",
                    CssSyntaxTokenKind.Percentage => double.TryParse(token.Value,
                        System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture,
                        out var at) && at is >= 0 and <= 100,
                    _ => false
                };
                if (!ok) return false;
            }
            else if (token.Kind != CssSyntaxTokenKind.Comma) return false;
            expectSelector = !expectSelector;
        }
        return !expectSelector;
    }

    // A cascade layer: a name (empty for an anonymous layer) under its parent, with the layers declared
    // inside it in order of first appearance. Rank is the position of the layer's own declarations in
    // the final order (set by FinalizeLayers): a layer's sublayers rank below its own declarations and
    // every layer ranks below the unlayered declarations.
    private sealed class Layer(string name, Layer? parent)
    {
        internal string Name { get; } = name;
        internal Layer? Parent { get; } = parent;
        internal List<Layer> Children { get; } = [];
        internal int Rank { get; set; }
    }

    private Layer layerRoot => X.LayerRoot ??= new("", null);
    // The valid @keyframes rules by name (the last of a name wins), and the declarations of their 0% and
    // 100% keyframes compiled when an animation first shows one.
    private Dictionary<string, List<(Layer? Layer, CssAtRuleNode Rule)>> keyframes => X.KeyframesByName ??= new(StringComparer.Ordinal);
    private Dictionary<(string Name, int Offset), CssDeclaration[]> keyframeStates => X.KeyframeStates ??= [];
    private bool HasKeyframes => extras?.KeyframesByName is { Count: > 0 };
    private int layerCount;

    private Layer LayerAt(Layer? scope, string name)
    {
        var parent = scope ?? layerRoot;
        foreach (var child in parent.Children)
            if (child.Name.Length > 0 && string.Equals(child.Name, name, StringComparison.Ordinal)) return child;
        var created = new Layer(name, parent);
        parent.Children.Add(created);
        return created;
    }

    private Layer AnonymousLayer(Layer? scope)
    {
        var parent = scope ?? layerRoot;
        var created = new Layer("", parent);
        parent.Children.Add(created);
        return created;
    }

    // Layers rank in post order: the sublayers of a layer come before its own declarations, and
    // the layers of one level in the order they first appeared.
    private void FinalizeLayers()
    {
        if (extras?.LayerRoot is null) return;
        var next = 0;
        void Visit(Layer layer)
        {
            foreach (var child in layer.Children) Visit(child);
            layer.Rank = next++;
        }
        foreach (var layer in layerRoot.Children) Visit(layer);
        layerCount = next;
    }

    // Where a declaration of a layer sorts: normal declarations of a later layer win, and the unlayered
    // ones win over every layer; important declarations reverse that, so the earliest layer wins and an
    // unlayered important declaration loses to every layered one.
    private int LayerOrder(Layer? layer, bool important) => layer is null
        ? important ? int.MinValue : int.MaxValue
        : important ? layerCount - layer.Rank : layer.Rank;

    // A layer name: identifiers joined by dots, with no white space (CSS Cascade 5, <layer-name>).
    private static bool TryLayerName(CssSyntaxComponent[] prelude, ref int at, out string[] segments)
    {
        var parts = new List<string>();
        while (true)
        {
            if (at >= prelude.Length || prelude[at] is not CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } ident }) { segments = []; return false; }
            parts.Add(ident.Value);
            at++;
            if (at + 1 < prelude.Length && prelude[at] is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Delim, Value: "." } }
                && prelude[at + 1] is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Ident }) { at++; continue; }
            segments = [.. parts];
            return true;
        }
    }

    // Handles @layer: a statement names layers (creating them in order), a block puts its rules in
    // one layer, and a block without a name opens an anonymous layer. Returns false for a malformed
    // rule, which a browser drops whole.
    private bool TryLayerRule(CssAtRuleNode at, Layer? scope, out List<Layer> statement, out Layer? block)
    {
        statement = [];
        block = null;
        var prelude = at.Prelude.Where(x => x is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }).ToArray();
        var i = 0;
        if (at.Contents is null)
        {
            // @layer a, b.c;
            while (true)
            {
                if (!TryLayerName(prelude, ref i, out var segments)) return false;
                var layer = scope;
                foreach (var segment in segments) layer = LayerAt(layer, segment);
                statement.Add(layer!);
                if (i == prelude.Length) return true;
                if (prelude[i] is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Comma }) return false;
                i++;
            }
        }
        if (prelude.Length == 0) { block = AnonymousLayer(scope); return true; }
        if (!TryLayerName(prelude, ref i, out var name) || i != prelude.Length) return false;
        var target = scope;
        foreach (var segment in name) target = LayerAt(target, segment);
        block = target;
        return true;
    }

    private void RegisterKeyframes(CssAtRuleNode at, Layer? layer)
    {
        var name = at.Prelude.First(x => x is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) as CssTokenComponent;
        var key = name!.Token.Value;
        if (!keyframes.TryGetValue(key, out var rules)) keyframes.Add(key, rules = []);
        rules.Add((layer, at));
    }

    // The keyframes rule of a name that wins the cascade: those of a later layer (the unlayered ones last)
    // win, and among rules of one layer the last written.
    private CssAtRuleNode Keyframes(string name)
    {
        (Layer? Layer, CssAtRuleNode Rule) best = default!;
        var order = int.MinValue;
        foreach (var candidate in keyframes[name])
        {
            var candidateOrder = LayerOrder(candidate.Layer, false);
            if (candidateOrder >= order) { best = candidate; order = candidateOrder; }
        }
        return best.Rule!;
    }

    // The offsets a keyframe selector names: from and to are 0% and 100%.
    private static List<double> KeyframeOffsets(IReadOnlyList<CssSyntaxComponent> prelude)
    {
        var offsets = new List<double>();
        foreach (var item in prelude)
        {
            if (item is not CssTokenComponent { Token: var token }) continue;
            if (token.Kind == CssSyntaxTokenKind.Ident) offsets.Add(token.Value.Equals("from", StringComparison.OrdinalIgnoreCase) ? 0 : 100);
            else if (token.Kind == CssSyntaxTokenKind.Percentage
                && double.TryParse(token.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var percent))
                offsets.Add(percent);
        }
        return offsets;
    }

    // The declarations of the keyframes at one offset (0 or 100), in the order they are written, as the
    // animations origin lays them over the cascade. !important declarations in a keyframe are invalid, and
    // the animation and transition properties are not animated. A value that is the identity transform
    // changes nothing and is skipped; any other value the renderer cannot honour fails like the same
    // declaration in a style rule.
    private CssDeclaration[] KeyframeState(string name, int offset, string element)
    {
        if (keyframeStates.TryGetValue((name, offset), out var cached)) return cached;
        var nodes = new List<CssDeclarationNode>();
        foreach (var content in Keyframes(name).Contents!)
        {
            if (content is not CssQualifiedRuleNode rule || !KeyframeOffsets(rule.Prelude).Contains(offset)) continue;
            foreach (var item in rule.Contents)
            {
                if (item is not CssDeclarationNode declaration || declaration.Important) continue;
                var property = declaration.Name.ToLowerInvariant();
                if (property.StartsWith("animation", StringComparison.Ordinal) || property.StartsWith("-webkit-animation", StringComparison.Ordinal)
                    || property.StartsWith("transition", StringComparison.Ordinal) || property.StartsWith("-webkit-transition", StringComparison.Ordinal)
                    || CssTransforms.IsIdentity(property, declaration.Values)) continue;
                nodes.Add(declaration);
            }
        }
        CssDeclaration[] compiled;
        try { compiled = CssSyntaxAdapter.CompileKnownDeclarations(nodes, budget, hostElement: element, fixedOrder: 1, recover: false); }
        catch (FactsPdfException error) when (error.Code != "FPDF1205")
        {
            var reason = error.Message.StartsWith(error.Code + ": ", StringComparison.Ordinal) ? error.Message[(error.Code.Length + 2)..] : error.Message;
            throw new FactsPdfException(error.Code, $"@keyframes {name} at {(offset == 0 ? "from" : "to")}, shown by the animation at print time: {reason}", error.SourceOffset);
        }
        if (compiled.Any(d => d.Property is CssProperty.Pending or CssProperty.Custom))
            throw new FactsPdfException("FPDF1202", $"@keyframes {name} uses var() or math in a keyframe the animation shows; write the value out.", Keyframes(name).Span.Start);
        keyframeStates[(name, offset)] = compiled;
        return compiled;
    }

    // The keyframe declarations the element's animations show at time zero, in animation order (a later
    // animation overrides an earlier one for the same property).
    private List<CssDeclaration>? AnimationState(string element)
    {
        string Value(CssProperty property, string initial)
        {
            if (X.Animation[(int)property - (int)CssProperty.AnimationName] is not { } winner) return initial;
            var value = winner.Declaration.Value;
            if (value is "initial" or "unset" or "revert" or "revert-layer") return initial;
            if (value == "inherit")
                throw new FactsPdfException("FPDF1202", "inherit for an animation property is not supported: animations apply to the element itself.", winner.Declaration.Offset);
            return value;
        }
        var names = CssAnimations.Split(Value(CssProperty.AnimationName, "none"));
        var durations = CssAnimations.Split(Value(CssProperty.AnimationDuration, "0s"));
        var delays = CssAnimations.Split(Value(CssProperty.AnimationDelay, "0s"));
        var counts = CssAnimations.Split(Value(CssProperty.AnimationIterationCount, "1"));
        var directions = CssAnimations.Split(Value(CssProperty.AnimationDirection, "normal"));
        var fills = CssAnimations.Split(Value(CssProperty.AnimationFillMode, "none"));
        var easings = CssAnimations.Split(Value(CssProperty.AnimationTimingFunction, "ease"));
        List<CssDeclaration>? result = null;
        for (var i = 0; i < names.Length; i++)
        {
            var name = names[i];
            if (name == "none" || !keyframes.ContainsKey(name)) continue;
            var outcome = CssAnimations.StateAtZero(CssAnimations.Layer(durations, i), CssAnimations.Layer(delays, i), CssAnimations.Layer(counts, i),
                CssAnimations.Layer(directions, i), CssAnimations.Layer(fills, i), CssAnimations.Layer(easings, i));
            if (outcome == CssAnimations.Outcome.None) continue;
            if (outcome == CssAnimations.Outcome.Interpolated)
                throw new FactsPdfException("FPDF1202",
                    $"The animation {name} would print a state between its keyframes (a delay or iteration count that ends inside an iteration, or a step easing that jumps at the start): only the first and last keyframe states are supported.",
                    Keyframes(name).Span.Start);
            (result ??= []).AddRange(KeyframeState(name, outcome == CssAnimations.Outcome.From ? 0 : 100, element));
        }
        return result;
    }

    // The @namespace declarations of the style sheet being parsed, and whether one may still be written: it
    // must come before every rule except @charset, @import, @layer statements and other @namespace rules.
    private CssNamespaces? namespaces;
    private bool namespacesOpen;

    private void ParseRules(IReadOnlyList<CssRuleNode> rules)
        => ParseSheet(rules, layer: null, chain: null);

    // An invalid or late @namespace rule is dropped by a browser (FPDF1204 in strict mode).
    private void DeclareNamespace(CssAtRuleNode at)
    {
        if (CssNamespaces.TryDeclare(at, namespacesOpen, namespaces ??= new())) return;
        var error = new FactsPdfException("FPDF1204",
            "@namespace must precede every rule but @charset, @import and @layer statements, take an optional prefix and one URL or string, and end with a semicolon.", at.Span.Start);
        if (budget.Warnings is { } warnings) { warnings.Add(error); return; }
        throw error;
    }

    private void ParseItem(CssSyntaxContent item, CssSelector[]? parents, Layer? layer)
    {
        if (item is CssAtRuleNode at) ParseAtRule(at, parents, layer);
        else if (item is CssQualifiedRuleNode qualified) ParseStyleRule(qualified, parents, layer);
        else throw new FactsPdfException("FPDF1203", "Unsupported CSS rule syntax.", item.Span.Start);
    }

    // The rules of a stylesheet or of a conditional group rule (parents null), or the contents of a style
    // rule or of a group rule nested in one (parents: the selectors of the enclosing style rule, which the
    // declarations in the block apply to and the nested rules extend). Declarations a style rule holds
    // after a nested rule apply at their own position in the cascade, as the Nesting specification says.
    private void ParseBlock(IReadOnlyList<CssSyntaxContent> contents, CssSelector[]? parents, Layer? layer)
    {
        List<CssDeclarationNode>? declarations = null;
        foreach (var item in contents)
        {
            budget.Token.ThrowIfCancellationRequested();
            if (item is CssDeclarationNode declaration)
            {
                if (parents is null)
                    throw new FactsPdfException("FPDF1204",
                        "Nested media, other at-rules and loose declarations are unsupported.", item.Span.Start);
                (declarations ??= []).Add(declaration);
                continue;
            }
            if (declarations is { Count: > 0 }) { AddStyleRule(parents!, declarations, layer); declarations = null; }
            ParseItem(item, parents, layer);
        }
        if (declarations is { Count: > 0 }) AddStyleRule(parents!, declarations, layer);
    }

    private void ParseAtRule(CssAtRuleNode at, CssSelector[]? parents, Layer? layer)
    {
        var nested = parents is not null;
        // Inside a conditional block whose condition could not be decided (see undecidedScope) only style
        // rules and further conditional blocks are carried: anything else would act without an element.
        if (undecidedScope is { } undecided && !at.Name.Equals("media", StringComparison.OrdinalIgnoreCase)
            && !at.Name.Equals("supports", StringComparison.OrdinalIgnoreCase))
            throw undecided;
        // @charset "...": a style element's text is already decoded, and a browser's parser drops the
        // rule wherever it stands, so it changes nothing.
        if (at.Name.Equals("charset", StringComparison.OrdinalIgnoreCase) && at.Contents is null && !nested
            && at.Prelude.Count(x => x is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) == 1
            && at.Prelude.Any(x => x is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.String }))
            return;
        // Keyframes only drive on-screen animations; a written PDF page shows none of them,
        // so a well-formed @keyframes block is validated and dropped.
        if (at.Name.Equals("keyframes", StringComparison.OrdinalIgnoreCase)
            || at.Name.Equals("-webkit-keyframes", StringComparison.OrdinalIgnoreCase))
        {
            // A malformed @keyframes rule (or keyframe) is dropped by a browser; every
            // keyframe is dropped here anyway, so the page is the same either way.
            try { ValidateKeyframes(at); RegisterKeyframes(at, layer); }
            catch (FactsPdfException error) when (budget.Warnings is { } warnings) { warnings.Add(error); }
            return;
        }
        // @counter-style with one symbol and suffix: the custom name becomes that marker text in list-style.
        if (at.Name.Equals("counter-style", StringComparison.OrdinalIgnoreCase) && !nested && at.Contents is not null)
        {
            RegisterCounterStyle(at);
            return;
        }
        // @property registers a custom property's initial-value (and syntax/inherits descriptors).
        if (at.Name.Equals("property", StringComparison.OrdinalIgnoreCase) && !nested && at.Contents is not null)
        {
            RegisterProperty(at);
            return;
        }
        // @scope: inner rules only match descendants of the scope-start root. The scope root is
        // prepended as an ancestor compound when each inner selector is compiled.
        if (at.Name.Equals("scope", StringComparison.OrdinalIgnoreCase) && !nested && at.Contents is not null)
        {
            ParseScopeRule(at, layer);
            return;
        }
        // An unknown at-rule, and @media without a block, are invalid: a browser drops
        // the whole at-rule (to its semicolon or with its block).
        var isMedia = at.Name.Equals("media", StringComparison.OrdinalIgnoreCase);
        var isSupports = at.Name.Equals("supports", StringComparison.OrdinalIgnoreCase);
        if (budget.Warnings is { } dropped && (CssSpecValidity.UnknownAtRule(at.Name)
            || (isMedia || isSupports) && at.Contents is null))
        {
            dropped.Add(nested ? "FPDF1203" : "FPDF1204", nested ? "Nested CSS rules are not supported by the PDF renderer." : "Only block-form @media and @supports rules are supported.", at.Span.Start);
            return;
        }
        // A web font face: matched by font-family like a registered family (which it hides), its
        // source loaded from a caller-bound resource, a data: URL or local() on first use.
        if (at.Name.Equals("font-face", StringComparison.OrdinalIgnoreCase) && !nested)
        {
            try
            {
                if (CssFontFace.Parse(at, budget.Warnings) is { } face) (fontFaceRules ??= []).Add(face);
            }
            catch (FactsPdfException error) when (budget.Warnings is { } warnings && error.Code == "FPDF1204") { warnings.Add(error); }
            return;
        }
        // Paged-media page context: size, margins and the six top/bottom margin boxes.
        if (at.Name.Equals("page", StringComparison.OrdinalIgnoreCase) && !nested)
        {
            (PageRules ??= new() { Substitute = PageSubstitute, ResolveFamily = PageFamily }).Add(at, budget);
            return;
        }
        if (at.Name.Equals("layer", StringComparison.OrdinalIgnoreCase))
        {
            if (!TryLayerRule(at, layer, out _, out var inner))
            {
                var error = new FactsPdfException("FPDF1204", "@layer takes a layer name (identifiers joined by dots), a comma-separated list of names, or a block.", at.Span.Start);
                if (budget.Warnings is { } warnings) { warnings.Add(error); return; }
                throw error;
            }
            if (inner is not null) ParseBlock(at.Contents!, parents, inner);
            return;
        }
        // @container: no element is ever a size container (container-type is always normal), so a size
        // query finds no query container and never holds, for any element, as in Chrome.
        if (at.Name.Equals("container", StringComparison.OrdinalIgnoreCase) && at.Contents is not null)
        {
            ContainerRule(at, nested);
            return;
        }
        // Conditional group rules: @media evaluated as Chrome evaluates it when printing, and @supports
        // against Chrome's grammar (see CssMediaQueries and CssSupports). A block whose condition does
        // not hold is ignored whole, as a browser ignores it; a matching block reuses the exact same
        // selector, declaration, cascade and resource budgets as top-level CSS, and the rules nest in
        // one another and in style rules.
        if (!(isMedia || isSupports) || at.Contents is null)
        {
            var reason = at.Name.Equals("container", StringComparison.OrdinalIgnoreCase)
                ? "An @container rule needs a block."
                : at.Name.Equals("import", StringComparison.OrdinalIgnoreCase)
                    ? "@import is supported only at the top of a stylesheet, before every other rule."
                    : null;
            if (nested)
                throw new FactsPdfException("FPDF1203", reason ?? "Nested CSS rules are not supported by the PDF renderer.", at.Span.Start);
            throw new FactsPdfException("FPDF1204", reason ?? "Only block-form @media and @supports rules are supported.", at.Span.Start);
        }
        bool matches;
        var outerScope = undecidedScope;
        try { matches = isMedia ? MediaMatches(at.Prelude, at.Span.Start) : SupportsMatches(at.Prelude, at.Span.Start) == true; }
        // Non-strict mode: a block whose condition depends on a value that is not modelled is carried as if
        // it held, and every style rule in it fails on an element it selects (Rule.Refused). A block of
        // rules that select no element prints the same whether its condition holds or not.
        catch (FactsPdfException error) when (error.Code == "FPDF1204" && budget.Warnings is not null && !nested)
        {
            undecidedScope ??= error;
            matches = true;
        }
        if (!matches) return;
        try { ParseConditionalBlock(at, parents, layer, nested); }
        finally { undecidedScope = outerScope; }
    }

    // A declaration that is valid CSS the renderer does not implement, on an element that is drawn: fails,
    // or with PdfOptions.SkipUnsupported is left out and reported, and the page may differ from a browser's.
    private void Refuse(FactsPdfException error)
    {
        if (!options.SkipUnsupported) throw error;
        budget.Warnings!.Add(error, skipped: true);
        // Once per rule, however many elements it selects.
        if (refusedTogether is not null && refusedTogether.Remove(error, out var others))
            foreach (var other in others) budget.Warnings.Add(other, skipped: true);
    }

    // The other declarations a style rule left out with the one it is known by (Rule.Refused).
    private Dictionary<FactsPdfException, FactsPdfException[]>? refusedTogether;
    // The innermost failure of an enclosing conditional block whose condition could not be decided.
    private FactsPdfException? undecidedScope;
    /// <summary>Set by the reader, in non-strict mode, while the element it computes lies inside a display:none
    /// element: nothing there is drawn, so its declarations are neither applied nor checked, and a rule with a
    /// declaration the renderer does not implement may select it.</summary>
    internal bool InHiddenSubtree { get; set; }

    private void ParseConditionalBlock(CssAtRuleNode at, CssSelector[]? parents, Layer? layer, bool nested)
    {
        var contents = WithoutUnknownAtRules(at.Contents!, "Nested media, other at-rules and loose declarations are unsupported.", "FPDF1204", at.Span.Start);
        // A conditional block may carry @keyframes, which is validated and dropped, @page, which compiles
        // like a top-level one, and nested @media, @supports, @container and @layer.
        if (!nested && contents.Any(x => x is not CssQualifiedRuleNode && !(x is CssAtRuleNode inner
                && (inner.Name.Equals("keyframes", StringComparison.OrdinalIgnoreCase)
                    || inner.Name.Equals("-webkit-keyframes", StringComparison.OrdinalIgnoreCase)
                    || inner.Name.Equals("page", StringComparison.OrdinalIgnoreCase)
                    || inner.Name.Equals("font-face", StringComparison.OrdinalIgnoreCase)
                    || inner.Name.Equals("media", StringComparison.OrdinalIgnoreCase)
                    || inner.Name.Equals("supports", StringComparison.OrdinalIgnoreCase)
                    || inner.Name.Equals("container", StringComparison.OrdinalIgnoreCase)
                    || inner.Name.Equals("layer", StringComparison.OrdinalIgnoreCase)))))
            throw new FactsPdfException("FPDF1204",
                "Nested media, other at-rules and loose declarations are unsupported.", at.Span.Start);
        ParseBlock(contents, parents, layer);
    }

    // A minimal @counter-style: one cyclic or fixed symbol with an optional suffix (default ". ").
    private void RegisterCounterStyle(CssAtRuleNode at)
    {
        string? styleName = null;
        foreach (var component in at.Prelude)
        {
            if (component is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) continue;
            if (styleName is null && component is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } ident })
            {
                styleName = ident.Value;
                continue;
            }
            throw new FactsPdfException("FPDF1204", "@counter-style takes one custom-ident name.", at.Span.Start);
        }
        if (styleName is null) throw new FactsPdfException("FPDF1204", "@counter-style takes one custom-ident name.", at.Span.Start);
        string? symbol = null, suffix = ". ", system = null;
        foreach (var item in at.Contents!)
        {
            if (item is not CssDeclarationNode declaration)
                throw new FactsPdfException("FPDF1204", "@counter-style holds descriptors, not rules.", item.Span.Start);
            var values = new List<CssSyntaxComponent>();
            foreach (var component in declaration.Values)
                if (component is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) values.Add(component);
            switch (declaration.Name.ToLowerInvariant())
            {
                case "system":
                    if (values.Count == 1 && values[0] is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } sys })
                    {
                        system = sys.Value.ToLowerInvariant();
                        break;
                    }
                    throw new FactsPdfException("FPDF1201", "@counter-style system must be cyclic or fixed.", declaration.Span.Start);
                case "symbols":
                    if (values.Count == 1 && values[0] is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.String } sym })
                    {
                        symbol = sym.Value;
                        break;
                    }
                    throw new FactsPdfException("FPDF1201", "@counter-style supports one string symbol.", declaration.Span.Start);
                case "suffix":
                    if (values.Count == 1 && values[0] is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.String } suf })
                    {
                        suffix = suf.Value;
                        break;
                    }
                    throw new FactsPdfException("FPDF1201", "@counter-style suffix must be one string.", declaration.Span.Start);
                default:
                    throw new FactsPdfException("FPDF1201", "@counter-style descriptor is not supported.", declaration.Span.Start);
            }
        }
        if (system is not ("cyclic" or "fixed"))
            throw new FactsPdfException("FPDF1201", "@counter-style supports only cyclic or fixed systems.", at.Span.Start);
        if (symbol is null) throw new FactsPdfException("FPDF1201", "@counter-style needs one string symbol.", at.Span.Start);
        (budget.CounterStyles ??= new(StringComparer.Ordinal))[styleName] = symbol + suffix;
    }

    // A minimal @property: syntax, inherits and initial-value. The initial value is used by var()
    // when the custom property is not declared on the element or an ancestor.
    private void RegisterProperty(CssAtRuleNode at)
    {
        string? propertyName = null;
        foreach (var component in at.Prelude)
        {
            if (component is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) continue;
            if (propertyName is null && component is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } ident }
                && ident.Value.StartsWith("--", StringComparison.Ordinal))
            {
                propertyName = ident.Value;
                continue;
            }
            throw new FactsPdfException("FPDF1204", "@property takes one custom property name.", at.Span.Start);
        }
        if (propertyName is null) throw new FactsPdfException("FPDF1204", "@property takes one custom property name.", at.Span.Start);
        CssVariableValue? initial = null;
        var sawSyntax = false;
        foreach (var item in at.Contents!)
        {
            if (item is not CssDeclarationNode declaration)
                throw new FactsPdfException("FPDF1204", "@property holds descriptors, not rules.", item.Span.Start);
            var values = new List<CssSyntaxComponent>();
            foreach (var component in declaration.Values)
                if (component is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) values.Add(component);
            switch (declaration.Name.ToLowerInvariant())
            {
                case "syntax":
                    if (values.Count != 1 || values[0] is not CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.String } })
                        throw new FactsPdfException("FPDF1201", "@property syntax must be one string.", declaration.Span.Start);
                    sawSyntax = true;
                    break;
                case "inherits":
                    if (values.Count != 1 || values[0] is not CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } inherits }
                        || inherits.Value.ToLowerInvariant() is not ("true" or "false"))
                        throw new FactsPdfException("FPDF1201", "@property inherits must be true or false.", declaration.Span.Start);
                    break;
                case "initial-value":
                    var raw = declaration.Values.ToArray();
                    initial = new CssVariableValue(raw, CssVariables.CountNodes(raw, out var depth), depth, 0);
                    break;
                default:
                    throw new FactsPdfException("FPDF1201", "@property descriptor is not supported.", declaration.Span.Start);
            }
        }
        if (!sawSyntax || initial is null)
            throw new FactsPdfException("FPDF1201", "@property needs syntax and initial-value.", at.Span.Start);
        (budget.RegisteredInitials ??= new(StringComparer.Ordinal))[propertyName] = initial;
    }

    // Active @scope roots while its block is parsed; null outside @scope. Inner selectors gain the
    // scope root as an ancestor compound, so they match only inside the root's subtree.
    private CssSelector[]? scopeRoots;

    private void ParseScopeRule(CssAtRuleNode at, Layer? layer)
    {
        var prelude = new List<CssSyntaxComponent>();
        foreach (var component in at.Prelude)
            if (component is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }) prelude.Add(component);
        if (prelude.Count != 1 || prelude[0] is not CssBlockComponent { Opening: CssSyntaxTokenKind.OpenParen } start)
            throw new FactsPdfException("FPDF1204", "@scope supports one parenthesized scope-start selector without a to() limit.", at.Span.Start);
        var roots = CssSyntaxAdapter.CompileSelectors(start.Values, budget, at.Span.Start, nested: false, namespaces);
        if (roots.Length == 0) throw new FactsPdfException("FPDF1204", "@scope needs a scope-start selector.", at.Span.Start);
        foreach (var root in roots)
            if (root.PseudoElement != CssPseudoElement.None)
                throw new FactsPdfException("FPDF1204", "@scope scope-start selectors cannot end in a pseudo-element.", at.Span.Start);
        var previous = scopeRoots;
        scopeRoots = roots;
        try { ParseBlock(at.Contents!, null, layer); }
        finally { scopeRoots = previous; }
    }

    private static CssSelector[] ApplyScope(CssSelector[] inner, CssSelector[] roots, int offset)
    {
        var result = new List<CssSelector>(inner.Length * roots.Length);
        foreach (var scoped in inner)
            foreach (var root in roots)
            {
                var parts = new CssCompound[root.Parts.Length + scoped.Parts.Length];
                Array.Copy(root.Parts, 0, parts, 0, root.Parts.Length);
                var first = scoped.Parts[0];
                parts[root.Parts.Length] = first with
                {
                    Combinator = first.Combinator == CssCombinator.Child ? CssCombinator.Child : CssCombinator.Descendant
                };
                for (var i = 1; i < scoped.Parts.Length; i++) parts[root.Parts.Length + i] = scoped.Parts[i];
                result.Add(new CssSelector(parts, offset, scoped.PseudoElement));
            }
        return result.ToArray();
    }

    // An @container block. Every element's container-type is normal: it is a style container but no
    // size container, so a size query (width, height, inline-size, block-size, aspect-ratio,
    // orientation, with or without a container name) finds no query container and never holds; the
    // block is validated and dropped, as Chrome applies none of it. A style() query reads the custom
    // properties of the nearest ancestor and a scroll-state() query a scroller's state, neither of
    // which is evaluated, so either fails; so does a block that declares cascade layers, keyframes or
    // other at-rules whose effect would not depend on the query (layer order, animation names).
    private void ContainerRule(CssAtRuleNode at, bool nested)
    {
        var code = nested ? "FPDF1203" : "FPDF1204";
        if (ContainerQueryFunction(at.Prelude) is { } function)
            throw new FactsPdfException(code, $"@container {function}() queries are not supported; only size queries, which never match because no element is a size container.", at.Span.Start);
        if (!ContainerPrelude(at.Prelude))
        {
            // A malformed prelude makes a browser drop the whole rule.
            var malformed = new FactsPdfException(code, "Malformed @container prelude: expected an optional container name and a container condition.", at.Span.Start);
            if (budget.Warnings is not { } warnings) throw malformed;
            warnings.Add(malformed);
            return;
        }
        if (ContainerContentsUnsupported(at.Contents!) is { } inner)
            throw new FactsPdfException(code, $"@{inner} inside @container is not supported.", at.Span.Start);
    }

    // The name of a style() or scroll-state() function anywhere in a container prelude, or null.
    private static string? ContainerQueryFunction(IReadOnlyList<CssSyntaxComponent> components)
    {
        foreach (var component in components)
        {
            if (component is CssFunctionComponent function)
            {
                if (function.Name.Equals("style", StringComparison.OrdinalIgnoreCase)) return "style";
                if (function.Name.Equals("scroll-state", StringComparison.OrdinalIgnoreCase)) return "scroll-state";
                if (ContainerQueryFunction(function.Values) is { } found) return found;
            }
            else if (component is CssBlockComponent block && ContainerQueryFunction(block.Values) is { } found) return found;
        }
        return null;
    }

    // The @container prelude grammar: an optional container name (an identifier other than none, and,
    // or and not), then a condition: [not] query, or queries joined by only and or only or, where a
    // query is a parenthesized block or a function.
    private static bool ContainerPrelude(IReadOnlyList<CssSyntaxComponent> prelude)
    {
        var items = WithoutWhitespace(prelude);
        var i = 0;
        static bool Ident(CssSyntaxComponent item, string? lower = null) => item is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Ident } token
            && (lower is null || token.Token.Value.Equals(lower, StringComparison.OrdinalIgnoreCase));
        static bool Query(CssSyntaxComponent item) => item is CssBlockComponent { Opening: CssSyntaxTokenKind.OpenParen } or CssFunctionComponent;
        if (i < items.Length && Ident(items[i]) && !Ident(items[i], "not") && !Ident(items[i], "and") && !Ident(items[i], "or"))
        {
            if (Ident(items[i], "none")) return false;
            i++;
        }
        if (i == items.Length) return false;
        if (Ident(items[i], "not")) return i + 2 == items.Length && Query(items[i + 1]);
        if (!Query(items[i++])) return false;
        string? joiner = null;
        while (i < items.Length)
        {
            if (!(Ident(items[i], "and") || Ident(items[i], "or"))) return false;
            var word = ((CssTokenComponent)items[i]).Token.Value.ToLowerInvariant();
            if (joiner is not null && joiner != word) return false;
            joiner = word;
            if (++i == items.Length || !Query(items[i++])) return false;
        }
        return true;
    }

    // The first at-rule in an @container block (or the blocks nested in it) other than @media,
    // @supports and @container, or null.
    private static string? ContainerContentsUnsupported(IReadOnlyList<CssSyntaxContent> contents)
    {
        foreach (var item in contents)
        {
            switch (item)
            {
                case CssAtRuleNode inner when inner.Name.Equals("media", StringComparison.OrdinalIgnoreCase)
                    || inner.Name.Equals("supports", StringComparison.OrdinalIgnoreCase)
                    || inner.Name.Equals("container", StringComparison.OrdinalIgnoreCase):
                    if (inner.Contents is not null && ContainerContentsUnsupported(inner.Contents) is { } deeper) return deeper;
                    break;
                case CssAtRuleNode other:
                    return other.Name;
                case CssQualifiedRuleNode rule:
                    if (ContainerContentsUnsupported(rule.Contents) is { } nestedRule) return nestedRule;
                    break;
            }
        }
        return null;
    }

    // ---- Media queries, @supports, @import and stylesheet links ----

    // Where the first media query that read the page area was written, or -1.
    private int pageAreaMediaOffset = -1;

    /// <summary>Whether a media query read the page area (width, height, aspect-ratio or orientation).</summary>
    internal bool UsesPageAreaMedia => pageAreaMediaOffset >= 0;

    private static readonly char[] HtmlSpace = [' ', '\t', '\n', '\f', '\r'];

    // The page area media queries read: the one the @page rules leave when a first pass found that they
    // change it (see Collect), else the writer's, which Chrome's print viewport is (see Viewport()).
    private (double Width, double Height) MediaPageArea() => mediaAreaOverride ?? PageArea(options);
    private (double Width, double Height)? mediaAreaOverride;

    /// <summary>The page area (points) the media queries read when one read it, else null: the page that
    /// layout prints on must leave the same area.</summary>
    internal (double Width, double Height)? MediaAreaUsed { get; private set; }

    private static (double Width, double Height) PageArea(PdfOptions page) => (page.ContentWidth, page.ContentHeight);

    /// <summary>Whether two page areas agree within the page geometry tolerance.</summary>
    internal static bool SameArea((double Width, double Height) a, (double Width, double Height) b)
        => Math.Abs(a.Width - b.Width) <= 0.001 && Math.Abs(a.Height - b.Height) <= 0.001;

    // Whether a media query list matches when printing. A malformed query is "not all": strict mode
    // fails, non-strict mode warns and lets the other queries decide.
    private bool MediaMatches(IReadOnlyList<CssSyntaxComponent> prelude, int offset)
    {
        budget.Token.ThrowIfCancellationRequested();
        var outcome = CssMediaQueries.Evaluate(prelude, MediaPageArea, offset);
        if (outcome.UsesPageArea && pageAreaMediaOffset < 0) pageAreaMediaOffset = offset;
        if (outcome.Invalid is { } message)
        {
            var error = new FactsPdfException("FPDF1204", "Malformed media query: " + message, offset);
            if (budget.Warnings is not { } warnings) throw error;
            warnings.Add(error);
        }
        return outcome.Matches;
    }

    // The media attribute of a style element or stylesheet link. The common values skip parsing.
    private bool MediaAttributeMatches(string value, int offset)
    {
        var trimmed = value.AsSpan().Trim(HtmlSpace);
        if (trimmed.IsEmpty || trimmed.Equals("all", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("print", StringComparison.OrdinalIgnoreCase))
            return true;
        budget.Characters(value.Length, offset);
        IReadOnlyList<CssSyntaxComponent>? prelude = null;
        // Braces and semicolons cannot be part of a media query list; the value is parsed as the
        // prelude of an @media rule.
        if (value.AsSpan().IndexOfAny("{};") < 0)
        {
            try
            {
                var source = CssSourceText.Create("@media " + value + "{}", offset, syntaxLimits);
                var result = CssSyntaxParser.ParseStylesheet(source, syntaxLimits);
                if (result.Diagnostics.Count == 0 && result.Rules is [CssAtRuleNode { Contents: not null } rule]) prelude = rule.Prelude;
            }
            catch (CssSyntaxLimitException error) { throw new FactsPdfException("FPDF1205", error.Message, offset); }
        }
        if (prelude is null)
        {
            var error = new FactsPdfException("FPDF1204", "Malformed media query in the media attribute.", offset);
            if (budget.Warnings is not { } warnings) throw error;
            warnings.Add(error);
            return false;
        }
        return MediaMatches(prelude, offset);
    }

    // Whether an @supports condition holds; null for a malformed condition, which a browser drops with
    // its rule (strict mode fails instead).
    private bool? SupportsMatches(IReadOnlyList<CssSyntaxComponent> prelude, int offset)
    {
        budget.Token.ThrowIfCancellationRequested();
        try { return CssSupports.Evaluate(prelude, SupportsDeclaration, SupportsSelector, offset); }
        catch (CssSupports.MalformedException malformed)
        {
            var error = new FactsPdfException("FPDF1204", "Malformed @supports condition: " + malformed.Message, offset);
            if (budget.Warnings is not { } warnings) throw error;
            warnings.Add(error);
            return null;
        }
    }

    // Chrome's answer to a declaration test, or null when FactsPDF cannot know it (see CssSupports).
    private bool? SupportsDeclaration(CssDeclarationNode node)
    {
        if (CssVariables.IsCustomPropertyName(node.Name)) return !CssSpecValidity.HasInvalidTokens(node.Values);
        var lower = node.Name.ToLowerInvariant();
        if (CssSpecValidity.InvalidDeclaration(node.Name, CssSyntaxAdapter.CanonicalName(lower), node.Values)) return false;
        // A value holding var() is valid when parsed, whatever it substitutes to.
        if (CssVariables.ContainsVar(node.Values)) return true;
        try
        {
            CssSyntaxAdapter.CompileKnownDeclarations([node], budget, recover: false);
            return true;
        }
        catch (FactsPdfException error) when (error.Code is "FPDF1201" or "FPDF1202" or "FPDF1203") { return null; }
    }

    // Chrome's answer to selector(), or null when FactsPDF cannot know it.
    private bool? SupportsSelector(IReadOnlyList<CssSyntaxComponent> selector, int offset)
    {
        try
        {
            CssSyntaxAdapter.CompileSelectors(selector, budget, offset);
            return true;
        }
        // An invalid selector list is false in Chrome; a valid one FactsPDF does not match is unknown.
        catch (FactsPdfException error) when (error.Code == "FPDF1203") { return CssSelectorParser.IsInvalid(error) ? false : null; }
    }

    // A stylesheet's top-level rules: @import rules first (after @charset and @layer statements), then
    // the rest. chain holds the stylesheet resources being applied, outermost first.
    private void ParseSheet(IReadOnlyList<CssRuleNode> rules, Layer? layer, List<string>? chain)
    {
        // Each stylesheet, an imported one too, declares its own namespaces.
        var (outerNamespaces, outerOpen) = (namespaces, namespacesOpen);
        namespaces = null;
        namespacesOpen = true;
        try { ParseSheetRules(rules, layer, chain); }
        finally { (namespaces, namespacesOpen) = (outerNamespaces, outerOpen); }
    }

    private void ParseSheetRules(IReadOnlyList<CssRuleNode> rules, Layer? layer, List<string>? chain)
    {
        var importsAllowed = true;
        var start = 0;
        for (var r = 0; r < rules.Count; r++)
        {
            budget.Token.ThrowIfCancellationRequested();
            if (rules[r] is CssAtRuleNode ns && ns.Name.Equals("namespace", StringComparison.OrdinalIgnoreCase))
            {
                if (r > start) ParseBlock(rules.Skip(start).Take(r - start).ToArray(), parents: null, layer);
                start = r + 1;
                DeclareNamespace(ns);
                continue;
            }
            if (namespacesOpen && !(rules[r] is CssAtRuleNode preamble && (preamble.Name.Equals("charset", StringComparison.OrdinalIgnoreCase)
                    || preamble.Name.Equals("import", StringComparison.OrdinalIgnoreCase)
                    || preamble.Name.Equals("layer", StringComparison.OrdinalIgnoreCase) && preamble.Contents is null)))
                namespacesOpen = false;
            if (rules[r] is CssAtRuleNode at && at.Name.Equals("import", StringComparison.OrdinalIgnoreCase))
            {
                if (r > start) ParseBlock(rules.Skip(start).Take(r - start).ToArray(), parents: null, layer);
                start = r + 1;
                if (!importsAllowed)
                {
                    // A browser ignores an @import after any other rule.
                    var error = new FactsPdfException("FPDF1204",
                        "@import must come before every rule other than @charset and @layer statements.", at.Span.Start);
                    if (budget.Warnings is not { } warnings) throw error;
                    warnings.Add(error);
                    continue;
                }
                ParseImport(at, layer, chain ?? []);
                continue;
            }
            if (!(rules[r] is CssAtRuleNode { Contents: null } statement
                    && (statement.Name.Equals("layer", StringComparison.OrdinalIgnoreCase) || statement.Name.Equals("charset", StringComparison.OrdinalIgnoreCase))))
                importsAllowed = false;
        }
        if (start == 0) ParseBlock(rules, parents: null, layer);
        else if (start < rules.Count) ParseBlock(rules.Skip(start).ToArray(), parents: null, layer);
    }

    private static CssSyntaxComponent[] WithoutWhitespace(IEnumerable<CssSyntaxComponent> values)
        => values.Where(x => x is not CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Whitespace }).ToArray();

    // @import <url> [layer | layer(<name>)]? [supports(<condition> | <declaration>)]? <media-query-list>?;
    private void ParseImport(CssAtRuleNode at, Layer? layer, List<string> chain)
    {
        var offset = at.Span.Start;
        var items = WithoutWhitespace(at.Prelude);
        string? href = null;
        if (at.Contents is null && items.Length > 0)
            href = items[0] switch
            {
                CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Url or CssSyntaxTokenKind.String } url } => url.Value,
                CssFunctionComponent function when function.Name.Equals("url", StringComparison.OrdinalIgnoreCase)
                    && WithoutWhitespace(function.Values) is [CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.String } quoted }] => quoted.Value,
                _ => null,
            };
        var i = 1;
        var layered = false;
        string[]? layerName = null;
        var malformed = href is null;
        if (!malformed && i < items.Length && items[i] is CssTokenComponent { Token: { Kind: CssSyntaxTokenKind.Ident } word }
            && word.Value.Equals("layer", StringComparison.OrdinalIgnoreCase))
        {
            layered = true;
            i++;
        }
        else if (!malformed && i < items.Length && items[i] is CssFunctionComponent layerFunction
            && layerFunction.Name.Equals("layer", StringComparison.OrdinalIgnoreCase))
        {
            var name = WithoutWhitespace(layerFunction.Values);
            var next = 0;
            if (TryLayerName(name, ref next, out var segments) && next == name.Length)
            {
                layered = true;
                layerName = segments;
                i++;
            }
            else malformed = true;
        }
        if (malformed)
        {
            var error = new FactsPdfException("FPDF1204", "@import takes a URL or string, then optionally layer, supports() and media queries, and no block.", offset);
            if (budget.Warnings is not { } warnings) throw error;
            warnings.Add(error);
            return;
        }
        var conditionHolds = true;
        if (i < items.Length && items[i] is CssFunctionComponent supports && supports.Name.Equals("supports", StringComparison.OrdinalIgnoreCase))
        {
            // supports() takes a condition or a bare declaration, which tests like one in parentheses.
            var inner = WithoutWhitespace(supports.Values);
            IReadOnlyList<CssSyntaxComponent> condition = inner.Length >= 2 && inner[0] is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Ident }
                && inner[1] is CssTokenComponent { Token.Kind: CssSyntaxTokenKind.Colon }
                ? [new CssBlockComponent(CssSyntaxTokenKind.OpenParen, supports.Values, supports.Span)]
                : supports.Values;
            // A malformed condition drops the import in non-strict mode, as a browser drops it.
            if (SupportsMatches(condition, offset) is not { } holds) return;
            conditionHolds = holds;
            i++;
        }
        conditionHolds &= MediaMatches(items[i..], offset);
        if (!conditionHolds)
        {
            if (layered)
                throw new FactsPdfException("FPDF1204", "An @import into a cascade layer whose media or supports() condition does not hold is not supported.", offset);
            return;
        }
        var target = layer;
        if (layered)
        {
            if (layerName is null) target = AnonymousLayer(layer);
            else foreach (var segment in layerName) target = LayerAt(target, segment);
        }
        ApplyStylesheetResource(href!, offset, target, chain);
    }

    // A <link rel="stylesheet">: the caller-supplied stylesheet its href names, applied at this point of
    // the document, unless its media query list does not match. Other rel values are the reader's.
    private void LinkStylesheet(HtmlToken token)
    {
        if (!token.Attributes!.TryGetValue("rel", out var rel) || !rel.AsSpan().Trim(HtmlSpace).Equals("stylesheet", StringComparison.OrdinalIgnoreCase))
            return;
        string? href = null, media = null;
        foreach (var (name, value) in token.Attributes!)
        {
            if (name == "rel") continue;
            if (name == "href") href = value;
            else if (name == "media") media = value;
            else if (name == "type")
            {
                if (!CssType(value)) throw new FactsPdfException("FPDF1204", "Only text/css stylesheet links are supported.", token.Offset);
            }
            // Fetch hints and global attributes change nothing once the stylesheet is supplied.
            else if (name is "crossorigin" or "referrerpolicy" or "hreflang" or "id" or "class" or "lang"
                || name.StartsWith("data-", StringComparison.Ordinal) || name.Length > 2 && name.StartsWith("on", StringComparison.Ordinal)
                || name == "dir" && value.Equals("ltr", StringComparison.OrdinalIgnoreCase)) { }
            // title makes a preferred or alternate stylesheet set, integrity checks the fetched bytes and
            // disabled turns the sheet off: none is modelled.
            else throw new FactsPdfException("FPDF1103", $"Attribute '{name}' is not supported on a stylesheet link.", token.Offset);
        }
        if (href is null || href.AsSpan().Trim(HtmlSpace).IsEmpty)
            throw new FactsPdfException("FPDF1103", "A stylesheet link requires a non-empty href.", token.Offset);
        if (media is not null && !MediaAttributeMatches(media, token.Offset)) return;
        ApplyStylesheetResource(href, token.Offset, layer: null, chain: []);
    }

    // Parses and applies a caller-supplied stylesheet. Every error inside it is reported at the link or
    // @import that applied it.
    private void ApplyStylesheetResource(string href, int offset, Layer? layer, List<string> chain)
    {
        budget.Token.ThrowIfCancellationRequested();
        var shown = href.Length > 80 ? href[..80] + "..." : href;
        if (!options.Stylesheets.TryGetValue(href, out var css))
            throw new FactsPdfException("FPDF1204",
                $"The stylesheet '{shown}' was not supplied. FactsPDF never downloads stylesheets: supply its text under this exact href (WithStylesheet, CLI --stylesheet).", offset);
        if (chain.Contains(href, StringComparer.Ordinal))
            throw new FactsPdfException("FPDF1204", $"The stylesheet '{shown}' imports itself.", offset);
        if (chain.Count >= StylesheetResources.MaxImportDepth)
            throw new FactsPdfException("FPDF1205", $"Stylesheet imports are nested deeper than {StylesheetResources.MaxImportDepth}.", offset);
        budget.Characters(css.Length, offset);
        chain.Add(href);
        try
        {
            var rules = ParseSource(css, offset, declarationsOnly: false, new ConstantOffsets(offset, css.Length + 1)).Rules;
            ParseSheet(rules, layer, chain);
        }
        catch (FactsPdfException error) when (error.SourceOffset == offset && !error.Message.Contains("In stylesheet '", StringComparison.Ordinal))
        {
            var reason = error.Message.StartsWith(error.Code + ": ", StringComparison.Ordinal) ? error.Message[(error.Code.Length + 2)..] : error.Message;
            throw new FactsPdfException(error.Code, $"In stylesheet '{shown}': {reason}", offset);
        }
        finally { chain.RemoveAt(chain.Count - 1); }
    }

    // Maps every code unit of a supplied stylesheet to the page offset of the link or @import applying it.
    private sealed class ConstantOffsets(int offset, int count) : IReadOnlyList<int>
    {
        public int this[int index] => (uint)index < (uint)count ? offset : throw new ArgumentOutOfRangeException(nameof(index));
        public int Count => count;
        public IEnumerator<int> GetEnumerator()
        {
            for (var i = 0; i < count; i++) yield return offset;
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private void ParseStyleRule(CssQualifiedRuleNode rule, CssSelector[]? parents, Layer? layer)
    {
        CssSelector[] selectors;
        try { selectors = CssSyntaxAdapter.CompileSelectors(rule.Prelude, budget, rule.Span.Start, nested: parents is not null, namespaces); }
        // An invalid selector list makes a browser drop the whole style rule, declarations included.
        catch (FactsPdfException error) when (budget.Warnings is { } warnings && error.Code == "FPDF1203"
            && CssSelectorParser.IsInvalid(error))
        {
            warnings.Add(error);
            return;
        }
        // Relative to the enclosing style rule (or, outside one, to the root element, as :scope is).
        if (parents is not null || selectors.Any(s => s.NestingCount > 0))
            selectors = CssSelector.ResolveNesting(selectors, parents ?? [CssSelector.RootParent], budget, rule.Span.Start);
        if (scopeRoots is not null) selectors = ApplyScope(selectors, scopeRoots, rule.Span.Start);
        var contents = WithoutUnknownAtRules(rule.Contents, "Nested CSS rules are not supported by the PDF renderer.", "FPDF1203", rule.Span.Start);
        if (budget.Warnings is null && contents.Any(x => x is CssAtRuleNode nested && CssSpecValidity.UnknownAtRule(nested.Name)))
            throw new FactsPdfException("FPDF1203", "Nested CSS rules are not supported by the PDF renderer.", rule.Span.Start);
        ParseBlock(contents, selectors, layer);
    }

    private void AddStyleRule(CssSelector[] selectors, List<CssDeclarationNode> nodes, Layer? layer)
    {
        refusedDeclarations.Clear();
        // Strict mode validates every declaration of every rule, selected or not; non-strict mode fails only
        // for a rule that selects an element (Rule.Refused).
        var declarations = CssSyntaxAdapter.CompileKnownDeclarations(nodes, budget, hostSelectors: selectors,
            refused: budget.Warnings is null ? null : refusedDeclarations);
        var refused = undecidedScope;
        foreach (var error in refusedDeclarations)
            if (refused is null || error.SourceOffset < refused.SourceOffset) refused = error;
        if (options.SkipUnsupported && refused is not null && refusedDeclarations.Count > 1)
            (refusedTogether ??= [])[refused] = refusedDeclarations.Where(error => error != refused).ToArray();
        // What the dropped declarations would have switched on is not known, so the reader takes every
        // look-ahead that leads it to compute the style of an element the rule may select.
        if (refused is not null) HasBoxPaintRules = HasDisplayRules = true;
        foreach (var selector in selectors)
        {
            usesStructure |= selector.UsesStructure;
            if (selector.PseudoElement is CssPseudoElement.Before or CssPseudoElement.After) HasPseudoRules = true;
            if (selector.PseudoElement == CssPseudoElement.Marker) HasMarkerRules = true;
            if (selector.PseudoElement == CssPseudoElement.Placeholder) HasPlaceholderRules = true;
            if (selector.PseudoElement == CssPseudoElement.FirstLetter) HasFirstLetterRules = true;
            if (selector.PseudoElement == CssPseudoElement.FirstLine) HasFirstLineRules = true;
            if (selector.PseudoElement == CssPseudoElement.DetailsContent) HasDetailsContentRules = true;
            if (!HasBoxPaintRules)
                foreach (var declaration in declarations)
                    if (declaration.Property is CssProperty.BackgroundColor or CssProperty.BackgroundImage or CssProperty.BorderTopStyle or CssProperty.BorderRightStyle
                        or CssProperty.BorderBottomStyle or CssProperty.BorderLeftStyle or CssProperty.OutlineStyle
                        or CssProperty.BoxShadow or CssProperty.Pending)
                        HasBoxPaintRules = true;
            if (!HasDisplayRules)
                foreach (var declaration in declarations)
                    if (declaration.Property == CssProperty.Pending && declaration.Name.Equals("display", StringComparison.OrdinalIgnoreCase)
                        || declaration.Property == CssProperty.Display && declaration.Value is "inline-block" or "inline-flex" or "inline-grid"
                        || declaration.Property == CssProperty.Display && declaration.Value == "inline"
                            && (selector.Rightmost.Type is not { } inlineType || HtmlDocumentReader.InlinedBlockHost(inlineType.ToLowerInvariant()))
                        || declaration.Property == CssProperty.Display && declaration.Value is "block" or "flex" or "grid"
                            && (selector.Rightmost.Type is not { } type || HtmlDocumentReader.InlineDisplayHost(type.ToLowerInvariant())))
                        HasDisplayRules = true;
            if (!HasOutOfFlowRules)
                foreach (var declaration in declarations)
                    if (declaration.Property == CssProperty.Position && declaration.Value is "absolute" or "fixed"
                        && (selector.Rightmost.Type is not { } placedType || HtmlDocumentReader.InlineDisplayHost(placedType.ToLowerInvariant())))
                        HasOutOfFlowRules = true;
            if (!HasBlockTableRules && (selector.Rightmost.Type is not { } tableType || tableType.Equals("table", StringComparison.OrdinalIgnoreCase)))
                foreach (var declaration in declarations)
                    if (declaration.Property == CssProperty.Pending && declaration.Name.Equals("display", StringComparison.OrdinalIgnoreCase)
                        || declaration.Property == CssProperty.Display && declaration.Value is "block" or "flex" or "grid")
                        HasBlockTableRules = true;
            var entry = new Rule(selector, declarations, layer, refused);
            var last = selector.Rightmost;
            if (last.Ids.Length > 0) Add(ids, last.Ids[0], entry);
            else if (last.Classes.Length > 0) Add(classes, last.Classes[0], entry);
            else if (last.Type is not null) Add(types, last.Type, entry);
            else universal.Add(entry);
        }
    }

    // Non-strict mode drops unknown at-rules nested in a block, as a browser does, reporting the
    // error strict mode throws for the block; anything else in the block is left for the caller.
    private IReadOnlyList<CssSyntaxContent> WithoutUnknownAtRules(IReadOnlyList<CssSyntaxContent> contents,
        string message, string code, int offset)
    {
        if (budget.Warnings is not { } warnings || !contents.Any(x => x is CssAtRuleNode nested && CssSpecValidity.UnknownAtRule(nested.Name)))
            return contents;
        warnings.Add(code, message, offset);
        return contents.Where(x => !(x is CssAtRuleNode nested && CssSpecValidity.UnknownAtRule(nested.Name))).ToArray();
    }

    private readonly List<FactsPdfException> refusedDeclarations = [];

    private static void Add(Dictionary<string, List<Rule>> index, string key, Rule rule)
    { if (!index.TryGetValue(key, out var list)) index.Add(key, list = []); list.Add(rule); }

    // An index loop: LINQ Any over the IReadOnlyList boxes a list enumerator per call on .NET 8.
    private static bool AnyElement(IReadOnlyList<CssElement> path, Func<CssElement, bool> predicate)
    {
        for (var i = 0; i < path.Count; i++) if (predicate(path[i])) return true;
        return false;
    }

    // A list (or an item of one) inside a table cell: block content the cell lays out as a fragment,
    // unlike the flat text of a cell paragraph. The nearest cell or list outward decides.
    // Inside a table cell (the block content of a cell is laid out as a block tree), not on a table part itself.
    private static bool InCell(IReadOnlyList<CssElement> path)
    {
        for (var i = path.Count - 2; i >= 0; i--)
        {
            if (path[i].BoxName is "td" or "th") return true;
            if (path[i].BoxName is "table" or "tr" or "thead" or "tbody" or "tfoot" or "caption") return false;
        }
        return false;
    }

    // Inside a block of a table cell, whose content the reader then lays out as a block tree: a paragraph
    // there has a box of its own and is not flat cell text.
    private static bool InCellBlock(IReadOnlyList<CssElement> path)
    {
        for (var i = path.Count - 2; i >= 0; i--)
        {
            if (path[i].BoxName is "td" or "th") return false;
            if (path[i].BoxName == "li" || HtmlDocumentReader.CellBlockTag(path[i].BoxName)) return true;
        }
        return false;
    }

    private static bool InCellList(IReadOnlyList<CssElement> path)
    {
        var list = false;
        for (var i = path.Count - 1; i >= 0; i--)
        {
            if (path[i].BoxName is "ol" or "ul" or "menu") list = true;
            else if (path[i].BoxName is "td" or "th") return list;
        }
        return false;
    }

    /// <summary>Whether any rule declares a background, border, outline or shadow, which paint even an empty box.</summary>
    internal bool HasBoxPaintRules { get; private set; }
    /// <summary>Whether a rule can make a table a block, flex or grid box.</summary>
    internal bool HasBlockTableRules { get; private set; }
    /// <summary>Whether any rule selects a ::before or ::after pseudo-element.</summary>
    internal bool HasPseudoRules { get; private set; }
    /// <summary>Whether any rule's selector ends in ::marker.</summary>
    internal bool HasMarkerRules { get; private set; }
    /// <summary>Whether any rule's selector ends in ::placeholder.</summary>
    internal bool HasPlaceholderRules { get; private set; }
    internal bool HasFirstLetterRules { get; private set; }
    internal bool HasFirstLineRules { get; private set; }
    internal bool HasDetailsContentRules { get; private set; }

    /// <summary>
    /// Whether a style rule declares a display that can turn an inline element into a block (block, flex or
    /// grid on a selector that may match one) or any element into an atomic inline box (inline-block,
    /// inline-flex, inline-grid), or a display through var(): only then does the reader read the display
    /// of inline elements and report panels ahead (see <see cref="AuthorDisplay"/>).
    /// </summary>
    internal bool HasDisplayRules { get; private set; }

    /// <summary>The display value that won the cascade of the element last computed, or null.</summary>
    internal string? LastDisplay => winners[(int)CssProperty.Display]?.Declaration.Value;

    /// <summary>The resize value that won the cascade of the element last computed, or null.</summary>
    internal string? LastResize => winners[(int)CssProperty.Resize]?.Declaration.Value;
    /// <summary>The appearance keyword that won the cascade of the element last computed, or null.</summary>
    internal string? LastAppearance => winners[(int)CssProperty.Appearance]?.Declaration.Value;

    /// <summary>Whether an author declaration set the property on the element last computed.</summary>
    internal bool AuthorSets(CssProperty property) =>
        winners[(int)property] is { UserAgent: false, Declaration.Value: not ("revert" or "revert-layer") };

    /// <summary>
    /// The winning author <c>display</c> value of the element last on the path (rules and its style
    /// attribute), or null when no declaration sets it. Read before the element is computed, by an
    /// element whose kind of box depends on it: a custom element is inline unless CSS makes it a block.
    /// </summary>
    /// <summary>Whether a rule could give an inline element position:absolute or fixed.</summary>
    internal bool HasOutOfFlowRules { get; private set; }

    /// <summary>Whether a style attribute sets position to absolute or fixed.</summary>
    internal static bool PlacesOutOfFlow(InlineStyle inline)
    {
        if (inline.Declarations is not { } declarations) return false;
        foreach (var declaration in declarations)
            if (declaration.Property == CssProperty.Position && declaration.Value is "absolute" or "fixed") return true;
        return false;
    }

    /// <summary>
    /// Whether the author rules and the style attribute give the element last on the path position:absolute or
    /// fixed, read ahead like <see cref="AuthorDisplay"/>: such an inline element is a block box (CSS 2.1 section 9.7).
    /// </summary>
    internal bool AuthorOutOfFlow(IReadOnlyList<CssElement> path, InlineStyle inlineDeclarations)
    {
        Winner? position = null;
        var element = path[^1];
        void Scan(List<Rule> rules)
        {
            foreach (var rule in rules)
            {
                budget.Work(rule.Selector.Offset);
                if (rule.Selector.PseudoElement != CssPseudoElement.None || !rule.Selector.Matches(path, budget, Positions)) continue;
                foreach (var declaration in rule.Declarations)
                {
                    if (declaration.Property != CssProperty.Position) continue;
                    var candidate = new Winner(declaration, false, rule.Selector.Specificity, LayerOrder(rule.Layer, declaration.Important));
                    if (position is not { } old || candidate.Beats(old)) position = candidate;
                }
            }
        }
        Scan(universal);
        if (types.TryGetValue(element.Name, out var typeRules)) Scan(typeRules);
        if (element.Id is not null && ids.TryGetValue(element.Id, out var idRules)) Scan(idRules);
        foreach (var name in element.Classes.Names) if (classes.TryGetValue(name, out var classRules)) Scan(classRules);
        if (inlineDeclarations.Declarations is { } inline)
            foreach (var declaration in inline)
            {
                if (declaration.Property != CssProperty.Position) continue;
                var candidate = new Winner(declaration, true, default);
                if (position is not { } old || candidate.Beats(old)) position = candidate;
            }
        return position?.Declaration.Value is "absolute" or "fixed";
    }

    internal string? AuthorDisplay(IReadOnlyList<CssElement> path, InlineStyle inlineDeclarations)
    {
        Winner? display = null;
        // As in Compute, a refused rule fails only on an element that display:none does not remove.
        FactsPdfException? matchedRefusal = null;
        var element = path[^1];
        void Scan(List<Rule> rules)
        {
            foreach (var rule in rules)
            {
                budget.Work(rule.Selector.Offset);
                if (rule.Selector.PseudoElement != CssPseudoElement.None || !rule.Selector.Matches(path, budget, Positions)) continue;
                if (rule.Refused is { } refusal && (matchedRefusal is null || refusal.SourceOffset < matchedRefusal.SourceOffset)) matchedRefusal = refusal;
                foreach (var declaration in rule.Declarations)
                {
                    if (declaration.Property != CssProperty.Display) continue;
                    var candidate = new Winner(declaration, false, rule.Selector.Specificity);
                    if (display is not { } old || candidate.Beats(old)) display = candidate;
                }
            }
        }
        Scan(universal);
        if (types.TryGetValue(element.Name, out var typeRules)) Scan(typeRules);
        if (element.Id is not null && ids.TryGetValue(element.Id, out var idRules)) Scan(idRules);
        foreach (var name in element.Classes.Names) if (classes.TryGetValue(name, out var classRules)) Scan(classRules);
        if (inlineDeclarations.Declarations is { } inline)
            foreach (var declaration in inline)
            {
                if (declaration.Property != CssProperty.Display) continue;
                var candidate = new Winner(declaration, true, default);
                if (display is not { } old || candidate.Beats(old)) display = candidate;
            }
        if (matchedRefusal is not null && !InHiddenSubtree && display?.Declaration.Value != "none") Refuse(matchedRefusal);
        return display?.Declaration.Value;
    }

    /// <summary>
    /// The offset of the first author declaration on the option last on the path that changes how wide Chrome
    /// measures its label when it sizes a closed select (font size, weight, style or stretch, letter-spacing,
    /// word-spacing, text-transform, and a font-family other than a universal rule's, which reaches the select
    /// too), or -1 when there is none.
    /// </summary>
    internal int OptionTextOffset(IReadOnlyList<CssElement> path, InlineStyle inlineDeclarations)
    {
        var element = path[^1];
        var found = -1;
        static bool Measured(CssProperty property) => property is CssProperty.FontFamily or CssProperty.FontSize
            or CssProperty.FontWeight or CssProperty.FontStyle or CssProperty.FontStretch or CssProperty.LetterSpacing
            or CssProperty.WordSpacing or CssProperty.TextTransform;
        void Scan(List<Rule> rules, bool universalRules)
        {
            foreach (var rule in rules)
            {
                if (found >= 0) return;
                budget.Work(rule.Selector.Offset);
                if (rule.Selector.PseudoElement != CssPseudoElement.None || !rule.Selector.Matches(path, budget, Positions)) continue;
                if (rule.Refused is { } refusal) Refuse(refusal);
                foreach (var declaration in rule.Declarations)
                    if (Measured(declaration.Property) && !(universalRules && declaration.Property == CssProperty.FontFamily))
                    {
                        found = declaration.Offset;
                        return;
                    }
            }
        }
        Scan(universal, true);
        if (types.TryGetValue(element.Name, out var typeRules)) Scan(typeRules, false);
        if (element.Id is not null && ids.TryGetValue(element.Id, out var idRules)) Scan(idRules, false);
        foreach (var name in element.Classes.Names) if (classes.TryGetValue(name, out var classRules)) Scan(classRules, false);
        if (found < 0 && inlineDeclarations.Declarations is { } inline)
            foreach (var declaration in inline)
                if (Measured(declaration.Property)) return declaration.Offset + inlineDeclarations.OffsetShift;
        return found;
    }

    /// <summary>
    /// The winning display and content values of an element's ::before or ::after, read before the
    /// pseudo-element is computed: they decide whether a box is generated and of which kind.
    /// </summary>
    internal (string? Display, string? Content) PseudoKeys(IReadOnlyList<CssElement> path, CssPseudoElement pseudo)
    {
        Winner? display = null, content = null, position = null;
        var element = path[^1];
        // var() in the pseudo-element's own display or content, and the custom properties it
        // declares, are resolved here against the originating element's computed custom properties,
        // as Compute does for the rest of the box.
        List<Deferral>? customs = null, pendings = null;
        void Scan(List<Rule> rules)
        {
            foreach (var rule in rules)
            {
                budget.Work(rule.Selector.Offset);
                if (rule.Selector.PseudoElement != pseudo || !rule.Selector.Matches(path, budget, Positions)) continue;
                if (rule.Refused is { } refusal) Refuse(refusal);
                foreach (var declaration in rule.Declarations)
                {
                    var candidate = new Winner(declaration, false, rule.Selector.Specificity, LayerOrder(rule.Layer, declaration.Important));
                    if (declaration.Property == CssProperty.Display)
                    { if (display is not { } old || candidate.Beats(old)) display = candidate; }
                    else if (declaration.Property == CssProperty.Content)
                    { if (content is not { } old || candidate.Beats(old)) content = candidate; }
                    else if (declaration.Property == CssProperty.Position)
                    { if (position is not { } old || candidate.Beats(old)) position = candidate; }
                    else if (declaration.Property == CssProperty.Custom)
                        (customs ??= []).Add(new(declaration.Shared, declaration.Order, declaration.Offset, false, rule.Selector.Specificity));
                    else if (declaration.Property == CssProperty.Pending
                        && declaration.Name.ToLowerInvariant() is "content" or "display")
                        (pendings ??= []).Add(new(declaration.Shared, declaration.Order, declaration.Offset, false, rule.Selector.Specificity));
                }
            }
        }
        Scan(universal);
        if (types.TryGetValue(element.Name, out var typeRules)) Scan(typeRules);
        if (element.Id is not null && ids.TryGetValue(element.Id, out var idRules)) Scan(idRules);
        foreach (var name in element.Classes.Names) if (classes.TryGetValue(name, out var classRules)) Scan(classRules);
        if (pendings is not null)
        {
            var depth = path.Count - 1;
            var environment = depth < environments.Count ? environments[depth] : CssCustomEnvironment.Empty;
            if (customs is not null)
            {
                customDeclarations.Clear(); customDeclarations.AddRange(customs);
                environment = ResolveCustomProperties(environment);
                customDeclarations.Clear();
            }
            foreach (var pending in pendings)
                foreach (var substituted in Substitute(pending, environment, "span"))
                {
                    // At the var() declaration's own cascade position, not the substitution's.
                    var kept = new Winner(CssDeclaration.Create(substituted.Property, substituted.Name, substituted.Value,
                        substituted.Important, pending.Order, pending.Offset), pending.Inline, pending.Specificity);
                    if (substituted.Property == CssProperty.Display)
                    { if (display is not { } old || kept.Beats(old)) display = kept; }
                    else if (substituted.Property == CssProperty.Content)
                    { if (content is not { } old || kept.Beats(old)) content = kept; }
                }
        }
        // all:initial and all:unset give the pseudo-element display:inline; revert gives its user-agent value
        // (inline too); inherit would take the originating element's display, which is not tracked here.
        var displayValue = display?.Declaration is { Name: "all" } fromAll
            ? fromAll.Value is "initial" or "unset" or "revert" or "revert-layer" ? "inline" : "inherit"
            : display?.Declaration.Value;
        PseudoOutOfFlow = position?.Declaration.Value is "absolute" or "fixed";
        return (displayValue, content?.Declaration.Value);
    }

    /// <summary>Whether the ::before or ::after last read by PseudoKeys has position:absolute or fixed, which makes
    /// its box a block whatever its display (CSS 2.1 section 9.7).</summary>
    internal bool PseudoOutOfFlow { get; private set; }

    internal (TextStyle Text, BoxStyle Box) Compute(TextStyle defaults, bool defaultsOwned, TextStyle parent, TextStyle initial,
        double rootFontSize, BoxStyle parentBox, IReadOnlyList<CssElement> path,
        bool paragraph, bool block, int elementOffset, InlineStyle inlineDeclarations, bool allowStyling = true, bool hidden = false,
        ListMarkerKind? listTypeHint = null, CssPseudoElement pseudo = CssPseudoElement.None, string? pseudoName = null, bool inlined = false,
        string? uaName = null, CssDeclaration? widthHint = null, CssDeclaration? heightHint = null, bool authorRules = true,
        bool inlineLevel = false, CssDeclaration? spacingHint = null, IReadOnlyList<CssDeclaration>? extraHints = null)
    {
        Array.Clear(winners); Array.Clear(userAgentWinners); lostSides?.Clear(); if (extras is not null) { Array.Clear(extras.Animation); Array.Clear(extras.Unplaced); } var element = path[^1];
        // A variable on a table can become border-spacing:revert-layer during substitution.
        var trackSpacing = element.Name == "table" && budget.UsesVariables;
        if (budget.UsesRevertLayer || trackSpacing) offered.Clear();
        // A pseudo-element is matched through its originating element but validated and computed
        // as the box it generates: an inline span or a block div. An element that lays out like
        // another (form, details and summary like a div, canvas and iframe like an svg) is
        // validated as that element; uaName is the one that keeps its own user-agent defaults
        // (a fieldset's border, a summary's marker, an iframe's inset border).
        var subject = pseudoName ?? element.Name;
        // A block read as an inline box keeps the user-agent rules of its own name, so it shares computed
        // styles only with others of that name.
        var uaSubject = uaName ?? (inlined ? element.Name + " inline" : subject);
        // An inline element that lays out as an inline box; a child of a flex or grid container is a blockified item instead.
        var inlineBox = (HtmlDocumentReader.InlineTag(subject) || subject == "font") && !parentBox.HasItems;
        customDeclarations.Clear(); pendingDeclarations.Clear();
        var cellParagraph = subject == "p" && AnyElement(path, e => e.BoxName is "td" or "th") && !InCellList(path) && !InCellBlock(path);
        // Cell boxes inherit real first-line indent into anonymous text and flat paragraphs.
        var cellTextIndentHost = subject is "td" or "th" or "caption";
        // These inherited text-flow controls can be authored on document or
        // ordinary report containers. Their computed state reaches the same
        // measured paragraph/heading renderer, not a separate box approximation.
        // Direct inline, list and table declarations remain unsupported.
        var reportTextFlowHost = subject is ("html" or "body" or "div" or "section" or "article" or "header" or "footer" or "main" or "nav" or "aside" or "hgroup" or "search" or "blockquote" or "figure" or "figcaption" or "address" or "dl" or "dt" or "dd");
        void Offer(CssDeclaration declaration, bool isInline, CssSpecificity specificity, int layer)
        {
            if (!options.SkipUnsupported) { OfferChecked(declaration, isInline, specificity, layer); return; }
            try { OfferChecked(declaration, isInline, specificity, layer); }
            catch (FactsPdfException error) when (error.Code is "FPDF1201" or "FPDF1202") { Refuse(error); }
        }
        void OfferChecked(CssDeclaration declaration, bool isInline, CssSpecificity specificity, int layer)
        {
            budget.Work(declaration.Offset);
            // Nothing inside a display:none element is drawn, so no declaration there is applied or checked.
            if (InHiddenSubtree) return;
            if (declaration.Property is CssProperty.Custom or CssProperty.Pending)
            {
                (declaration.Property == CssProperty.Custom ? customDeclarations : pendingDeclarations)
                    .Add(new(declaration.Shared, declaration.Order, declaration.Offset, isInline, specificity, layer));
                return;
            }
            if (declaration.Property >= CssProperty.AnimationName)
            {
                var slot = (int)declaration.Property - (int)CssProperty.AnimationName;
                var animated = new Winner(declaration, isInline, specificity, layer);
                if (budget.UsesRevertLayer) offered.Add(animated);
                if (X.Animation[slot] is not { } known || animated.Beats(known)) X.Animation[slot] = animated;
                return;
            }
            // ::marker applies only the font properties, color, content, the spacing properties and a few
            // text properties (CSS Lists 3, section 3.1.1); Chrome ignores the others there, and so does the
            // marker here. The text properties it applies that the marker does not model fail.
            if (pseudo == CssPseudoElement.Marker && !MarkerProperty(declaration.Property))
            {
                if (declaration.Name != "all" && declaration.Property is CssProperty.TextTransform or CssProperty.WhiteSpaceCollapse
                    or CssProperty.TextWrapMode or CssProperty.LineHeight or CssProperty.TextDecoration or CssProperty.TextDecorationColor
                    or CssProperty.TextDecorationStyle or CssProperty.TextDecorationThickness or CssProperty.TextUnderlineOffset
                    or CssProperty.TabSize or CssProperty.Hyphens or CssProperty.WordBreak or CssProperty.OverflowWrap or CssProperty.LineBreak)
                    throw new FactsPdfException("FPDF1202",
                        $"{declaration.Name} is not supported on ::marker; it takes color, content, the font properties, letter-spacing and word-spacing.",
                        declaration.Offset);
                return;
            }
            // revert and revert-layer roll the author origin back: the winner is discarded after the
            // cascade, so nothing the element would apply needs checking here.
            if (declaration.Value is "revert" or "revert-layer")
            {
                var reverting = new Winner(declaration, isInline, specificity, layer); var current = winners[(int)declaration.Property];
                if (budget.UsesRevertLayer || (trackSpacing && declaration.Property == CssProperty.BorderSpacing)) offered.Add(reverting);
                if (!current.HasValue || reverting.Beats(current.Value)) winners[(int)declaration.Property] = reverting;
                return;
            }
            // Where a gradient cannot be painted, the winning one fails when it is computed (BackgroundGradient).
            if (declaration.Property is >= CssProperty.BackgroundImage and <= CssProperty.BackgroundRepeat)
            {
                var image = new Winner(declaration, isInline, specificity, layer); var known = winners[(int)declaration.Property];
                if (budget.UsesRevertLayer) offered.Add(image);
                if (known is not { } other || image.Beats(other)) winners[(int)declaration.Property] = image;
                return;
            }
            // align-content places the lines of a multi-line flex container. Only an ordinary container
            // element can be one; on any other element no line exists, so the validated declaration is
            // dropped there, as a browser ignores it.
            if (declaration.Property == CssProperty.AlignContent
                && (!block || cellParagraph || subject == "html" || !HtmlDocumentReader.Container(subject) && !HtmlDocumentReader.ParagraphTag(subject)))
                return;
            // A negative z-index puts a flex or grid item (positioned or not) below its container's
            // background, which the single paint layer cannot draw.
            if (declaration.Property == CssProperty.ZIndex && parentBox.HasItems
                && (declaration.Value == "inherit" ? parentBox.ZIndex : declaration.Value is "auto" or "initial" or "unset" ? null
                    : CssDeclarations.ZIndex(declaration.Value, declaration.Offset)) < 0)
                throw new FactsPdfException("FPDF1201",
                    "A negative z-index on a flex or grid item paints it below its container, which is not supported.", declaration.Offset);
            // position, the box offsets and z-index are laid out on the boxes that take position:relative
            // (PositionHost); everywhere else the box stays static, where the offsets move nothing.
            if (CssDeclarations.IsPositionProperty(declaration.Property) && subject != "br"
                && !PositionHost(subject, path, pseudo))
            {
                var relativeNoOpHost = subject == "div" && !parentBox.HasItems;
                CheckUnpositioned(declaration, subject, relativeNoOpHost);
                if (declaration.Property == CssProperty.Position && declaration.Value == "relative") IgnoredRelative = true;
                if (relativeNoOpHost)
                {
                    var slot = declaration.Property - CssProperty.Position;
                    var placed = new Winner(declaration, isInline, specificity, layer);
                    if (X.Unplaced[slot] is not { } known || placed.Beats(known)) X.Unplaced[slot] = placed;
                }
                return;
            }
            // all:initial|inherit|unset gives display its initial value (inline) or the parent's. The report
            // renderer lays out inline text and replaced elements inline and report panels as blocks, so
            // the keyword is accepted where it leaves the element's display as it is and fails where it
            // would turn a block into inline text or the other way round.
            if (declaration.Name == "all" && declaration.Property == CssProperty.Display)
            {
                var effective = declaration.Value switch
                {
                    "initial" or "unset" => "inline",
                    _ => path.Count > 1 && parentBox.Flex.Display == BoxDisplay.Block && !parentBox.DisplayNone
                        && (HtmlDocumentReader.Container(path[^2].BoxName) || HtmlDocumentReader.ParagraphTag(path[^2].BoxName)) ? "block"
                        : path.Count > 1 && HtmlDocumentReader.InlineTag(path[^2].BoxName) ? "inline" : null
                };
                var blockHost = (HtmlDocumentReader.Container(subject) || HtmlDocumentReader.ParagraphTag(subject))
                    && !AnyElement(path, e => e.BoxName is "ol" or "ul" or "menu" or "li" or "table" or "tr" or "td" or "th" or "thead" or "tbody" or "tfoot");
                if (HtmlDocumentReader.InlineTag(subject) && effective == "inline") return;
                if (!(effective == "inline" && subject is "img" or "svg" || effective == "block" && (blockHost || subject is "img" or "svg")))
                    throw new FactsPdfException("FPDF1201",
                        $"all:{declaration.Value} would change the display of this element to {effective ?? "the parent's"}, which the report renderer cannot lay out; all supports revert and revert-layer everywhere, and initial, inherit and unset on inline text and on blocks that inherit block display.",
                        declaration.Offset);
                declaration = CssDeclaration.Create(CssProperty.Display, "display", effective!, declaration.Important, declaration.Order, declaration.Offset);
            }
            else if (declaration.Name == "all" && declaration.Value is not ("revert" or "revert-layer")
                && AllChangesNothing(declaration, subject, parent, parentBox))
                return;
            // font-family is inherited and applies to every element: on one without text of its own (a col, an
            // hr, a table) it only passes the list on, as in Chrome, so it skips the per-element checks below.
            if (declaration.Property == CssProperty.FontFamily)
            {
                var familyCandidate = new Winner(declaration, isInline, specificity, layer); var familyOld = winners[(int)declaration.Property];
                if (budget.UsesRevertLayer) offered.Add(familyCandidate);
                if (!familyOld.HasValue || familyCandidate.Beats(familyOld.Value)) winners[(int)declaration.Property] = familyCandidate;
                return;
            }
            // object-fit and object-position fit an img's pixels into its content box. Every element
            // records them, since a child may inherit them, but only an img has replaced content to
            // place (an inline svg ignores them as well).
            // A float is laid out where the reader can gather it into a row of floats: a report panel,
            // paragraph or heading. Anywhere else the box would silently stay in the flow.
            if (declaration.Property == CssProperty.Float
                && (declaration.Value is "left" or "right" or "inline-start" or "inline-end" || declaration.Value == "inherit" && parentBox.Float != BoxFloat.None)
                // On an img the align attribute asks for a float that author CSS may take back (float:none),
                // so there the reader refuses the float that wins (HtmlDocumentReader, at the img).
                && !(subject == "img" && pseudo == CssPseudoElement.None)
                && (pseudo != CssPseudoElement.None || !(ReportPanel(subject) || HtmlDocumentReader.ParagraphTag(subject)) || subject is "dt" or "dd"))
                throw new FactsPdfException("FPDF1201",
                    FloatHosts, declaration.Offset);
            if (declaration.Property is CssProperty.ObjectFit or CssProperty.ObjectPosition or CssProperty.TableLayout or CssProperty.Resize or CssProperty.Appearance
                or CssProperty.Float or CssProperty.Clear
                or CssProperty.CounterReset or CssProperty.CounterIncrement or CssProperty.CounterSet or CssProperty.Quotes)
            {
                var fitCandidate = new Winner(declaration, isInline, specificity); var fitOld = winners[(int)declaration.Property];
                if (!fitOld.HasValue || fitCandidate.Beats(fitOld.Value)) winners[(int)declaration.Property] = fitCandidate;
                return;
            }
            // background-clip moves the edge the background colour is painted to on a report panel,
            // paragraph or heading outside lists and tables. Elsewhere the colour is painted to the border
            // box, which is the initial value; any other clip there would be silently ignored.
            if (declaration.Property == CssProperty.BackgroundClip && !ClipHost(subject, path) && !inlineBox)
            {
                // Inline text, br and column boxes paint no background here, so no clip changes anything.
                if (declaration.Value is "border-box" or "initial" or "unset" or "inherit"
                    || HtmlDocumentReader.InlineTag(subject) || subject is "br" or "col" or "colgroup") return;
                throw new FactsPdfException("FPDF1201",
                    "background-clip padding-box and content-box are supported on report panels, paragraphs and headings outside lists and tables; elsewhere only border-box.",
                    declaration.Offset);
            }
            // clip-path basic shapes clip a block box and everything in it. The geometry is resolved against
            // the border box by the block layout; inline text, table cells and replaced elements need their
            // own clip hosts.
            if (declaration.Property == CssProperty.ClipPath
                && declaration.Value is not ("none" or "inherit" or "initial" or "unset" or "revert" or "revert-layer")
                && (pseudo != CssPseudoElement.None || !ClipHost(subject, path)))
                throw new FactsPdfException("FPDF1201",
                    "clip-path basic shapes are supported on report panels, paragraphs and headings outside lists and tables; elsewhere only none is accepted.",
                    declaration.Offset);
            // Paint effects (opacity, transform, box-shadow) are painted on report panels, paragraphs and
            // headings outside lists and tables, which lay out as page-flow block boxes. Elsewhere the
            // initial value (and transform-origin, which moves nothing without a transform) changes
            // nothing and is dropped; inherit is dropped only when the parent's value is the initial one.
            if (declaration.Property is CssProperty.Opacity or CssProperty.Transform or CssProperty.TransformOrigin or CssProperty.BoxShadow
                or CssProperty.Translate or CssProperty.Rotate or CssProperty.Scale
                && !EffectHost(declaration.Property))
            {
                // Only the declaration that wins the cascade is refused (see RefuseUnpaintedEffects).
                var effect = new Winner(declaration, isInline, specificity, layer); var known = winners[(int)declaration.Property];
                if (budget.UsesRevertLayer) offered.Add(effect);
                if (!known.HasValue || effect.Beats(known.Value)) winners[(int)declaration.Property] = effect;
                return;
            }
            // content generates boxes only for ::before and ::after; on an element it changes
            // nothing (as in a browser), so the validated value is dropped there.
            if (declaration.Property == CssProperty.Content && pseudo == CssPseudoElement.None) return;
            // Declarations Chrome ignores on table parts (measured, Chrome reference pack c11): overflow on a row,
            // row group or column clips nothing; width, min-width and max-width do not size a row or row group;
            // min-height and max-height do not size a row or cell. Each value is validated and dropped.
            if (TablePartNoOp(subject, declaration.Property)) return;
            // A tfoot's row-group display decides whether its rows repeat per page fragment, so it
            // takes part in the cascade (TableNode.FooterRowGroup); every other table-part value is dropped.
            var panelTable = pseudo == CssPseudoElement.None && declaration.Property == CssProperty.Display
                && declaration.Value is "table" or "table-row" or "table-cell" && HtmlDocumentReader.PanelDisplayHost(element.Name);
            // A rule without a type selector can bring table, table-row or table-cell to any element: it
            // makes a table of report panels (CssTable) and restates a table part's own display.
            if (pseudo == CssPseudoElement.None && !panelTable && declaration.Property == CssProperty.Display
                && declaration.Value is "table" or "table-row" or "table-cell" && !(declaration.Value == "table" && element.Name == "table")
                && TablePartDisplayError(declaration.Value, element.Name) is { } partError)
                throw new FactsPdfException("FPDF1202", partError, declaration.Offset);
            // The reader read the element as the inline box that display:inline makes of it, or it is one anyway.
            var inlineDisplay = pseudo == CssPseudoElement.None && declaration.Property == CssProperty.Display && declaration.Value == "inline"
                && subject is not ("img" or "svg");
            // A form control stays an atomic box, but display:inline lets its line's decorations into it; where
            // the line has none it changes nothing.
            var inlineControl = pseudo == CssPseudoElement.None && declaration.Property == CssProperty.Display && declaration.Value == "inline"
                && FormControls.Tag(element.Name) && parent.Decoration != TextDecoration.None;
            if (inlineControl || inlineDisplay && !inlined && !HtmlDocumentReader.InlineDisplayHost(element.Name))
                throw new FactsPdfException("FPDF1202",
                    "display:inline is supported on inline elements and, declared by a style rule or attribute without var(), all or cascade layers, on report panels (div, section, ...), dt and dd outside flex and grid containers.", declaration.Offset);
            if (!inlineDisplay && !panelTable && TablePartDisplay(declaration) && subject is not ("img" or "svg")
                && !(subject == "table" && declaration.Value == "inline-table")
                && !FooterDisplay(subject, declaration)) return;
            // baseline is the initial value. Outside cells inline text (and a br) already sits on
            // its baseline and blocks ignore vertical-align, so resets such as
            // *{vertical-align:baseline} are validated and dropped, even on void elements.
            // A cell's baseline row alignment is not implemented (rejected below), on the cell or on the
            // row or row group it inherits from. An img or svg keeps it, since it can win over another
            // alignment of the image.
            if (declaration.Property == CssProperty.VerticalAlign && declaration.Value == "baseline"
                && !CellAlignmentSource(subject) && subject is not ("img" or "svg") && !inlineBox
                && !(pseudo == CssPseudoElement.None && !inlineLevel && HtmlDocumentReader.PanelDisplayHost(element.Name)))
                return;
            // A br has no width, height or children, so box-sizing (validated when parsed) changes
            // nothing there and *{box-sizing:border-box} does not fail on a line break.
            if (declaration.Property == CssProperty.BoxSizing && subject == "br")
                return;
            // <html> and <body> lay out with no margin of their own (the page margin options frame
            // the content), and <html> with no padding, so the resets body{margin:0},
            // html,body{margin:0;padding:0} and *{margin:0} change nothing there and are validated
            // and dropped. Inline text has no box here, so a zero margin or padding and a transparent
            // background (normalize.css a{background-color:transparent}, *{margin:0;padding:0}) are
            // dropped there too. Any value that would move or paint the content still fails below.
            // (Controls are validated as svg boxes, so the element's own name decides.) A meter or progress bar is
            // drawn at one size, which an author padding, zero included, would reshape.
            if (element.Name is "meter" or "progress" && declaration.Property is CssProperty.PaddingTop or CssProperty.PaddingRight
                    or CssProperty.PaddingBottom or CssProperty.PaddingLeft
                && declaration.Value is not ("revert" or "revert-layer"))
                throw new FactsPdfException("FPDF1201",
                    "Padding on a meter or progress bar is not supported.",
                    declaration.Offset);
            if (inlineBox && InlineNoEffect(declaration.Property)) return;
            if (RootZeroInset(subject, declaration) || (!inlineBox && InlineZeroBox(subject, declaration))
                || TablePartMargin(subject, declaration) || !StyledControl(element.Name) && UnusedZeroInset(subject, declaration)
                || ResetNoOp(subject, declaration) || VoidTextProperty(subject, declaration.Property)
                // A zero indent where none is inherited changes nothing on a box that takes no indent of its own.
                || declaration.Property == CssProperty.TextIndent && parent.FirstLineIndent.Value == 0 && ZeroLength(declaration.Value)
                    && !(HtmlDocumentReader.ParagraphTag(subject) || reportTextFlowHost || cellTextIndentHost))
                return;
            // orphans/widows count a block's line boxes. Inline text, br, img, hr and col hold no
            // line box of their own and no block can nest in them (FPDF1101), so a value there
            // reaches no paragraph, as in a browser: validated and dropped (*{orphans:3} passes).
            if (declaration.Property is CssProperty.Orphans or CssProperty.Widows
                && (HtmlDocumentReader.InlineTag(element.Name) || element.Name is "br" or "img" or "hr" or "col"))
                return;
            // A line break takes no style: Chrome 158 lays out a br with any font, line-height, margin, padding,
            // border or alignment exactly like a plain one. Only display:none removes the break; every other
            // display value (block, inline, flex ...) still breaks the line, so it is stored as block.
            if (subject == "br")
            {
                if (declaration.Property != CssProperty.Display) return;
                var brDisplay = declaration.Value is "none" ? "none" : "block";
                var br = new Winner(CssDeclaration.Create(CssProperty.Display, "display", brDisplay, declaration.Important,
                    declaration.Order, declaration.Offset), isInline, specificity);
                var brOld = winners[(int)CssProperty.Display];
                if (!brOld.HasValue || br.Beats(brOld.Value)) winners[(int)CssProperty.Display] = br;
                return;
            }
            if (!allowStyling) throw new FactsPdfException("FPDF1103", "Styling this void element is not supported.", elementOffset);
            // An img or svg is an inline replaced box by default and a block box with display:block;
            // inline-block lays a replaced element out exactly like inline.
            // display:none removes the element and its subtree wherever it has a box or inline content of
            // its own: every block, list, list item, inline element, replaced element, rule and table, in
            // lists and table cells too. html and body (a blank page), the table parts (whose removal would
            // reshape the table grid) and svg content still fail.
            if (declaration.Property == CssProperty.Display && declaration.Value == "none")
            {
                if (!DisplayNoneHost(subject))
                    throw new FactsPdfException("FPDF1201",
                        "display:none is supported on blocks, lists, list items, inline elements, images, rules and tables, not on html, body, table rows, row groups, cells, captions, columns or svg content.", declaration.Offset);
            }
            else if (declaration.Property == CssProperty.Display && subject is "img" or "svg")
            {
                if (declaration.Value is not ("block" or "inline" or "inline-block" or "table"))
                    throw new FactsPdfException("FPDF1201",
                        "display on img and svg supports block, table, inline, inline-block and none.", declaration.Offset);
            }
            // The reader reads an element whose author display is inline-block, inline-flex or inline-grid
            // as an atomic inline box (or, as a flex or grid item, as the blockified box): it is accepted
            // where the reader made that decision (inlineLevel) and fails anywhere else.
            else if (declaration.Property == CssProperty.Display && declaration.Value is "inline-block" or "inline-flex" or "inline-grid")
            {
                if (!inlineLevel)
                    throw new FactsPdfException("FPDF1202",
                        "display:inline-block, inline-flex and inline-grid are supported on inline elements (span, a, b, ...), custom elements and report panels (div, section, ...), declared by a style rule or attribute without var(); not on paragraphs, headings, lists, list items, table parts or this element.", declaration.Offset);
                if (declaration.Value != "inline-block"
                    && AnyElement(path, e => e.BoxName is "table" or "tr" or "td" or "th" or "thead" or "tbody" or "tfoot") && !InCell(path))
                    throw new FactsPdfException("FPDF1201",
                        "display:inline-flex and inline-grid are not supported inside tables, except on items of a list in a table cell.", declaration.Offset);
            }
            else if (declaration.Property == CssProperty.Display && declaration.Value is "flex" or "grid")
            {
                if (declaration.Value == "grid" && subject == "html")
                    throw new FactsPdfException("FPDF1201", "display:grid is not supported on html.", declaration.Offset);
                if (subject is not ("div" or "section" or "article" or "header" or "footer" or "main" or "nav"
                        or "aside" or "hgroup" or "search" or "blockquote" or "figure" or "figcaption" or "address"
                        or "dl" or "dt" or "dd" or "li" or "body" or "html") && !HtmlDocumentReader.ParagraphTag(subject)
                    || cellParagraph
                    || AnyElement(path, e => e.BoxName is "table" or "tr" or "td" or "th" or "thead" or "tbody" or "tfoot")
                        && !InCell(path))
                    throw new FactsPdfException("FPDF1201",
                        "display:flex and display:grid are supported only on report panels, paragraphs, headings, list items and body (flex also on html), not on table parts, a paragraph directly in a table cell or this element.", declaration.Offset);
            }
            // A multi-column container is laid out on report panels, paragraphs and body outside tables (MultiColumnLayout).
            else if (declaration.Property is CssProperty.ColumnCount or CssProperty.ColumnWidth
                && declaration.Value is not ("auto" or "inherit" or "initial" or "unset" or "revert" or "revert-layer"))
            {
                if (!ColumnContainer(subject)
                    || AnyElement(path, e => e.BoxName is "table" or "tr" or "td" or "th" or "thead" or "tbody" or "tfoot"))
                    throw new FactsPdfException("FPDF1201",
                        "Multi-column layout (column-count, column-width, columns) is supported only on report panels, paragraphs and body outside tables.", declaration.Offset);
            }
            // display:block on an element that is a block anyway (a paragraph, heading, pre, report panel
            // or rule) changes nothing, wherever it stands; an li becomes a block without a marker (PlainItem).
            else if (declaration.Property == CssProperty.Display && !FooterDisplay(subject, declaration) && !inlineDisplay &&
                !(subject == "table" && declaration.Value == "inline-table")
                && !(HtmlDocumentReader.ParagraphTag(subject) || ReportPanel(subject) || subject is "hr" or "li"))
                throw new FactsPdfException("FPDF1201",
                    "display:block is supported only on paragraphs, headings, pre, report panels, list items and rules.", declaration.Offset);
            // A row, row group or column paints its background cell by cell, so a radius there does nothing, as
            // in Chrome. Rules, embedded elements and the page's own boxes do not round their corners here.
            if (declaration.Property is CssProperty.BorderTopLeftRadius or CssProperty.BorderTopRightRadius
                or CssProperty.BorderBottomRightRadius or CssProperty.BorderBottomLeftRadius)
            {
                if (subject is "tr" or "thead" or "tbody" or "tfoot" or "col" or "colgroup") return;
                if (!inlineBox && !HtmlDocumentReader.ParagraphTag(subject) && !ReportPanel(subject)
                    && subject is not ("table" or "td" or "th" or "caption" or "ul" or "ol" or "menu" or "li" or "img" or "svg") && !StyledControl(element.Name))
                    throw new FactsPdfException("FPDF1201",
                        "border-radius is not supported on rules, html, body, canvas, iframe and media elements.", declaration.Offset);
            }
            // Block boxes (paragraphs, headings, pre, report panels, lists, list items, body) take height,
            // min-height and max-height, including percentages of a definite containing block height, which
            // BlockLayout resolves; html takes them as the basis of its children's percentages; rules take
            // them; direct images take lengths; a table cell or row takes a length height (its minimum row
            // height), and a table one (the minimum height of its box). Check every matching declaration, not only the cascade winner.
            if (declaration.Property is (CssProperty.MinHeight or CssProperty.Height or CssProperty.MaxHeight))
            {
                var percent = declaration.Value is not ("auto" or "none" or "inherit" or "initial" or "unset")
                    && CssBoxValues.TryLength(declaration.Value, out var heightLength, out _, 16, allowRem: true, 16, allowEm: true)
                    && heightLength.IsPercent;
                var imageHeight = subject is "img" or "svg";
                if (imageHeight && percent)
                    throw new FactsPdfException("FPDF1202",
                        "Percentage heights are not supported on images.", declaration.Offset);
                var blockHeight = (HtmlDocumentReader.ParagraphTag(subject) || HtmlDocumentReader.Container(subject))
                    && subject is not ("form" or "details" or "summary" or "fieldset")
                    && (!AnyElement(path, e => e.BoxName is "table" or "tr" or "td" or "th" or "thead" or "tbody" or "tfoot")
                        // An atomic inline box is laid out on its own, in a table cell too.
                        || inlineLevel && !percent
                        // So is a box in the block tree of a cell, whose height is not definite.
                        || !percent && InCell(path) && (InCellBlock(path) || HtmlDocumentReader.CellBlockTag(subject)));
                var cellHeight = declaration.Property == CssProperty.Height && subject is "td" or "th" or "tr" or "table";
                if (cellHeight && percent)
                    throw new FactsPdfException("FPDF1202",
                        "Percentage heights on tables, table cells and rows are not supported; use a length.", declaration.Offset);
                // A rule has no content, so its heights only size its empty content box (Chrome's hr is
                // overflow:hidden), wherever the rule stands.
                var ruleHeight = subject == "hr";
                var hosted = imageHeight || blockHeight || cellHeight || ruleHeight;
                if (!hosted && (declaration.Value is "auto" or "none" or "initial" or "unset"
                    || declaration.Property == CssProperty.MinHeight && ZeroLength(declaration.Value))) return;
                if (!hosted)
                    throw new FactsPdfException("FPDF1201",
                        "Height limits apply to block boxes outside tables, rules, direct images and (height only) tables, table cells and rows.", declaration.Offset);
                // A flex or grid item is sized by its container, which resolves only length heights and
                // min-heights; its max-height is not part of the flex and grid sizing implemented here.
                if (percent && parentBox.HasItems)
                    throw new FactsPdfException("FPDF1201",
                        "Percentage heights on flex and grid items are not supported; use a length.", declaration.Offset);
                if (declaration.Property == CssProperty.MaxHeight && parentBox.HasItems && !imageHeight
                    && declaration.Value is not ("none" or "initial" or "unset"))
                    throw new FactsPdfException("FPDF1201",
                        "max-height on a flex or grid item is not supported.", declaration.Offset);
            }
            // The sizing keywords size a block box from its content (min-content, max-content, fit-content) or
            // fill its containing block (stretch). Flex and grid items, images, tables and table parts take
            // their widths from their own layout, which does not resolve the keywords.
            if (declaration.Property is CssProperty.Width or CssProperty.MinWidth or CssProperty.MaxWidth
                && CssBoxValues.SizeKeyword(declaration.Value) != SizeKeyword.None
                && (!(HtmlDocumentReader.ParagraphTag(subject) || HtmlDocumentReader.Container(subject) || subject == "hr")
                    || subject is "html" or "form" or "details" or "summary" or "fieldset" || parentBox.HasItems))
                throw new FactsPdfException("FPDF1202",
                    $"{declaration.Name}:{declaration.Value} is supported on block boxes (paragraphs, headings, panels, lists, list items, body, rules) that are not flex or grid items.",
                    declaration.Offset);
            // break-inside:avoid moves a block box laid out by the page flow whole to the next page.
            // A table row and header group never split when they fit a fresh fragment, so tr and thead
            // keep avoid as a check in TableLayout. Cell content breaks by lines and units that never
            // move whole, and an inline box has no block extent to keep.
            // On a cell it keeps the whole row together, as Chrome prints it (measured: a row whose cell
            // has break-inside:avoid moves whole to the next page, like tr).
            if (declaration.Property == CssProperty.BreakInside && subject is not ("tr" or "thead" or "td" or "th"))
            {
                // An image is never split between pages, with or without avoid (print resets write
                // img{page-break-inside:avoid}).
                if (subject is "img" or "svg") return;
                var breakHost = subject is "div" or "section" or "article" or "header" or "footer" or "main" or "nav" or "aside" or "hgroup" or "search" or "blockquote" or "figure" or "figcaption" or "address" or "dl" or "dt" or "dd"
                        or "p" or "pre" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "ul" or "ol" or "menu" or "li" or "table";
                var inCell = AnyElement(path, e => e.BoxName is "td" or "th");
                // auto is the initial value, so it changes nothing where no other value is accepted.
                if ((!breakHost || inCell) && declaration.Value is "auto" or "initial" or "unset") return;
                if (!breakHost)
                    throw new FactsPdfException("FPDF1201",
                        "break-inside is supported on panels, paragraphs, headings, lists, list items, tables and table rows (tr, thead), not on this element.", declaration.Offset);
                if (inCell)
                    throw new FactsPdfException("FPDF1201",
                        "break-inside is not supported inside table cells.", declaration.Offset);
            }
            if ((declaration.Property is CssProperty.ListStyleType or CssProperty.ListStylePosition) &&
                subject is not ("ol" or "ul" or "menu" or "li") && uaSubject != "summary")
            {
                // list-style is inherited, so on a block container it reaches the lists below it (an ul or
                // ol keeps its own user-agent type; the position is inherited). Elements that cannot
                // hold a list (inline text, br, img, svg, hr, col) take the validated value and drop it.
                if (subject is "br" or "img" or "svg" or "hr" or "col" || HtmlDocumentReader.InlineTag(subject)) return;
                if (!(HtmlDocumentReader.ParagraphTag(subject) || HtmlDocumentReader.Container(subject)))
                    throw new FactsPdfException("FPDF1201",
                        "List marker properties are supported on lists, list items and block containers, not on table parts.", declaration.Offset);
            }
            // vertical-align applies only to inline-level and table-cell boxes; on a block box (a paragraph,
            // heading, panel, list, table or rule) any valid value changes nothing, as in a browser. An
            // inline-block, inline-flex or inline-grid box (inlineLevel) is inline-level and keeps it. A row
            // or row group keeps it too: the user-agent sheet makes its cells inherit it.
            // On a report panel top, middle and bottom are kept for where the panel is a display:table-cell.
            var panelAlign = declaration.Property == CssProperty.VerticalAlign && !inlineLevel && pseudo == CssPseudoElement.None
                && HtmlDocumentReader.PanelDisplayHost(element.BoxName) && declaration.Value is "top" or "middle" or "bottom" or "baseline";
            if (declaration.Property == CssProperty.VerticalAlign && !inlineLevel && !panelAlign
                && (HtmlDocumentReader.ParagraphTag(subject) || HtmlDocumentReader.Container(subject) || subject is "table" or "hr" or "caption" or "colgroup" or "col"))
                return;
            if (declaration.Property == CssProperty.VerticalAlign && subject is not ("img" or "svg")
                && !inlineBox && !inlineLevel && !panelAlign)
            {
                if (!CellAlignmentSource(subject))
                    throw new FactsPdfException("FPDF1201",
                        "vertical-align applies only to table cells, rows and row groups and inline img/svg (elsewhere only its initial value baseline is accepted).", declaration.Offset);
                if (declaration.Value is not ("top" or "middle" or "bottom" or "inherit" or "initial" or "unset"))
                    throw new FactsPdfException("FPDF1202",
                        "Table-cell vertical-align supports only top, middle and bottom.", declaration.Offset);
            }
            // A col takes only a track width; box-sizing changes nothing there (a col has no
            // padding or borders), so *{box-sizing:border-box} is accepted on it.
            // A td/th width takes part in automatic table layout only; TableLayout rejects it
            // in a table whose columns all have explicit widths.
            // A negative horizontal margin widens a block in block flow past its containing block
            // (BlockLayout.ResolveMargins). Elsewhere the box is placed by rules that do not read it.
            if (declaration.Property is (CssProperty.MarginLeft or CssProperty.MarginRight) && declaration.Value.StartsWith('-') && declaration.Value.AsSpan().IndexOfAnyInRange('1', '9') >= 0
                && !(ReportPanel(subject) && pseudoName is null && !parentBox.HasItems)
                // The reader accepts it on an absolutely positioned table only.
                && !(subject == "table" && OutOfFlowHost(subject, path)))
                throw new FactsPdfException("FPDF1201",
                    $"A negative {declaration.Name} is supported only on a block box in block flow, not on text, a table, an inline box or a flex or grid item.", declaration.Offset);
            // Column borders show only in the collapsing border model; Compute refuses the ones with a width.
            if (subject is "col" or "colgroup" && declaration.Property is >= CssProperty.BorderTopWidth and <= CssProperty.BorderLeftColor)
            {
                if (!parent.CollapseBorders) return;
            }
            else if (subject == "col" && declaration.Property is not (CssProperty.Width or CssProperty.BoxSizing))
                throw new FactsPdfException("FPDF1201", $"CSS property '{declaration.Name}' is not supported on this table element.", declaration.Offset);
            // hr has physical box geometry but no text. Its local font-size
            // can scale em lengths; colour supplies currentcolor borders.
            // Never pretend that text-only declarations rendered on a void rule.
            if (subject == "hr" &&
                declaration.Property is not (CssProperty.FontSize or CssProperty.Color or CssProperty.Display
                    or CssProperty.BreakBefore or CssProperty.BreakAfter
                    or CssProperty.MarginTop or CssProperty.MarginBottom
                    or CssProperty.MarginLeft or CssProperty.MarginRight
                    // They scale ex, ch and lh lengths.
                    or CssProperty.LineHeight or CssProperty.FontWeight or CssProperty.FontStyle) &&
                !CssDeclarations.IsBoxProperty(declaration.Property))
                throw new FactsPdfException("FPDF1201",
                    $"CSS property '{declaration.Name}' does not apply to horizontal rules.", declaration.Offset);
            // Flat table cell paragraphs do not have independent horizontal box
            // geometry. Preserve existing explicit zero sides, but auto can
            // consume real space and is not a zero-valued cell margin.
            if (cellParagraph && declaration.Property is (CssProperty.MarginTop or CssProperty.MarginBottom
                    or CssProperty.MarginLeft or CssProperty.MarginRight)
                && declaration.Value.EndsWith("em", StringComparison.Ordinal))
                throw new FactsPdfException("FPDF1201",
                    "Relative em/rem margins are not supported inside table cells.", declaration.Offset);
            // Only flat table-cell paragraphs need zero-inset recognition.
            // Do not parse the general block's margin through this legacy
            // absolute-only helper before its relative-value winner can resolve.
            var zeroCellInset = cellParagraph
                && declaration.Property is (CssProperty.MarginLeft or CssProperty.MarginRight)
                && (declaration.Value is "inherit" or "initial" or "unset"
                    || declaration.Value != "auto"
                        && CssBoxValues.Length(declaration.Value, declaration.Offset).Value == 0);
            // Images and tables use separate width contracts and cannot honour
            // block border-box sizing. Never silently discard a declaration.
            // Fixed-column td/th cells resolve font-relative padding to a computed
            // length before TableLayout measures the track insets. Their own final
            // computed font size applies to em; html's root size applies to rem.
            // Tables use computed em/rem content widths and outside padding;
            // explicit col tracks use the inherited colgroup font size for em.
            // Both already reach TableLayout's strict track sums and geometry.
            // Row/group boxes and cell width constraints remain unsupported,
            // including losing declarations that would otherwise be ignored.
            if (declaration.Value.EndsWith("em", StringComparison.Ordinal)
                && declaration.Property is (CssProperty.Width or CssProperty.MinWidth or CssProperty.MaxWidth
                    or CssProperty.PaddingTop or CssProperty.PaddingRight or CssProperty.PaddingBottom or CssProperty.PaddingLeft)
                && (subject is ("tr" or "thead" or "tbody" or "tfoot")
                    || subject is ("td" or "th")
                        && declaration.Property is (CssProperty.Width or CssProperty.MinWidth or CssProperty.MaxWidth)))
                throw new FactsPdfException("FPDF1201",
                    "Relative em/rem box lengths are unsupported on table rows/groups and cell widths.", declaration.Offset);
            // A control's text starts without decorations, and none leaves it so.
            if (StyledControl(element.Name) && declaration.Property == CssProperty.TextDecoration && declaration.Value == "none") return;
            if (subject is "img" or "svg" && declaration.Property is (CssProperty.TextDecoration or CssProperty.TextDecorationColor or CssProperty.TextDecorationStyle or CssProperty.TextDecorationThickness or CssProperty.TextUnderlineOffset))
                throw new FactsPdfException("FPDF1201", "Text decoration paint cannot be applied to standalone images.", declaration.Offset);
            if (declaration.Property == CssProperty.TextTransform && subject is "img" or "svg" && !StyledControl(element.Name) && declaration.Value == "none") return;
            if (declaration.Property == CssProperty.TextTransform && subject is "img" or "svg" && !StyledControl(element.Name))
                throw new FactsPdfException("FPDF1201", "text-transform cannot be applied to standalone images.", declaration.Offset);
            // Direct, explicitly bound images now consume these constraints through
            // their measured outer box, including direct image items in cells.
            // Table tracks and cell layouts remain separately controlled and
            // cannot silently accept sizing declarations they do not render.
            // box-sizing is supported on the table box itself (an explicit width then includes its
            // padding and borders); on columns, rows, groups and cells no width with padding or
            // borders is accepted, so it changes nothing there and universal resets pass.
            // min-width and max-width also constrain a table's used width (TableLayout).
            if (declaration.Property is CssProperty.MinWidth or CssProperty.MaxWidth &&
                (subject is "col" or "tr" or "thead" or "tbody" or "tfoot" or "caption"))
                throw new FactsPdfException("FPDF1201", "Box sizing constraints are supported only on ordinary blocks, tables and direct images.", declaration.Offset);
            // A cell paragraph keeps its own padding (the other box properties still need a block box);
            // percentages would need the paragraph's containing width, which the flat cell does not track.
            var cellPadding = cellParagraph && declaration.Property is (CssProperty.PaddingTop
                or CssProperty.PaddingRight or CssProperty.PaddingBottom or CssProperty.PaddingLeft);
            if (cellPadding && declaration.Value.EndsWith('%'))
                throw new FactsPdfException("FPDF1201",
                    $"CSS property '{declaration.Name}' does not support percentages on table cell paragraphs.", declaration.Offset);
            // The initial values change nothing, and Compute refuses a border that has a used width.
            if (cellParagraph && (declaration.Property == CssProperty.MinWidth && (declaration.Value is "auto" or "initial" or "unset" || ZeroLength(declaration.Value))
                || declaration.Property == CssProperty.MaxWidth && declaration.Value is "none" or "100%" or "initial" or "unset"
                || declaration.Property is CssProperty.Width or CssProperty.BreakBefore or CssProperty.BreakAfter && declaration.Value is "auto" or "initial" or "unset"
                || declaration.Property == CssProperty.BackgroundColor && declaration.Value is "transparent" or "initial" or "unset"))
                return;
            var cellBorder = cellParagraph && declaration.Property is >= CssProperty.BorderTopWidth and <= CssProperty.BorderLeftColor;
            if (cellParagraph && ((CssDeclarations.IsBoxProperty(declaration.Property) && !zeroCellInset && !cellPadding && !cellBorder
                    && declaration.Property != CssProperty.BoxSizing)
                || declaration.Property is CssProperty.BreakBefore or CssProperty.BreakAfter))
                throw new FactsPdfException("FPDF1201", $"CSS property '{declaration.Name}' is not supported on table cell paragraphs.", declaration.Offset);
            // Last-line alignment belongs to a paragraph's line box, never
            // a single inline run (including losing CSS declarations).
            if (declaration.Property == CssProperty.TextAlignLast &&
                HtmlDocumentReader.InlineTag(subject))
                throw new FactsPdfException("FPDF1201",
                    "text-align-last cannot be declared on inline text.", declaration.Offset);
            // Inline spans cannot independently align paragraph lines.
            // Preserve legacy left/right values, but reject logical start/end
            // just like justify: accepting them would only change one text run.
            // Do not key this off BoxTag/block: <html> inherits text alignment.
            if (declaration.Property == CssProperty.TextAlign
                && declaration.Value is ("justify" or "start" or "end")
                && HtmlDocumentReader.InlineTag(subject))
                throw new FactsPdfException("FPDF1201", "text-align:justify/start/end cannot be declared on inline text.", declaration.Offset);
            // Fail explicitly on unsupported applicability even if another declaration wins later.
            // Report panels have real outside-the-border vertical margins.
            // Validate all matching declarations, even losing ones. Vertical
            // percentages and auto are not quietly reinterpreted as points;
            // Percentages are supported on report panels: their actual outside
            // spacing resolves against the containing block content WIDTH at
            // layout time, not the page height. Vertical auto still fails.
            // CSS-wide inheritance/reset is resolved for the winner below.
            // Lists, list items and tables take them as well. A table's horizontal margins place its
            // box in the containing block (auto margins share the room its used width leaves, see
            // TableLayout.HorizontalMargins); as a flex or grid item the container places it instead.
            var panelMargin = (subject is ("div" or "section" or "article" or "header" or "footer" or "main" or "nav" or "aside" or "hgroup" or "search" or "blockquote" or "figure" or "figcaption" or "address" or "dl" or "dt" or "dd" or "hr"
                    or "ul" or "ol" or "menu" or "li" or "body")
                    || subject == "table" || StyledControl(element.Name)
                    // An image or svg is a block box (display:block, or a flex or grid item) with margins, or an
                    // inline one, where HtmlDocumentReader.AddReplaced decides what a margin may be.
                    || subject is "img" or "svg")
                && declaration.Property is (CssProperty.MarginTop or CssProperty.MarginBottom
                    or CssProperty.MarginLeft or CssProperty.MarginRight);
            if (subject == "table" && declaration.Property is (CssProperty.MarginLeft or CssProperty.MarginRight)
                && parentBox.HasItems && !TableZeroMargin(declaration))
                throw new FactsPdfException("FPDF1201",
                    $"CSS property '{declaration.Name}' is not supported on a table that is a flex or grid item except as zero.",
                    declaration.Offset);
            if (panelMargin && declaration.Property is (CssProperty.MarginTop or CssProperty.MarginBottom)
                && declaration.Value.EndsWith('%') &&
                AnyElement(path, e => e.BoxName is "ol" or "ul" or "menu" or "li" or "table" or "tr" or "td" or "th"))
                throw new FactsPdfException("FPDF1201",
                    "Percentage vertical margins are not supported on lists, list items and tables or inside them.", declaration.Offset);
            if (panelMargin && declaration.Property is (CssProperty.MarginTop or CssProperty.MarginBottom)
                && declaration.Value is not ("inherit" or "initial" or "unset")
                && !(declaration.Value == "auto" && !options.Strict))
            {
                // A negative one pulls what follows (or the box itself) up: on a rule or a report panel in block flow.
                _ = CssBoxValues.Length(declaration.Value, declaration.Offset,
                    allowRem: true, allowEm: true,
                    allowNegative: pseudo == CssPseudoElement.None && !parentBox.HasItems && !declaration.Value.EndsWith('%')
                        && (subject == "hr" || subject != "dl" && subject != "dt" && subject != "dd" && ClipHost(subject, path) && !HtmlDocumentReader.ParagraphTag(subject)));
            }
            // Auto vertical margins compute to zero in block flow only: on a flex or grid item they absorb free space.
            if (declaration.Property is (CssProperty.MarginTop or CssProperty.MarginBottom)
                && declaration.Value == "auto" && parentBox.HasItems)
                throw new FactsPdfException("FPDF1202",
                    "Auto vertical margins on a flex or grid item are not supported.", declaration.Offset);
            // Vertical percentages on ordinary paragraphs use containing-block content width.
            // List and table flows have distinct geometry; reject even losing candidates.
            if (paragraph && declaration.Property is (CssProperty.MarginTop or CssProperty.MarginBottom)
                && declaration.Value.EndsWith('%') &&
                AnyElement(path, e => e.BoxName is "ol" or "ul" or "menu" or "li" or "table" or "tr" or "td" or "th"))
                throw new FactsPdfException("FPDF1201",
                    "Percentage paragraph margins are not supported inside lists or tables.", declaration.Offset);
            // Forced page breaks on a whole report section must open/close
            // at its box boundary, not be delayed until its first text leaf.
            // No break-inside, avoid for whole panels or list/table breaks.
            // Lists and list items break like panels (Chrome measured: a list item with break-before:page
            // starts the next page with its marker); panels inside lists too. A table row breaks between
            // rows, and a cell's break is its row's.
            var panelPageBreak = declaration.Property is (CssProperty.BreakBefore or CssProperty.BreakAfter)
                && (BreakBox(subject) && !AnyElement(path, e => e.BoxName is "table" or "tr"
                        or "td" or "th" or "thead" or "tbody" or "tfoot" or "caption")
                    || subject is "tr" or "td" or "th" or "hr");
            if (!paragraph && !panelMargin && !panelPageBreak && declaration.Property is (CssProperty.MarginTop or CssProperty.MarginBottom
                or CssProperty.MarginLeft or CssProperty.MarginRight or CssProperty.BreakBefore
                or CssProperty.BreakAfter or CssProperty.TextIndent)
                && !(reportTextFlowHost && declaration.Property is CssProperty.TextIndent)
                && !(cellTextIndentHost && declaration.Property is CssProperty.TextIndent)
                && !(inlineBox && declaration.Property is CssProperty.MarginLeft or CssProperty.MarginRight))
                throw new FactsPdfException("FPDF1201", $"CSS property '{declaration.Name}' is only supported on paragraphs/headings or scoped report panels.", declaration.Offset);
            // box-sizing changes nothing on <html> (no width or height is accepted there) or on
            // non-replaced inline text (CSS Box Sizing: width and height do not apply), so the
            // universal reset *{box-sizing:border-box} is accepted there. It is still recorded on
            // the element's box so a child's box-sizing:inherit reads it, as in a browser.
            // html lays out at the full page width, so width:100% (or auto) changes nothing there; its
            // flex container properties are accepted with display:flex (see RootFlexNoOp).
            // Its containing block is that width too, so max-width:100% and min-width:0 limit nothing.
            if (subject == "html" && (RootFlexNoOp(declaration)
                || declaration.Property == CssProperty.Width && declaration.Value is "100%" or "auto" or "initial" or "unset"
                || declaration.Property == CssProperty.MaxWidth && declaration.Value is "100%" or "none" or "initial" or "unset" or "inherit"
                || declaration.Property == CssProperty.MinWidth && (declaration.Value is "100%" or "auto" or "initial" or "unset" or "inherit"
                    || ZeroLength(declaration.Value))))
                return;
            // gap at normal (or a CSS-wide keyword) places nothing on an element that is no flex or
            // grid container, as in a browser, so resets such as *{gap:normal} are dropped there.
            if (!block && declaration.Property is CssProperty.ColumnGap or CssProperty.RowGap
                && declaration.Value is "normal" or "initial" or "unset" or "inherit")
                return;
            // Multi-column properties do nothing on an element that cannot be a multi-column container
            // (only report panels, paragraphs and body can; another column count or width failed above), as in
            // Chrome, so they are validated and dropped there.
            if (declaration.Property is >= CssProperty.ColumnCount and <= CssProperty.ColumnFill
                && !ColumnContainer(subject))
                return;
            // In the separated border model Chrome paints no border on a row or row group (only cells and the
            // table have borders), so the declaration is validated and dropped, as it is there. The colour
            // is kept: the cells of a table with a border attribute inherit it.
            if (!parent.CollapseBorders && subject is "tr" or "thead" or "tbody" or "tfoot"
                && declaration.Property is >= CssProperty.BorderTopWidth and < CssProperty.BorderTopColor)
                return;
            // A row or row group background paints under its cells (TableMarkup gives it to
            // every cell without its own background); their other box properties still fail.
            if (!block && CssDeclarations.IsBoxProperty(declaration.Property)
                && !(inlineBox && InlineBoxProperty(declaration.Property))
                // overflow and text-overflow do nothing on an inline box, as in a browser; table parts need their own geometry.
                && !(declaration.Property is CssProperty.OverflowX or CssProperty.OverflowY or CssProperty.TextOverflow or CssProperty.OverflowClipMargin
                    && subject is not ("table" or "thead" or "tbody" or "tfoot" or "tr" or "td" or "th" or "caption" or "col" or "colgroup"))
                // A row's height is its minimum height (TableLayout); html's heights are the basis of
                // its children's percentage heights (DocumentRoot.RootBox).
                && !(declaration.Property == CssProperty.Height && subject == "tr")
                // html's width is checked against the page area once that is known (BlockLayout.CheckRootWidth).
                && !(declaration.Property is CssProperty.Height or CssProperty.MinHeight or CssProperty.MaxHeight or CssProperty.Width && subject == "html")
                && !(declaration.Property == CssProperty.BoxSizing && BoxSizingNoOpHost(subject))
                // aspect-ratio and page place nothing on an inline box; they are validated and dropped there.
                && !(declaration.Property is CssProperty.AspectRatio or CssProperty.Page or CssProperty.ClipPath
                    or CssProperty.OutlineWidth or CssProperty.OutlineStyle or CssProperty.OutlineColor or CssProperty.OutlineOffset)
                // The root element's background is the page canvas (DocumentRoot.CanvasColor).
                && !(declaration.Property == CssProperty.BackgroundColor && subject == "html")
                // Border sides without a used width (Tailwind's *{border-width:0;border-style:solid}) paint nothing on
                // html; Compute refuses the others once the whole border is known.
                && !(declaration.Property is >= CssProperty.BorderTopWidth and <= CssProperty.BorderLeftColor && subject is "html" or "col" or "colgroup")
                && !(declaration.Property == CssProperty.BackgroundColor && subject is "tr" or "thead" or "tbody" or "tfoot")
                && !(declaration.Property is >= CssProperty.BorderTopColor and <= CssProperty.BorderLeftColor && subject is "tr" or "thead" or "tbody" or "tfoot")
                // In the collapsing border model row and row group borders take part in the
                // border conflict resolution (TableBorderCollapse); the table's computed
                // border-collapse reaches them through inheritance.
                && !(parent.CollapseBorders && subject is "tr" or "thead" or "tbody" or "tfoot"
                    && declaration.Property is >= CssProperty.BorderTopWidth and <= CssProperty.BorderLeftColor))
                throw new FactsPdfException("FPDF1201", $"CSS box property '{declaration.Name}' is only supported on block elements.", declaration.Offset);
            // A hidden or collapsed table part would still paint its cells' backgrounds and borders here, and a
            // collapsed row or column must leave the table layout; neither is implemented.
            if (declaration.Property == CssProperty.Visibility && declaration.Value is "hidden" or "collapse"
                && subject is "tr" or "td" or "th" or "thead" or "tbody" or "tfoot" or "col" or "colgroup" or "caption")
                throw new FactsPdfException("FPDF1201",
                    $"visibility:{declaration.Value} is not supported on table parts; hide the whole table or its content instead.", declaration.Offset);
            // An outline on a row or row group is drawn around its cells, which is not implemented.
            if (declaration.Property == CssProperty.OutlineStyle && declaration.Value is not ("none" or "hidden" or "initial" or "unset" or "revert" or "revert-layer")
                && subject is "tr" or "thead" or "tbody" or "tfoot")
                throw new FactsPdfException("FPDF1201", "An outline is not supported on a table row.", declaration.Offset);
            var candidate = new Winner(declaration, isInline, specificity, layer); var old = winners[(int)declaration.Property];
            if (budget.UsesRevertLayer || (trackSpacing && declaration.Property == CssProperty.BorderSpacing)) offered.Add(candidate);
            var beats = !old.HasValue || candidate.Beats(old.Value);
            if (beats) winners[(int)declaration.Property] = candidate;
            if (beats ? old is { Declaration.LeftToRightSide: true } : declaration.LeftToRightSide) (lostSides ??= []).Add(beats ? old!.Value : candidate);
        }
        // An image has its shadow painted with its box and its opacity with the picture, wherever it stands; a rule
        // is one flat colour, which takes the opacity itself.
        // The block box of a ::before or ::after takes opacity and transforms too; the reader keeps them on an
        // absolutely positioned one.
        bool EffectHost(CssProperty property) => pseudo is CssPseudoElement.Before or CssPseudoElement.After
                && subject == "div" && property != CssProperty.BoxShadow && ClipHost(subject, path)
            || pseudo == CssPseudoElement.None
            && (ClipHost(subject, path) || StyledControl(element.Name) && ClipHost("div", path)
                || property == CssProperty.BoxShadow && subject is "img" or "svg"
                || property == CssProperty.Opacity && subject is "img" or "hr");
        void RefuseUnpaintedEffects()
        {
            var hidden = winners[(int)CssProperty.Display] is { Declaration.Value: "none" };
            foreach (var property in PaintEffectProperties)
            {
                if (winners[(int)property] is not { } effect || EffectHost(property)) continue;
                if (!hidden && !EffectNoOp(effect.Declaration, parentBox))
                    Refuse(new FactsPdfException("FPDF1201",
                        $"{effect.Declaration.Name} is painted only on report panels, paragraphs and headings outside lists and tables (inline text needs the inline box model); elsewhere only its initial value is accepted.",
                        effect.Declaration.Offset));
                winners[(int)property] = null;
            }
        }
        FactsPdfException? matchedRefusal = null;
        void Match(List<Rule> rules)
        {
            foreach (var rule in rules)
            {
                budget.Work(rule.Selector.Offset);
                // A refused rule for a pseudo-element fails on its originating element: whether the reader goes
                // on to style that pseudo-element depends on the element (a first letter is styled on paragraphs only).
                if (rule.Refused is not null && pseudo == CssPseudoElement.None && rule.Selector.PseudoElement != CssPseudoElement.None
                    && rule.Selector.Matches(path, budget, Positions)
                    && (matchedRefusal is null || rule.Refused.SourceOffset < matchedRefusal.SourceOffset))
                    matchedRefusal = rule.Refused;
                if (rule.Selector.PseudoElement != pseudo || !rule.Selector.Matches(path, budget, Positions)) continue;
                // The refusal waits for the cascade: an element that display:none removes draws nothing,
                // whatever else its rules say.
                if (rule.Refused is { } refusal)
                {
                    if (pseudo != CssPseudoElement.None && !InHiddenSubtree) Refuse(refusal);
                    if (matchedRefusal is null || refusal.SourceOffset < matchedRefusal.SourceOffset) matchedRefusal = refusal;
                }
                foreach (var declaration in rule.Declarations) Offer(declaration, false, rule.Selector.Specificity, LayerOrder(rule.Layer, declaration.Important));
            }
        }
        // The width and height attributes are presentational hints: author-level declarations of
        // specificity zero that precede every rule, so any author declaration wins.
        if (widthHint is not null) Offer(widthHint, false, default, LayerOrder(null, false));
        if (heightHint is not null) Offer(heightHint, false, default, LayerOrder(null, false));
        if (extraHints is not null)
            for (var i = 0; i < extraHints.Count; i++) Offer(extraHints[i], false, default, LayerOrder(null, false));
        // The user-agent sheet is the lowest origin: its winners are kept apart and only fill in the
        // properties no author declaration decides. A pseudo-element generates no user-agent style here.
        ulong userAgentMatched = 0;
        if (pseudo == CssPseudoElement.None && UserAgentStyleSheet.For(element.Name, Dark, options.QuirksMode) is { } userAgentRules)
            for (var ruleIndex = 0; ruleIndex < userAgentRules.Length; ruleIndex++)
            {
                var rule = userAgentRules[ruleIndex];
                if (!rule.Selector.Matches(path, userAgentBudget)) continue;
                userAgentMatched |= 1UL << ruleIndex;
                foreach (var declaration in rule.Declarations)
                {
                    var candidate = new Winner(declaration, false, rule.Selector.Specificity, UserAgent: true);
                    var slot = UserAgentStyleSheet.Slot(declaration.Property);
                    var current = userAgentWinners[slot];
                    if (!current.HasValue || candidate.Beats(current.Value)) userAgentWinners[slot] = candidate;
                }
            }
        // An element of a user-agent shadow tree (a details' default summary) takes no author rule:
        // author style reaches it only through inheritance.
        if (authorRules)
        {
            Match(universal);
            if (types.TryGetValue(element.Name, out var typeRules)) Match(typeRules);
            if (element.Id is not null && ids.TryGetValue(element.Id, out var idRules)) Match(idRules);
            foreach (var name in element.Classes.Names) if (classes.TryGetValue(name, out var classRules)) Match(classRules);
        }
        if (authorRules && pseudo == CssPseudoElement.None && inlineDeclarations.Declarations is { } inline)
        {
            if (inlineDeclarations.FirstOrder <= 0) foreach (var d in inline) Offer(d, true, default, LayerOrder(null, d.Important));
            else
                for (var i = 0; i < inline.Length; i++)
                {
                    if (i == inlineSlots.Count) inlineSlots.Add(new CssDeclaration.Slot());
                    var d = inline[i];
                    Offer(inlineSlots[i].Retarget(d, inlineDeclarations.FirstOrder + i, d.Offset + inlineDeclarations.OffsetShift), true, default, LayerOrder(null, d.Important));
                }
        }
        if (matchedRefusal is not null && !InHiddenSubtree && !(winners[(int)CssProperty.Display] is { } hiding && hiding.Declaration.Value == "none"))
            Refuse(matchedRefusal);
        if (budget.UsesVariables)
        {
            // A pseudo-element is a child of its originating element: it inherits that element's
            // custom properties and its own never replace the element's for its children.
            var depth = pseudo == CssPseudoElement.None ? path.Count - 1 : path.Count;
            var parentEnvironment = depth > 0 && depth - 1 < environments.Count ? environments[depth - 1] : CssCustomEnvironment.Empty;
            var environment = customDeclarations.Count == 0 ? parentEnvironment : ResolveCustomProperties(parentEnvironment);
            if (environments.Count > depth) environments.RemoveRange(depth, environments.Count - depth);
            while (environments.Count < depth) environments.Add(CssCustomEnvironment.Empty);
            environments.Add(environment);
            if (depth == 0 && pseudo == CssPseudoElement.None && element.Name == "html") rootEnvironment = environment;
            var used = 0;
            // font-size first: em and a percentage in its math refer to the parent's size, and every other
            // math value refers to this element's final font-size, known once its font-size declaration won.
            X.MathParentFontSize = parent.FontSize; X.MathRootFontSize = rootFontSize;
            X.MathElementFontSize = parent.FontSize;
            for (var pass = 0; pass < 2; pass++)
            {
                if (pass == 1) X.MathElementFontSize = ElementFontSize();
                foreach (var pending in pendingDeclarations)
                {
                    if ((pending.Shared.Name == "font-size") != (pass == 0)) continue;
                    foreach (var substituted in Substitute(pending, environment, element.Name))
                    {
                        if (used == substitutionSlots.Count) substitutionSlots.Add(new CssDeclaration.Slot());
                        Offer(substitutionSlots[used++].Retarget(substituted, pending.Order, pending.Offset), pending.Inline, pending.Specificity, pending.Layer);
                    }
                }
            }
        }

        // The physical order of the stylesheet layers, before importance reverses their priority.
        int SourceLayer(Winner winner) => !winner.Declaration.Important ? winner.Layer
            : winner.Layer == int.MinValue ? int.MaxValue : layerCount - winner.Layer;

        Winner? RollBack(Winner rolling)
        {
            // For table spacing, rollback excludes the current source layer before selecting
            // the next cascade winner. Inline rollback leaves all stylesheet layers eligible.
            var rollsBackSpacing = rolling.Declaration.Property == CssProperty.BorderSpacing;
            Winner? best = null;
            foreach (var candidate in offered)
            {
                if (candidate.Declaration.Property != rolling.Declaration.Property || candidate.Inline) continue;
                if (rollsBackSpacing
                    ? !rolling.Inline && SourceLayer(candidate) >= SourceLayer(rolling)
                    : candidate.Declaration.Important != rolling.Declaration.Important || candidate.Layer >= rolling.Layer) continue;
                if (best is not { } old || candidate.Beats(old)) best = candidate;
            }
            return best;
        }

        // Animations show their time-zero keyframe state: declarations of the animations origin, above every
        // normal declaration and below !important ones.
        if (HasKeyframes && extras?.Animation[0] is not null && AnimationState(element.Name) is { } shown)
            foreach (var declaration in shown) Offer(declaration, true, new CssSpecificity(int.MaxValue, 0, 0), int.MaxValue);

        // The element's computed font size from the font-size declaration that won so far.
        double ElementFontSize()
        {
            Winner? size = winners[(int)CssProperty.FontSize];
            // With no author font-size the user-agent one applies (a heading's 2em, small, big).
            if (size is null && UserAgentStyleSheet.Properties.Contains(CssProperty.FontSize))
                size = userAgentWinners[UserAgentStyleSheet.Slot(CssProperty.FontSize)];
            if (size is not { } chosen || chosen.Declaration.Value is "revert" or "revert-layer")
                return defaults.FontSize;
            return CssDeclarations.Apply(defaults with { }, parent, initial, chosen.Declaration, paragraph, rootFontSize).FontSize;
        }
        // A winning revert computes the property as if the author origin declared nothing for it: the
        // user-agent defaults below apply, or inheritance. Chrome 158 also discards the presentational
        // hints (the list type attribute, the hidden attribute's display:none) for such a property.
        // revert-layer rolls back to the declarations of the layers below the declaration's own, where
        // Chrome keeps those hints, so it only replaces the winner.
        if (extras is not null) CheckUnplacedOffsets(extras.Unplaced);
        var displayReverted = false;
        for (var index = 0; index < winners.Length; index++)
        {
            while (winners[index] is { Declaration.Value: "revert-layer" } rolling) winners[index] = RollBack(rolling);
            if (index == (int)CssProperty.BorderSpacing && spacingHint is not null)
            {
                // The attribute sits below all author layers and above the user-agent default.
                // A winning revert still discards it with the rest of the author origin.
                winners[index] ??= new Winner(spacingHint, false, default);
            }
            if (winners[index] is not { Declaration.Value: "revert" or "revert-layer" } reverted) continue;
            winners[index] = null;
            if (reverted.Declaration.Value == "revert-layer") continue;
            if (index == (int)CssProperty.Display) displayReverted = true;
            if (index == (int)CssProperty.ListStyleType) listTypeHint = null;
        }
        // The user-agent declarations decide every property the author origin left alone (or reverted).
        // The type attribute's marker is a presentational hint: below the author, above this sheet.
        var userAgentProperties = UserAgentStyleSheet.Properties;
        for (var slot = 0; slot < userAgentProperties.Length; slot++)
        {
            var index = (int)userAgentProperties[slot];
            if (winners[index] is null && userAgentWinners[slot] is { } userAgent
                && !(index == (int)CssProperty.ListStyleType && listTypeHint is not null))
                winners[index] = userAgent;
        }
        RefuseUnpaintedEffects();
        // defaults is the shared parent style, a tag-defaults copy shared with earlier siblings, or
        // (defaultsOwned) a private copy the reader made for this element. Text declarations are
        // applied to one private copy, made on the first one if the reader did not make it; shared
        // styles are never assigned (see TextStyle).
        var style = defaults;
        var styleOwned = defaultsOwned;
        // Every element starts from the CSS initial box: the user-agent sheet's declarations (the
        // quote and list insets, the table cell padding, the list marker) arrive below as the lowest
        // cascade origin, and author CSS overrides each side normally. CSS-wide initial resets to
        // this zero-margin ordinary box.
        var box = BoxStyle.Initial;
        // Other elements propagate the inherited marker type, including li and nested panels. Copy
        // the box only when a marker setting actually differs. The HTML type attribute is a
        // presentational hint: it replaces the user-agent default and loses to every author declaration.
        // A details' first summary starts with the disclosure triangle (list-style: inside disclosure-closed).
        var markerKind = listTypeHint ?? (uaSubject == "summary" ? ListMarkerKind.Disclosure : parentBox.MarkerKind);
        // All of this element's declarations are applied to one private copy, made on the first
        // change; shared boxes (Initial, the parent's) are never assigned (see BoxStyle).
        var owned = false;
        BoxStyle Own()
        {
            if (!owned) { box = box with { }; owned = true; }
            return box;
        }
        // A summary's marker is inside (list-style: inside disclosure-closed).
        var markerInside = uaSubject == "summary" || parentBox.MarkerInside;
        if (box.MarkerKind != markerKind || box.MarkerInside != markerInside)
        {
            Own().MarkerKind = markerKind;
            box.MarkerInside = markerInside;
        }
        // A string marker's text and quotes are inherited with the marker kind (the rarely set part of the box).
        var markerString = markerKind == ListMarkerKind.String && listTypeHint is null ? parentBox.MarkerString : null;
        if (box.MarkerString != markerString || box.Quotes != parentBox.Quotes)
        {
            Own().MarkerString = markerString;
            box.Quotes = parentBox.Quotes;
        }
        // An element whose box declarations, parent box, element name, root font size and computed
        // font size and colour match an earlier element's computes the same box, so it shares that
        // published (immutable) box instead of a private copy: every cell of a table column usually
        // repeats one style. FontSize and Color precede every box property in the enum, and no other
        // declaration changes them, so they are final at the first box declaration. A cached box was
        // stored only after its whole computation succeeded, so skipped box declarations cannot fail.
        // A value in ex, ch, lh or rlh depends on the element's font and line height, which the box cache
        // key does not hold: such an element is computed on its own and never shares or fills the cache.
        var metricUnits = false;
        for (var index = 0; index < winners.Length && !metricUnits; index++)
            metricUnits = winners[index] is { } metric && metric.Declaration.Property < CssProperty.Custom
                && CssBoxValues.HasFontMetricTerm(metric.Declaration.Value);
        // An inline-table carries its parent's first-line indent and alignment, which the box cache
        // key does not hold; compute it per element so sibling inline tables cannot share those fields.
        var inlineTableBox = winners[(int)CssProperty.Display] is { Declaration.Value: "inline-table" };
        var boxChecked = metricUnits || inlineTableBox; var boxShared = false; var boxKey = 0;
        // An element whose text declarations all come from the user-agent sheet, on a shared parent
        // style, computes the same text style as an earlier sibling of its name: it shares that style
        // (the user-agent sheet gives every paragraph the same margins, every b the same weight).
        var userAgentTextOnly = !defaultsOwned; var userAgentTextStyle = false;
        for (var index = 0; index < winners.Length && userAgentTextOnly; index++)
            if (winners[index] is { } text && !WritesBox(subject, text.Declaration.Property)
                && text.Declaration.Property != CssProperty.Content && !text.UserAgent)
                userAgentTextOnly = false;
        var userAgentTextKey = new UserAgentTextKey(defaults, uaSubject, rootFontSize, userAgentMatched);
        if (userAgentTextOnly && userAgentTextStyles.TryGetValue(userAgentTextKey, out var sharedText))
        {
            style = sharedText;
            userAgentTextStyle = true;
        }
        for (var index = 0; index < winners.Length; index++)
        {
            // font-family is resolved right after font-size, before line-height and every length that
            // reads the element's font size: Chrome may resize the text when its family becomes, or
            // stops being, exactly the generic monospace.
            if (index == (int)CssProperty.FontSize + 1 && !userAgentTextStyle)
                style = ResolveFontFamily(style, ref styleOwned, parent, initial,
                    winners[(int)CssProperty.FontFamily], paragraph, elementOffset);
            if (winners[index] is not { } winner) continue;
            var declaration = winner.Declaration;
            if (declaration.Property is CssProperty.Content or CssProperty.FontFamily || declaration.Property >= CssProperty.Resize) continue;
            if (userAgentTextStyle && !WritesBox(subject, declaration.Property)) continue;
            CssBoxValues.Metrics = metricUnits && declaration.Property != CssProperty.FontSize
                ? FontMetricScales(style, initial, elementOffset,
                    declaration.Property == CssProperty.LineHeight ? parent : style) : null;
            if (WritesBox(subject, declaration.Property))
            {
                if (boxShared) continue;
                if (!boxChecked)
                {
                    boxChecked = true;
                    boxKey = BoxKey(uaSubject, subject, parentBox, rootFontSize, style.FontSize, style.Color, listTypeHint, index);
                    if (computedBoxes.TryGetValue(boxKey, out var computed) && SameBoxInputs(computed, uaSubject, subject,
                        parentBox, rootFontSize, style.FontSize, style.Color, listTypeHint, index))
                    {
                        box = computed.Box;
                        boxShared = true;
                        continue;
                    }
                }
            }
            if (declaration.Property == CssProperty.Display && subject is "img" or "svg")
            {
                Own().DisplayBlock = declaration.Value is "block" or "table";
                box.DisplayNone = declaration.Value == "none";
            }
            else if (declaration.Property == CssProperty.Display && FooterDisplay(subject, declaration))
            {
                var rowGroup = declaration.Value == "table-row-group";
                if (box.RowGroupFooter != rowGroup) Own().RowGroupFooter = rowGroup;
            }
            else if (declaration.Property == CssProperty.Display)
            {
                Own().DisplayNone = declaration.Value == "none";
                var display = declaration.Value switch
                {
                    "flex" or "inline-flex" => BoxDisplay.Flex,
                    "grid" or "inline-grid" => BoxDisplay.Grid,
                    _ => BoxDisplay.Block
                };
                var part = pseudo != CssPseudoElement.None || !HtmlDocumentReader.PanelDisplayHost(element.Name) ? TablePart.None
                    : declaration.Value switch { "table" => TablePart.Table, "table-row" => TablePart.Row, "table-cell" => TablePart.Cell, _ => TablePart.None };
                var plainItem = subject == "li" && declaration.Value == "block";
                if (box.Flex.TablePart != part || box.Flex.PlainItem != plainItem) box.Flex = box.Flex with { TablePart = part, PlainItem = plainItem };
                var inlineTable = subject == "table" && declaration.Value == "inline-table";
                CssLength? inlineIndent = inlineTable ? parent.FirstLineIndent : null;
                var inlineAlign = inlineTable ? parent.Alignment : TextAlignment.Left;
                if (box.Flex.Display != display || box.Flex.InlineTable != inlineTable
                    || box.Flex.InlineTableIndent != inlineIndent || box.Flex.InlineTableAlign != inlineAlign)
                    box.Flex = box.Flex with
                    {
                        Display = display, InlineTable = inlineTable,
                        InlineTableIndent = inlineIndent, InlineTableAlign = inlineAlign
                    };
            }
            else if (declaration.Property == CssProperty.ListStyleType)
            {
                Own().MarkerKind = declaration.Value switch
                {
                    "inherit" or "unset" => parentBox.MarkerKind,
                    "initial" => ListMarkerKind.Disc,
                    _ => ListMarkerTypes.Parse(declaration.Value, declaration.Offset)
                };
                box.MarkerString = box.MarkerKind != ListMarkerKind.String ? null
                    : declaration.Value is "inherit" or "unset" ? parentBox.MarkerString : declaration.Value;
            }
            else if (declaration.Property == CssProperty.ListStylePosition)
                Own().MarkerInside = declaration.Value switch
                {
                    "inherit" or "unset" => parentBox.MarkerInside,
                    "initial" or "outside" => false,
                    "inside" => true,
                    _ => throw new InvalidOperationException("Unvalidated list marker position.")
                };
            else if (declaration.Property == CssProperty.VerticalAlign && (subject is "img" or "svg" || inlineBox || inlineLevel))
                Own().InlineAlign = declaration.Value is "inherit" ? parentBox.InlineAlign
                    : declaration.Value is "initial" or "unset" ? default
                    : InlineVerticalAlign.TryParse(declaration.Value, out var inlineAlign, style.FontSize, rootFontSize)
                        ? inlineAlign
                        : throw new InvalidOperationException("Unvalidated inline vertical alignment.");
            else if (declaration.Property == CssProperty.VerticalAlign)
            {
                Own().VerticalAlign = declaration.Value switch
                {
                    "inherit" => parentBox.VerticalAlign,
                    "initial" or "unset" or "top" or "baseline" => CellVerticalAlign.Top,
                    "middle" => winner.UserAgent ? CellVerticalAlign.DefaultMiddle : CellVerticalAlign.Middle,
                    "bottom" => CellVerticalAlign.Bottom,
                    _ => throw new InvalidOperationException("Unvalidated table-cell vertical alignment.")
                };
                // baseline is how cells are aligned without the declaration.
                if (HtmlDocumentReader.PanelDisplayHost(element.BoxName)) box.VerticalAlignSet = declaration.Value is "top" or "middle" or "bottom";
            }
            else if ((BreakBox(subject) || subject is "tr" or "hr")
                && declaration.Property is (CssProperty.BreakBefore or CssProperty.BreakAfter))
            {
                // avoid is recorded after the cascade (AvoidBreakBefore/After); it forces nothing.
                var value = declaration.Value switch
                {
                    "page" => true,
                    "auto" or "initial" or "unset" or "avoid" or "column" or "avoid-column" => false,
                    "inherit" => declaration.Property == CssProperty.BreakBefore
                        ? parentBox.BreakBefore : parentBox.BreakAfter,
                    _ => throw new InvalidOperationException("Unvalidated report-panel page break.")
                };
                if (declaration.Property == CssProperty.BreakBefore) Own().BreakBefore = value;
                else Own().BreakAfter = value;
            }
            else if (subject is "td" or "th" && declaration.Property is (CssProperty.BreakBefore or CssProperty.BreakAfter))
            {
                // A cell's forced break is its row's, as in Chrome (measured on every cell of a row, both
                // properties); TableMarkup reads it.
                var value = declaration.Value switch
                {
                    "page" => true,
                    "inherit" => declaration.Property == CssProperty.BreakBefore ? parentBox.BreakBefore : parentBox.BreakAfter,
                    _ => false
                };
                if (declaration.Property == CssProperty.BreakBefore) Own().BreakBefore = value;
                else Own().BreakAfter = value;
            }
            else if (declaration.Property == CssProperty.BreakInside)
                Own().AvoidBreakInside = declaration.Value switch
                {
                    "avoid" or "avoid-page" => true,
                    "auto" or "initial" or "unset" or "avoid-column" => false,
                    "inherit" => parentBox.AvoidBreakInside,
                    _ => throw new InvalidOperationException("Unvalidated break-inside.")
                };
            else if (declaration.Property == CssProperty.BackgroundClip)
            {
                // The background shorthand resets the clip on every element that sets one: skip the
                // private box copy when nothing changes.
                var clip = declaration.Value switch
                {
                    "inherit" => parentBox.BackgroundClip,
                    "padding-box" => BackgroundClip.PaddingBox,
                    "content-box" => BackgroundClip.ContentBox,
                    _ => BackgroundClip.BorderBox
                };
                if (box.BackgroundClip != clip) Own().BackgroundClip = clip;
            }
            else if (declaration.Property == CssProperty.BackgroundImage)
            {
                switch (BackgroundImageOf(declaration, parentBox, subject, pseudo, inlineBox, StyledControl(element.Name), rootFontSize, style))
                {
                    case LinearGradient gradient: Own().Gradient = gradient; break;
                    case BackgroundImage image: Own().BackgroundImage = image; break;
                }
            }
            else if (declaration.Property is CssProperty.BackgroundSize or CssProperty.BackgroundPosition or CssProperty.BackgroundRepeat) { }
            else if (CssDeclarations.IsBoxProperty(declaration.Property))
                CssDeclarations.ApplyBox(Own(), parentBox, declaration, rootFontSize, style.FontSize,
                    style.Color, options.QuirksMode);
            else if ((subject is ("div" or "section" or "article" or "header" or "footer" or "main" or "nav" or "aside" or "hgroup" or "search" or "blockquote" or "figure" or "figcaption" or "address" or "dl" or "dt" or "dd" or "hr"
                    or "ul" or "ol" or "menu" or "li" or "table" or "body")
                    || StyledControl(element.Name) || subject is "img" or "svg")
                && declaration.Property is (CssProperty.MarginTop or CssProperty.MarginBottom))
                CssDeclarations.ApplyPanelVerticalMargin(Own(), parentBox, declaration,
                    rootFontSize, style.FontSize);
            else
            {
                // html font-size:rem refers to the initial size; other rem
                // text metrics use the newly computed root font on html.
                // FontSize precedes these properties in the fixed enum.
                var computedRoot = subject == "html"
                    && declaration.Property is (CssProperty.LineHeight
                        or CssProperty.TextIndent or CssProperty.LetterSpacing
                        or CssProperty.WordSpacing or CssProperty.TextDecorationThickness
                        or CssProperty.TextUnderlineOffset)
                    ? style.FontSize : rootFontSize;
                // Explicit paragraph/heading margin/break:inherit must read
                // the direct panel's computed BoxStyle. Neither property is
                // inherited by default; do not change anonymous text or the
                // normal reset of non-inherited paragraph declarations.
                var hasReportPanelParent = paragraph && path.Count > 1 &&
                    path[^2].BoxName is ("div" or "section" or "article" or "header" or "footer" or "main" or "nav" or "aside" or "hgroup" or "search" or "blockquote" or "figure" or "figcaption" or "address" or "dl" or "dt" or "dd");
                var inheritedParent = hasReportPanelParent &&
                    declaration.Property is (CssProperty.MarginTop or CssProperty.MarginBottom)
                    ? parent with { MarginBefore = parentBox.MarginTop.IsPercent ? 0 : parentBox.MarginTop.Value,
                        MarginAfter = parentBox.MarginBottom.IsPercent ? 0 : parentBox.MarginBottom.Value,
                        PercentMarginBefore = parentBox.MarginTop.IsPercent ? parentBox.MarginTop : null,
                        PercentMarginAfter = parentBox.MarginBottom.IsPercent ? parentBox.MarginBottom : null }
                    : hasReportPanelParent &&
                        declaration.Property is (CssProperty.BreakBefore or CssProperty.BreakAfter)
                        ? parent with { BreakBefore = parentBox.BreakBefore,
                            BreakAfter = parentBox.BreakAfter }
                        : parent;
                if (!styleOwned) { style = style with { }; styleOwned = true; }
                CssDeclarations.Apply(style, inheritedParent, initial, declaration,
                    paragraph || winner.UserAgent || reportTextFlowHost && declaration.Property is CssProperty.TextIndent
                        || cellTextIndentHost && declaration.Property is CssProperty.TextIndent
                        || subject is "hr" && declaration.Property is (CssProperty.BreakBefore or CssProperty.BreakAfter), computedRoot);
            }
        }
        if (box.BackgroundClip == BackgroundClip.ContentBox && (box.PaddingTop.IsPercent || box.PaddingRight.IsPercent
                || box.PaddingBottom.IsPercent || box.PaddingLeft.IsPercent))
            throw new FactsPdfException("FPDF1201",
                "background-clip:content-box with a percentage padding is not supported.",
                winners[(int)CssProperty.BackgroundClip]?.Declaration.Offset ?? elementOffset);
        if (!userAgentTextStyle && parent.Decoration != TextDecoration.None)
            DecorationPropagation.Resolve(ref style, ref styleOwned, parent, DecorationPropagation.DeclaredLines(
                winners[(int)CssProperty.TextDecoration] is { } decorationWinner ? decorationWinner.Declaration.Value : null,
                winners[(int)CssProperty.TextDecoration]?.Declaration.Offset ?? elementOffset, parent), elementOffset);
        if (userAgentTextOnly && !userAgentTextStyle && styleOwned && userAgentTextStyles.Count < MaxUserAgentTextStyles)
            userAgentTextStyles[userAgentTextKey] = style;
        // text-transform follows the case rules of the element's language (its lang, else the nearest
        // ancestor's). Applied after the shared user-agent styles, whose siblings may differ in lang, and
        // only to text that transforms, so other styles are unchanged.
        if (style.Transform != TextTransform.None)
        {
            var caseLanguage = UnicodeCaseMapping.LanguageOf(ElementLanguage(path));
            if (caseLanguage != style.CaseLanguage) { style = style with { CaseLanguage = caseLanguage }; styleOwned = true; }
        }
        if (box.HasRoundedCorners && box.Outline.EffectiveWidth > 0)
            throw new FactsPdfException("FPDF1201",
                "Rectangular report outlines cannot be combined with rounded corners.",
                winners[(int)CssProperty.OutlineStyle]?.Declaration.Offset ?? elementOffset);
        // Chrome cuts the content of a table or cell to its rounded padding edge; here a table does not clip and a cell clips square.
        if (subject is "table" or "td" or "th" && box.HasRoundedCorners && box.OverflowX is (OverflowKind.Hidden or OverflowKind.Clip))
            throw new FactsPdfException("FPDF1201",
                "overflow:hidden and overflow:clip on a table or cell with rounded corners are not supported.",
                winners[(int)CssProperty.OverflowX]?.Declaration.Offset ?? elementOffset);
        // These boxes draw no border, so only one without a used width, as resets leave it, is accepted.
        if ((cellParagraph || subject is "html" or "col" or "colgroup") && (box.HasBorder || subject is "col" or "colgroup"
            && (box.BorderTop.Hidden || box.BorderRight.Hidden || box.BorderBottom.Hidden || box.BorderLeft.Hidden)))
            throw new FactsPdfException("FPDF1201",
                $"A border is not supported on {(cellParagraph ? "table cell paragraphs" : subject == "html" ? "html" : "the columns of a table with collapsed borders")}.",
                BorderOffset(elementOffset));
        CssBoxValues.Metrics = null;
        if (boxChecked && !boxShared && !metricUnits && !inlineTableBox && owned && computedBoxes.Count < MaxComputedBoxes)
            computedBoxes[boxKey] = new ComputedBox(subject, parentBox, rootFontSize, style.FontSize, style.Color,
                listTypeHint, BoxWrites(subject), winners[(int)CssProperty.VerticalAlign] is { UserAgent: true }, box);
        // break-before/break-after:avoid, kept apart from the box cache (which keys box declarations
        // only): paragraphs and headings take their forced breaks on the text style, so the flags are
        // set here for every block that may carry them. Neither is inherited.
        var avoidBefore = AvoidsBreak(winners[(int)CssProperty.BreakBefore], parentBox.AvoidBreakBefore);
        var avoidAfter = AvoidsBreak(winners[(int)CssProperty.BreakAfter], parentBox.AvoidBreakAfter);
        var columnBreak = winners[(int)CssProperty.BreakBefore]?.Declaration.Value is "column" or "avoid-column"
            || winners[(int)CssProperty.BreakAfter]?.Declaration.Value is "column" or "avoid-column"
            || winners[(int)CssProperty.BreakInside]?.Declaration.Value is "avoid-column" or "avoid-page";
        if (box.AvoidBreakBefore != avoidBefore || box.AvoidBreakAfter != avoidAfter || box.HasColumnBreak != columnBreak)
        {
            box = box with { };
            box.AvoidBreakBefore = avoidBefore;
            box.AvoidBreakAfter = avoidAfter;
            box.HasColumnBreak = columnBreak;
        }
        // Chrome's quirks mode drops the user-agent margin above a paragraph, heading, list, quote or
        // preformatted block at the start of the body or a cell, and the one below a paragraph at the end.
        var quirkyTop = options.QuirksMode && winners[(int)CssProperty.MarginTop] is { UserAgent: true }
            && subject is "p" or "blockquote" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "ul" or "ol" or "menu" or "dir"
                or "dl" or "pre" or "listing" or "xmp" or "plaintext";
        var quirkyBottom = options.QuirksMode && subject == "p" && winners[(int)CssProperty.MarginBottom] is { UserAgent: true };
        var quirkContainer = options.QuirksMode && subject == "body";
        if (box.QuirkyMarginTop != quirkyTop || box.QuirkContainer != quirkContainer)
        {
            box = box with { };
            box.QuirkyMarginTop = quirkyTop;
            box.QuirkContainer = quirkContainer;
        }
        if (style.QuirkyMarginBefore != quirkyTop || style.QuirkyMarginAfter != quirkyBottom)
            style = style with { QuirkyMarginBefore = quirkyTop, QuirkyMarginAfter = quirkyBottom };
        // A paragraph's break-after:avoid also marks its text style (KeepWithNext), which only the
        // bounded heading keep reads (headings outside lists): elsewhere the box flag above is the avoid.
        if (style.KeepWithNext && paragraph
            && (!HeadingKeep.IsHeading(subject) || AnyElement(path, e => e.BoxName is "ol" or "ul" or "menu" or "li")))
            style = style with { KeepWithNext = false };
        // The fieldset's border is the sheet's 2px #f0f0f0 as a groove (two bands, the outer one darker,
        // as Chrome paints ThreeDFace), and the iframe's is its inset: the sheet gives the two tones as
        // border colours, which only fit black text and the sheet's own colours.
        if (uaSubject == "fieldset")
        {
            BorderEdge Groove(BorderEdge edge, CssProperty style) => winners[(int)style] is { UserAgent: true } && edge.Pattern == BorderPattern.Solid
                ? edge with { Pattern = BorderPattern.Groove } : edge;
            box = box with
            {
                BorderTop = Groove(box.BorderTop, CssProperty.BorderTopStyle), BorderRight = Groove(box.BorderRight, CssProperty.BorderRightStyle),
                BorderBottom = Groove(box.BorderBottom, CssProperty.BorderBottomStyle), BorderLeft = Groove(box.BorderLeft, CssProperty.BorderLeftStyle)
            };
        }
        else if (uaSubject == "iframe-borderless" && winners[(int)CssProperty.BorderTopStyle] is { UserAgent: true })
            box = box with { BorderTop = BorderEdge.Initial, BorderRight = BorderEdge.Initial, BorderBottom = BorderEdge.Initial, BorderLeft = BorderEdge.Initial };
        else if (uaSubject == "hr-noshade" && winners[(int)CssProperty.BorderTopStyle] is { UserAgent: true })
        {
            // The noshade attribute replaces the sheet's two-tone hr border with a flat gray solid rule
            // and a gray background, still below every author declaration.
            var gray = new Rgb(128 / 255d, 128 / 255d, 128 / 255d);
            BorderEdge Flat(BorderEdge edge, CssProperty style, CssProperty color) => winners[(int)style] is { UserAgent: true }
                ? edge with { Pattern = BorderPattern.Solid, Color = winners[(int)color] is { UserAgent: true } ? gray : edge.Color }
                : edge;
            box = box with
            {
                BackgroundColor = box.BackgroundColor ?? (winners[(int)CssProperty.BackgroundColor] is null ? gray : box.BackgroundColor),
                BorderTop = Flat(box.BorderTop, CssProperty.BorderTopStyle, CssProperty.BorderTopColor),
                BorderRight = Flat(box.BorderRight, CssProperty.BorderRightStyle, CssProperty.BorderRightColor),
                BorderBottom = Flat(box.BorderBottom, CssProperty.BorderBottomStyle, CssProperty.BorderBottomColor),
                BorderLeft = Flat(box.BorderLeft, CssProperty.BorderLeftStyle, CssProperty.BorderLeftColor)
            };
        }
        // The iframe's user-agent border is Chrome's 2px inset: its currentcolor two tones are #9a9a9a and
        // #eeeeee whatever the text colour (the sheet's colours), and an author colour is shaded as inset.
        else if (uaSubject == "iframe")
        {
            BorderEdge Inset(BorderEdge edge, CssProperty style, CssProperty color) =>
                winners[(int)style] is { UserAgent: true } && winners[(int)color] is { UserAgent: false } && edge.Pattern == BorderPattern.Solid
                    ? edge with { Pattern = BorderPattern.Inset } : edge;
            box = box with
            {
                BorderTop = Inset(box.BorderTop, CssProperty.BorderTopStyle, CssProperty.BorderTopColor),
                BorderRight = Inset(box.BorderRight, CssProperty.BorderRightStyle, CssProperty.BorderRightColor),
                BorderBottom = Inset(box.BorderBottom, CssProperty.BorderBottomStyle, CssProperty.BorderBottomColor),
                BorderLeft = Inset(box.BorderLeft, CssProperty.BorderLeftStyle, CssProperty.BorderLeftColor)
            };
        }
        // The HTML hidden attribute is the user-agent rule [hidden]{display:none}, below every author
        // declaration, so an author display:block still shows the element. Applied after the box cache
        // is filled and on a fresh copy, so a cached or shared box never carries it to another element.
        if (hidden && !displayReverted && winners[(int)CssProperty.Display] is null && !box.DisplayNone)
            box = box with { DisplayNone = true };
        // A will-change that makes the box a containing block is not kept in the cascade: any such declaration
        // on the element counts, whatever a later one says. On a fresh copy, like hidden above.
        if (pseudo == CssPseudoElement.None && (inlineDeclarations.ContainsHint || HintedContainingBlock(path)) != box.ContainsHint)
            box = box with { ContainsHint = !box.ContainsHint };
        return (style, box);
    }

    private int BorderOffset(int fallback)
    {
        for (var side = CssProperty.BorderTopStyle; side <= CssProperty.BorderLeftStyle; side++)
            if (winners[(int)side] is { UserAgent: false } style) return style.Declaration.Offset;
        return fallback;
    }

    // The elements display:none removes (see Compute): everything with a box or inline content of its own
    // but html and body; table parts and svg content are none of these names.
    private static bool DisplayNoneHost(string subject) =>
        (HtmlDocumentReader.ParagraphTag(subject) || HtmlDocumentReader.Container(subject) || HtmlDocumentReader.InlineTag(subject)
            || subject is "img" or "svg" or "hr" or "table" or "tr" or "td" or "th")
        && subject is not ("html" or "body");

    // html{display:flex} only centres a body narrower than the page in a browser window; the
    // layout accepts it where the body fills the page width, where every flex container property
    // places nothing (one item, no free space, the line as tall as the item).
    // The elements that can be multi-column containers (MultiColumnLayout).
    private static bool ColumnContainer(string name) => name is "div" or "section" or "article" or "header" or "footer"
        or "main" or "nav" or "aside" or "hgroup" or "search" or "blockquote" or "figure" or "figcaption" or "address"
        or "dl" or "dt" or "dd" or "body" or "p" or "pre";

    private static bool ReportPanel(string subject) =>
        subject is "div" or "section" or "article" or "header" or "footer" or "main" or "nav" or "aside" or "hgroup" or "search"
            or "blockquote" or "figure" or "figcaption" or "address" or "dl" or "dt" or "dd";

    // The custom properties of the html element, which @page and its margin boxes inherit.
    private CssCustomEnvironment rootEnvironment = CssCustomEnvironment.Empty;

    private CssDeclaration[] PageSubstitute(CssDeclaration declaration, double parentFontSize, double fontSize, double rootFontSize)
    {
        (X.MathParentFontSize, X.MathElementFontSize, X.MathRootFontSize) = (parentFontSize, fontSize, rootFontSize);
        return Substitute(new Deferral(declaration, declaration.Order, declaration.Offset, false, default), rootEnvironment, "html");
    }

    private TextStyle PageFamily(TextStyle style, TextStyle parent, TextStyle initial, CssDeclaration? family)
    {
        var owned = false;
        return ResolveFontFamily(style, ref owned, parent, initial, family is null ? null : new Winner(family, false, default, 0), paragraph: false, family?.Offset ?? -1);
    }

    /// <summary>
    /// Applies the element's font-family winner (resolved against the registered families, generic
    /// mappings and @font-face rules), then Chrome's monospace font size rule. Blink keeps a 13px
    /// default for fixed-pitch text beside the 16px proportional one: a font size that is not an
    /// absolute length, on text whose family list is exactly the generic monospace, takes its keyword
    /// from the 13px row of the keyword table (FontBuilder::UpdateSpecifiedSize), and when the family
    /// becomes or stops being exactly monospace a size without a keyword is scaled by 13/16 or 16/13
    /// (FontBuilder::CheckForGenericFamilyChange). <c>monospace, monospace</c> is not exactly the
    /// generic, so it keeps the proportional size, as in browsers.
    /// </summary>
    /// <remarks>
    /// The rule follows the family list whether or not monospace is mapped to a registered family: an
    /// unmapped monospace draws from the default chains at Chrome's monospace size, as Chrome sizes its
    /// own monospace face. Chrome's table is for its 16px medium; with another configured
    /// base size there is no Chrome equivalent, and a size the rule would change fails.
    /// </remarks>
    private TextStyle ResolveFontFamily(TextStyle style, ref bool styleOwned, TextStyle parent, TextStyle initial,
        Winner? family, bool paragraph, int elementOffset)
    {
        if (family is { } winner)
        {
            var declaration = winner.Declaration;
            if (declaration.Value is "inherit" or "initial" or "unset")
            {
                if (!styleOwned) { style = style with { }; styleOwned = true; }
                CssDeclarations.Apply(style, parent, initial, declaration, paragraph || winner.UserAgent, initial.FontSize);
            }
            else
            {
                var families = Fonts.List(declaration.Value);
                if (!ReferenceEquals(families, style.Families))
                {
                    if (!styleOwned) { style = style with { }; styleOwned = true; }
                    style.Families = families;
                }
            }
        }
        var monospace = style.Families is { IsGenericMonospaceOnly: true };
        var parentMonospace = parent.Families is { IsGenericMonospaceOnly: true };
        if (style.FontSizeAbsolute || !monospace && !parentMonospace) return style;
        var size = style.SizeKeyword != FontSizeKeyword.None ? InlineCss.KeywordPoints(style.SizeKeyword, monospace)
            : monospace == parentMonospace ? style.FontSize
            : monospace ? style.FontSize * ChromeMonospaceMedium / ChromeMedium
            : style.FontSize * ChromeMedium / ChromeMonospaceMedium;
        if (size == style.FontSize) return style;
        if (initial.FontSize != ChromeMedium)
            throw new FactsPdfException("FPDF1202",
                "font-family: monospace alone takes Chrome's 13px monospace default size, which is defined against its 16px (12pt) medium, and the conversion configures another base font size: give the element an absolute font-size (pt or px) or write font-family: monospace, monospace.",
                family is { UserAgent: false } authored ? authored.Declaration.Offset : elementOffset);
        if (!styleOwned) { style = style with { }; styleOwned = true; }
        style.FontSize = size;
        return style;
    }

    // The lang of the innermost element of the path that sets one, or null.
    private static string? ElementLanguage(IReadOnlyList<CssElement> path)
    {
        for (var d = path.Count - 1; d >= 0; d--)
            if (path[d].Attributes.TryGetValue("lang", out var language)) return language;
        return null;
    }

    // Chrome's default proportional (16px) and fixed-pitch (13px) medium font sizes, in points.
    private const double ChromeMedium = 12, ChromeMonospaceMedium = 9.75;

    // all:initial|inherit|unset names every property, including those that do nothing on this element.
    // Returns true when the keyword leaves the element exactly as it is without the declaration, so the
    // property's own applicability checks need not run: the property does not show on this element
    // (list markers on anything but a list, box properties of inline text) or its value is already what
    // the keyword gives (an inherited property on inline text that unset or inherit keeps inheriting,
    // initial where the parent holds the initial value). It fails where the keyword would change what
    // the element shows and the renderer cannot (an inherited indent, the parent's padding or border on
    // inline text), and returns false for properties the cascade applies on the element as usual.
    private static bool AllChangesNothing(CssDeclaration declaration, string subject, TextStyle parent, BoxStyle parentBox)
    {
        var property = declaration.Property;
        var value = declaration.Value;
        // Paint effects are checked with their own hosts (EffectNoOp).
        if (property is CssProperty.Opacity or CssProperty.Transform or CssProperty.TransformOrigin or CssProperty.BoxShadow
            or CssProperty.Translate or CssProperty.Rotate or CssProperty.Scale) return false;
        // A list marker shows only on a list item, and a list item lies directly in a list.
        if (property is CssProperty.ListStyleType or CssProperty.ListStylePosition
            && subject is not ("ol" or "ul" or "menu" or "li")) return true;
        // Height limits apply to block boxes, rules and images; elsewhere even auto and none are rejected.
        // initial and unset give those, and inherit gives the parent's limit, which must then be none.
        if (property is CssProperty.Height or CssProperty.MinHeight or CssProperty.MaxHeight
            && !(subject is "img" or "svg" or "hr" || HtmlDocumentReader.ParagraphTag(subject)
                || HtmlDocumentReader.Container(subject) && subject is not ("html" or "form" or "details" or "summary" or "fieldset")))
        {
            var inherited = property switch
            {
                CssProperty.Height => parentBox.Height, CssProperty.MinHeight => parentBox.MinHeight, _ => parentBox.MaxHeight
            };
            if (value == "inherit" && inherited is not null)
                throw new FactsPdfException("FPDF1201", $"all:inherit would copy the parent's {declaration.Name} limit to an element that takes none.", declaration.Offset);
            return true;
        }
        // vertical-align places table cell content and inline images; it does nothing on a block or text.
        if (property == CssProperty.VerticalAlign && !CellAlignmentSource(subject) && subject is not ("img" or "svg")
            && !HtmlDocumentReader.InlineTag(subject)) return true;
        if (!HtmlDocumentReader.InlineTag(subject)) return false;
        switch (property)
        {
            case CssProperty.FontSize or CssProperty.FontWeight or CssProperty.FontStyle or CssProperty.Color
                or CssProperty.LineHeight or CssProperty.TextDecoration or CssProperty.TextDecorationColor
                or CssProperty.TextDecorationStyle or CssProperty.TextDecorationThickness
                or CssProperty.TextUnderlineOffset or CssProperty.TextTransform or CssProperty.LetterSpacing
                or CssProperty.WordSpacing or CssProperty.Hyphens or CssProperty.Visibility
                or CssProperty.FontKerning or CssProperty.TextRendering
                // The inherited table properties change nothing on inline text; they only pass on.
                or CssProperty.BorderSpacing or CssProperty.CaptionSide or CssProperty.EmptyCells or CssProperty.Direction:
                return false;
            case CssProperty.TextAlign or CssProperty.TextAlignLast or CssProperty.TextIndent or CssProperty.WhiteSpaceCollapse
                or CssProperty.TextWrapMode or CssProperty.TabSize or CssProperty.LineBreak or CssProperty.OverflowWrap or CssProperty.WordBreak or CssProperty.Orphans or CssProperty.Widows
                or CssProperty.BorderCollapse:
            {
                // Inherited text flow of the block the text sits in: the span keeps inheriting it.
                if (value is "unset" or "inherit") return true;
                var initial = property switch
                {
                    CssProperty.TextAlign => parent.Alignment == TextAlignment.Left,
                    CssProperty.TextAlignLast => parent.LastLineAlignment is null,
                    CssProperty.TextIndent => parent.FirstLineIndent.Value == 0,
                    CssProperty.WhiteSpaceCollapse => !parent.PreserveLineBreaks && !parent.PreserveSpaces && !parent.BreakSpaces,
                    CssProperty.TextWrapMode => !parent.NoWrap,
                    CssProperty.TabSize => parent.TabSize == 8,
                    CssProperty.LineBreak => parent.LineBreak == LineBreakStrictness.Normal,
                    CssProperty.OverflowWrap => !parent.BreakWords && !parent.BreakAnywhere,
                    CssProperty.WordBreak => !parent.BreakAll && !parent.BreakWordsByWordBreak && !parent.KeepAll,
                    CssProperty.Orphans => parent.Orphans == 0,
                    CssProperty.Widows => parent.Widows == 0,
                    _ => !parent.CollapseBorders
                };
                if (initial) return true;
                throw new FactsPdfException("FPDF1201",
                    $"all:initial on inline text would reset the text flow it inherits ({declaration.Name} resets it here), which the report renderer cannot apply to a span.",
                    declaration.Offset);
            }
            default:
                // Every other property is not inherited, so inline text starts at its initial value, which
                // initial and unset give. inherit would copy the parent's padding, border, margin sides,
                // background or outline onto the text, which the renderer cannot draw.
                if (value != "inherit") return true;
                if (parentBox.HasLayoutPaint || parentBox.Outline.EffectiveWidth > 0 || parentBox.HasItems
                    || parentBox.PaddingLeft.Value != 0 || parentBox.PaddingRight.Value != 0
                    || parentBox.PaddingTop.Value != 0 || parentBox.PaddingBottom.Value != 0
                    || parentBox.MarginLeft.Value != 0 || parentBox.MarginRight.Value != 0)
                    throw new FactsPdfException("FPDF1201",
                        "all:inherit would copy the parent's box properties (padding, borders, margins, background, outline or flex item properties) onto inline text, which the report renderer cannot draw.",
                        declaration.Offset);
                return true;
        }
    }

    // Elements whose background colour is painted by the report panel and paragraph box painter, which
    // clips it to the padding or content box.
    private static bool ClipHost(string subject, IReadOnlyList<CssElement> path) =>
        subject is ("p" or "pre" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6"
            or "div" or "section" or "article" or "header" or "footer" or "main" or "nav" or "aside" or "hgroup" or "search" or "blockquote" or "figure" or "figcaption" or "address" or "dl" or "dt" or "dd")
        && !AnyElement(path, e => e.BoxName is "ol" or "ul" or "menu" or "li" or "table" or "tr"
            or "td" or "th" or "thead" or "tbody" or "tfoot");

    // Whether an effect declaration on an element that cannot paint effects changes nothing: the initial
    // value, any transform-origin, or inherit from a parent whose value is the initial one.
    private static readonly CssProperty[] PaintEffectProperties =
        [CssProperty.Opacity, CssProperty.Transform, CssProperty.TransformOrigin, CssProperty.BoxShadow,
            CssProperty.Translate, CssProperty.Rotate, CssProperty.Scale];

    private static bool EffectNoOp(CssDeclaration declaration, BoxStyle parentBox)
    {
        var value = declaration.Value;
        if (declaration.Property == CssProperty.TransformOrigin || value is "initial" or "unset" or "revert" or "revert-layer") return true;
        var effects = value == "inherit" ? parentBox.Effects : null;
        return declaration.Property switch
        {
            CssProperty.Opacity => effects is not null ? effects.Opacity >= 1 : CssEffects.Opacity(value) >= 1,
            CssProperty.Transform => effects is not null ? effects.Transform is null : value == "none",
            CssProperty.Translate => effects is not null ? effects.Translate is null : value == "none",
            CssProperty.Rotate => effects is not null ? effects.Rotate is null : value == "none",
            CssProperty.Scale => effects is not null ? effects.Scale is null : value == "none",
            _ => effects is not null ? effects.Shadows is null
                : CssEffects.VisibleShadows(CssEffects.ShadowLayers(value, declaration.Offset, 16, 16, new Rgb(0, 0, 0)), new Rgb(0, 0, 0)) is null,
        };
    }

    // The boxes position:relative is laid out on: paragraphs, headings and report panels outside lists
    // and tables (the boxes the block flow paints and clips) and body. A pseudo-element's generated box
    // is not one of them, except the block box of a ::before or ::after, which the reader takes out of the flow
    // when it is absolute or fixed and refuses when it is relative.
    private static bool PositionHost(string subject, IReadOnlyList<CssElement> path, CssPseudoElement pseudo) =>
        pseudo is CssPseudoElement.Before or CssPseudoElement.After && subject == "div" && ClipHost(subject, path)
        // An img can be absolute or fixed; the reader refuses a relative one.
        || pseudo == CssPseudoElement.None && subject == "img" && !AnyElement(path, e => e.Name is "ol" or "ul" or "menu" or "li" or "table")
        || pseudo == CssPseudoElement.None && (subject == "body" || ClipHost(subject, path) || OutOfFlowHost(subject, path)
            // Inline boxes support relative top/bottom shifts (Workiva uses them for footnote markers).
            || (HtmlDocumentReader.InlineTag(subject) || subject == "font")
                && !AnyElement(path, e => e.BoxName is "ol" or "ul" or "menu" or "li"));

    /// <summary>A list or table outside lists and tables: it can be absolute, but no other position moves it, so the
    /// reader drops the offsets of one that stays in the flow.</summary>
    internal static bool OutOfFlowHost(string subject, IReadOnlyList<CssElement> path)
    {
        if (subject is not ("table" or "ul" or "ol" or "menu")) return false;
        for (var i = 0; i < path.Count - 1; i++)
            if (path[i].BoxName is "ol" or "ul" or "menu" or "li" or "table") return false;
        return true;
    }

    /// <summary>Whether position:relative was accepted on an element whose box is laid out as static, which an
    /// absolutely positioned descendant would still refer to.</summary>
    internal bool IgnoredRelative { get; private set; }

    /// <summary>Whether a will-change read where its element is not known makes a box a containing block.</summary>
    internal bool WillChangeContains => budget.WillChangeContains;

    private bool HintedContainingBlock(IReadOnlyList<CssElement> path)
    {
        if (budget.WillChangeHosts is not { } hosts) return false;
        foreach (var selectors in hosts)
            foreach (var selector in selectors)
            {
                if (selector.PseudoElement != CssPseudoElement.None) continue;
                // Charged like every other match, so the limits and cancellation hold here too.
                budget.Work(selector.Offset);
                if (selector.Matches(path, budget, Positions)) return true;
            }
        return false;
    }

    /// <summary>Whether margin-top or margin-bottom of the element last computed is auto, which a box in the flow reads as zero.</summary>
    internal bool LastMarginAuto(CssProperty margin) => winners[(int)margin]?.Declaration.Value == "auto";

    // position, an offset or z-index on a box that is never relatively positioned. Such a box is static
    // (relative fails below), and on a static box the offsets move nothing and z-index orders nothing
    // (a flex or grid item's negative z-index is refused by the caller), as in Chrome. The root element is
    // the root stacking context: relative with zero or auto offsets and any z-index change nothing there.
    private static void CheckUnpositioned(CssDeclaration declaration, string subject, bool relativeNoOpHost)
    {
        var value = declaration.Value;
        switch (declaration.Property)
        {
            case CssProperty.Position:
                // The reader never sees this box's position, so an absolute or fixed box would silently stay in flow.
                if (value is "absolute" or "fixed")
                    throw new FactsPdfException("FPDF1202",
                        $"position:{value} takes the box out of the flow and places it in its containing block, which is not supported on this box.",
                        declaration.Offset);
                // A report panel inside a table (where PositionHost is false) may carry relative with
                // no offsets, where it lays out like static; CheckUnplacedOffsets refuses one that would move.
                if (value != "relative" || relativeNoOpHost || subject == "html") return;
                throw new FactsPdfException("FPDF1201",
                    "position:relative is supported on paragraphs, headings, report panels and body outside lists, tables and flex or grid items (and on html without offsets); this box stays static.",
                    declaration.Offset);
            case CssProperty.ZIndex:
                return;
            default:
                if (subject == "html" && value is not ("auto" or "initial" or "unset" or "inherit")
                    && CssDeclarations.Offset(value, declaration.Offset, 16, 16) is { } offset && (offset.Value != 0 || offset.Fixed != 0))
                    throw new FactsPdfException("FPDF1201",
                        "A nonzero box offset on html would move the whole page, which is not supported.", declaration.Offset);
                return;
        }
    }

    // A panel inside a list or table is laid out as static, which is exact for position:relative only
    // while no winning offset moves the box and no negative z-index paints it below its container.
    private static void CheckUnplacedOffsets(Winner?[] unplaced)
    {
        if (unplaced[0] is not { Declaration.Value: "relative" }) return;
        const int zIndex = CssProperty.ZIndex - CssProperty.Position;
        if (unplaced[zIndex] is { Declaration: var order } && order.Value is not ("auto" or "initial" or "unset" or "inherit")
            && CssDeclarations.ZIndex(order.Value, order.Offset) < 0)
            throw new FactsPdfException("FPDF1201",
                "A negative z-index with position:relative is not supported inside a list or table or on generated content.", order.Offset);
        for (var slot = 1; slot < zIndex; slot++)
            if (unplaced[slot] is { Declaration: var offset } && offset.Value is not ("auto" or "initial" or "unset" or "inherit")
                && CssDeclarations.Offset(offset.Value, offset.Offset, 16, 16) is { } length && (length.Value != 0 || length.Fixed != 0))
                throw new FactsPdfException("FPDF1201",
                    "A nonzero box offset with position:relative is not supported inside a list or table; this box stays static.", offset.Offset);
    }

    private static bool RootFlexNoOp(CssDeclaration declaration) =>
        declaration.Property is CssProperty.JustifyContent or CssProperty.AlignItems or CssProperty.FlexDirection
            or CssProperty.FlexWrap or CssProperty.AlignContent or CssProperty.ColumnGap or CssProperty.RowGap;

    private CssCustomEnvironment ResolveCustomProperties(CssCustomEnvironment parent)
    {
        var winning = new Dictionary<string, Deferral>(StringComparer.Ordinal);
        foreach (var candidate in customDeclarations)
            if (!winning.TryGetValue(candidate.Shared.Name, out var old) || candidate.Beats(old))
                winning[candidate.Shared.Name] = candidate;
        var declared = new Dictionary<string, (CssCustomValue Value, int Offset)>(winning.Count, StringComparer.Ordinal);
        foreach (var (name, winner) in winning) declared.Add(name, ((CssCustomValue)winner.Shared.Payload!, winner.Offset));
        return CssVariables.Resolve(parent, declared, budget, syntaxLimits);
    }

    /// <summary>
    /// The declarations a var() declaration compiles to on an element with these computed custom
    /// properties. A reference without a value or fallback, a CSS-wide keyword produced by
    /// substitution, or a substituted value the property does not accept fails with the error the
    /// literal value would give (FPDF1202 for values), located at the var() declaration: the
    /// renderer fails rather than treating the declaration as unset as a browser would. Non-strict
    /// mode treats a declaration that is invalid at computed-value time (a reference without a value
    /// or fallback, or a substituted value that is invalid per the specifications) as unset, as a
    /// browser does, and reports the strict error as a warning; a substituted CSS-wide keyword or a
    /// valid value the renderer does not implement still fails.
    /// </summary>
    private CssDeclaration[] Substitute(Deferral pending, CssCustomEnvironment environment, string element)
    {
        var payload = (CssPendingValue)pending.Shared.Payload!;
        var key = (pending.Shared, environment, payload.Inline ? element : null);
        if (substitutions.TryGetValue(key, out var cached))
        {
            if (cached.Warning is not null) budget.Warnings?.Add(cached.Warning);
            return cached.Declarations;
        }
        var name = payload.Node.Name;
        var values = new List<CssSyntaxComponent>();
        var shape = new CssSubstitution();
        var cacheable = true;
        if (!CssVariables.Substitute(payload.Node.Values, values, ref shape, pending.Offset, 1, budget, syntaxLimits,
                (string reference, out CssVariableValue value) => environment.TryGet(reference, budget, pending.Offset, out value), out var missing))
        {
            var error = new FactsPdfException("FPDF1202",
                $"var({missing}) in '{name}' has no value and no fallback: the custom property is not defined on this element or its ancestors, is initial, is part of a reference cycle or failed its own substitution.",
                pending.Offset);
            return budget.Warnings is null ? throw error : Unset(pending, payload, element, key, error);
        }
        // Math functions and viewport lengths resolve against this element's font sizes and the page
        // area, so a declaration holding one is compiled for every element (never shared by environment).
        var canonicalName = CssSyntaxAdapter.CanonicalName(name.ToLowerInvariant());
        if (CssMath.Contains(values, canonicalName))
        {
            cacheable = false;
            // An expression of the wrong type after substitution (calc(-1 * var(--gutter)) with a
            // unitless zero gutter) is invalid at computed-value time: the declaration is unset.
            try { values = CssMath.Resolve(values, MathContext(canonicalName), canonicalName); }
            catch (FactsPdfException error) when (budget.Warnings is not null && CssMath.IsInvalidCss(error))
            {
                return Unset(pending, payload, element, key, new FactsPdfException(error.Code,
                    $"'{name}: {CssVariables.Text(values)}' after var() substitution: {error.Message[(error.Code.Length + 2)..]}", pending.Offset));
            }
        }
        // A substituted CSS-wide keyword applies as that keyword (Chrome 158), so it compiles like the
        // literal declaration below.
        CssDeclaration[] compiled;
        try
        {
            compiled = CssSyntaxAdapter.CompileKnownDeclarations([payload.Node with { Values = values.ToArray() }], budget,
                payload.HostSelectors, payload.Inline ? element : null, fixedOrder: 1, recover: false);
        }
        catch (FactsPdfException error) when (error.Code != "FPDF1205")
        {
            var reason = error.Message.StartsWith(error.Code + ": ", StringComparison.Ordinal)
                ? error.Message[(error.Code.Length + 2)..] : error.Message;
            var substituted = new FactsPdfException(error.Code,
                $"'{name}: {CssVariables.Text(values)}' after var() substitution: {reason}", pending.Offset);
            if (budget.Warnings is null || error.Code is not ("FPDF1201" or "FPDF1202")
                || !CssSpecValidity.InvalidDeclaration(name, CssSyntaxAdapter.CanonicalName(name.ToLowerInvariant()), values))
            {
                if (!options.SkipUnsupported || error.Code is not ("FPDF1201" or "FPDF1202")) throw substituted;
                // Left out as if it were not written, for every element it applies to, and reported once.
                budget.Warnings!.Add(substituted, skipped: true);
                return [];
            }
            return Unset(pending, payload, element, key, substituted);
        }
        if (cacheable) Cache(key, compiled, null, shape.Nodes);
        return compiled;
    }

    private CssMathContext MathContext(string property)
    {
        var (width, height) = Viewport();
        return property switch
        {
            "font-size" => new(X.MathParentFontSize, X.MathRootFontSize, width, height, X.MathParentFontSize),
            "line-height" => new(X.MathElementFontSize, X.MathRootFontSize, width, height, X.MathElementFontSize),
            _ => new(X.MathElementFontSize, X.MathRootFontSize, width, height, null)
        };
    }

    // The page area (page size less margins) that vw, vh, vmin and vmax are percentages of in print,
    // as Chrome resolves them against the @page size and margins.
    private (double Width, double Height) Viewport()
    {
        if (X.Viewport is { } known) return known;
        var page = PageRules is { } rules
            ? rules.Apply(options, new TextStyle(X.MathRootFontSize, 1.2, new Rgb(0, 0, 0), TextAlignment.Left), geometryOnly: true)
            : options;
        var sides = page.SideMargins ?? new PageMargins(page.Margin, page.Margin, page.Margin, page.Margin);
        return (X.Viewport = (page.PageWidth - sides.Left - sides.Right, page.PageHeight - sides.Top - sides.Bottom)).Value;
    }

    private void Cache((CssDeclaration, CssCustomEnvironment, string?) key, CssDeclaration[] compiled, FactsPdfException? warning, long nodes)
    {
        if (substitutions.Count >= MaxSubstitutions || substitutionNodes + nodes > syntaxLimits.MaxNodes) return;
        substitutions[key] = (compiled, warning);
        substitutionNodes += nodes;
    }

    // A declaration invalid at computed-value time computes as unset (CSS Custom Properties 1,
    // section 3.1): it still wins the cascade, and its longhands take their inherited or initial value.
    private CssDeclaration[] Unset(Deferral pending, CssPendingValue payload, string element,
        (CssDeclaration, CssCustomEnvironment, string?) key, FactsPdfException warning)
    {
        var unset = new CssTokenComponent(new CssSyntaxToken(CssSyntaxTokenKind.Ident, "unset", "unset", new CssSourceSpan(pending.Offset, 0)));
        var compiled = CssSyntaxAdapter.CompileKnownDeclarations([payload.Node with { Values = [unset] }], budget,
            payload.HostSelectors, payload.Inline ? element : null, fixedOrder: 1, recover: false);
        budget.Warnings!.Add(warning);
        Cache(key, compiled, warning, 0);
        return compiled;
    }

    /// <summary>
    /// The author declarations matching an element inside an svg (the last of
    /// <paramref name="path"/>), by the source offset of the first one of each kind that reaches
    /// SVG rendering, or -1. SVG content takes no CSS box, font or text layout, so every other
    /// declaration a browser would apply there (the margin, padding and box-sizing of universal
    /// resets, fonts, text alignment) changes nothing and is ignored. color reaches the paint
    /// through currentColor, display can hide content, and width/height set a rect's geometry; a
    /// declaration whose value holds var() counts as the property it declares. Custom tells whether
    /// a custom property is declared there: SVG paint attributes resolve var() against the svg
    /// element's own computed custom properties (<see cref="SvgColor"/>), so var() fails below it.
    /// </summary>
    internal (int Color, int Display, int Size, bool Custom) SvgContent(IReadOnlyList<CssElement> path, InlineStyle inline)
    {
        var element = path[^1];
        int color = -1, display = -1, size = -1;
        var custom = false;
        void Note(CssDeclaration declaration, int offset)
        {
            budget.Work(offset);
            var property = declaration.Property;
            if (property == CssProperty.Pending && declaration.Payload is CssPendingValue pending)
                property = pending.Node.Name.ToLowerInvariant() switch
                {
                    "color" => CssProperty.Color,
                    "display" => CssProperty.Display,
                    "width" or "height" => CssProperty.Width,
                    _ => property,
                };
            switch (property)
            {
                case CssProperty.Custom: custom = true; break;
                case CssProperty.Color when color < 0: color = offset; break;
                case CssProperty.Display when display < 0: display = offset; break;
                case CssProperty.Width or CssProperty.Height when size < 0 && declaration.Value != "auto": size = offset; break;
            }
        }
        void Match(List<Rule> rules)
        {
            foreach (var rule in rules)
            {
                budget.Work(rule.Selector.Offset);
                if (!rule.Selector.Matches(path, budget, Positions)) continue;
                if (rule.Refused is { } refusal) Refuse(refusal);
                foreach (var declaration in rule.Declarations) Note(declaration, declaration.Offset);
            }
        }
        Match(universal);
        if (types.TryGetValue(element.Name, out var typeRules)) Match(typeRules);
        if (element.Id is not null && ids.TryGetValue(element.Id, out var idRules)) Match(idRules);
        foreach (var name in element.Classes.Names) if (classes.TryGetValue(name, out var classRules)) Match(classRules);
        if (inline.Declarations is { } declarations)
            foreach (var declaration in declarations) Note(declaration, declaration.Offset + inline.OffsetShift);
        return (color, display, size, custom);
    }

    /// <summary>
    /// An SVG paint or color presentation attribute value read as a CSS colour, with the same
    /// syntax and limits as the color property: named colours, #rgb/#rrggbb (opaque alpha only),
    /// rgb()/rgba() and hsl()/hsla() with alpha exactly 1. CSS-wide keywords and !important are
    /// not attribute values. As in Chrome, var() is substituted from the computed custom
    /// properties of the svg element, which is at <paramref name="svgDepth"/> on the element path
    /// (content that declares its own fails before; see <see cref="SvgContent"/>).
    /// </summary>
    internal Rgb SvgColor(string value, int offset, int svgDepth)
    {
        var nodes = ParseSource("color:" + value, offset, declarationsOnly: true).Declarations;
        var compiled = CssSyntaxAdapter.CompileKnownDeclarations(nodes, budget);
        if (compiled.Length == 1 && compiled[0].Property == CssProperty.Pending && !compiled[0].Important)
        {
            var environment = svgDepth < environments.Count ? environments[svgDepth] : CssCustomEnvironment.Empty;
            compiled = Substitute(new Deferral(compiled[0].Shared, compiled[0].Order, compiled[0].Offset, false, default),
                environment, "svg");
        }
        if (compiled.Length != 1 || compiled[0].Property != CssProperty.Color || compiled[0].Important
            || compiled[0].Value is "inherit" or "initial" or "unset" or "currentcolor")
            throw new FactsPdfException("FPDF1103", "SVG colour attributes take a single CSS colour value.", offset);
        return InlineCss.Color(compiled[0].Value, offset);
    }

    // A zero margin or padding on <html>: its used insets are already zero. CSS-wide keywords compute
    // to zero too (the initial value is 0). body has the user-agent margin of 8px, so a zero margin
    // there is a real declaration.
    private static bool RootZeroInset(string element, CssDeclaration declaration)
    {
        var margin = declaration.Property is CssProperty.MarginTop or CssProperty.MarginRight
            or CssProperty.MarginBottom or CssProperty.MarginLeft;
        var padding = declaration.Property is CssProperty.PaddingTop or CssProperty.PaddingRight
            or CssProperty.PaddingBottom or CssProperty.PaddingLeft;
        if (!(element == "html" && (margin || padding))) return false;
        // An auto margin takes the space beside the box, and html is as wide as the page area.
        return declaration.Value is "inherit" or "initial" or "unset" || margin && declaration.Value == "auto"
            || ZeroLength(declaration.Value);
    }

    // The values of common resets (*{min-width:0;max-height:none;text-decoration:none}) that are the initial ones of
    // properties that do not inherit, on elements that accept no other value of them.
    private static bool ResetNoOp(string subject, CssDeclaration declaration)
    {
        var value = declaration.Value;
        var part = subject is "table" or "caption" or "colgroup" or "col" or "thead" or "tbody" or "tfoot" or "tr" or "td" or "th";
        return declaration.Property switch
        {
            CssProperty.MinWidth => part && subject != "table" && (value is "auto" or "initial" or "unset" || ZeroLength(value)),
            CssProperty.MaxWidth => part && subject != "table" && value is "none" or "initial" or "unset",
            CssProperty.Width => subject == "colgroup" && value is "auto" or "initial" or "unset",
            CssProperty.TextDecoration => subject is "img" or "svg" && value is "none" or "initial" or "unset",
            // Without a line, which fails there, the others draw nothing.
            CssProperty.TextDecorationColor or CssProperty.TextDecorationStyle or CssProperty.TextDecorationThickness
                or CssProperty.TextUnderlineOffset => subject is "img" or "svg",
            CssProperty.MarginLeft or CssProperty.MarginRight => part && subject is not ("table" or "caption") && value == "auto",
            _ => false
        };
    }

    // A rule and a col hold no text or table, so the properties that only shape those do nothing there.
    private static bool VoidTextProperty(string subject, CssProperty property) => subject is "hr" or "col"
        && property is CssProperty.LetterSpacing or CssProperty.WordSpacing or CssProperty.TextIndent or CssProperty.TextTransform
            or CssProperty.TextShadow or CssProperty.TextFillColor or CssProperty.TextAlign or CssProperty.TextAlignLast or CssProperty.TextJustify
            or CssProperty.WhiteSpaceCollapse or CssProperty.TextWrapMode or CssProperty.OverflowWrap or CssProperty.WordBreak
            or CssProperty.BorderCollapse or CssProperty.BorderSpacing or CssProperty.CaptionSide or CssProperty.EmptyCells
            or CssProperty.LineBreak or CssProperty.Hyphens or CssProperty.TabSize or CssProperty.TextRendering or CssProperty.FontKerning
            or CssProperty.TextDecoration or CssProperty.TextDecorationColor or CssProperty.TextDecorationStyle
            or CssProperty.TextDecorationThickness or CssProperty.TextUnderlineOffset
        || subject == "col" && property is CssProperty.Color or CssProperty.LineHeight or CssProperty.FontWeight or CssProperty.FontStyle;

    private static bool ZeroLength(string value) =>
        CssBoxValues.TryLength(value, out var length, out _, rootFontSize: 16,
            allowRem: true, elementFontSize: 16, allowEm: true) && length.Value == 0;

    // The declarations Chrome ignores on table parts (Chrome reference pack c11: ovf-tr-tbody, tw-tr-width,
    // h-td-minmax, h-tr-minmax): overflow on rows, row groups and columns, widths on rows and row groups,
    // and min-height/max-height on rows and cells.
    private static bool TablePartNoOp(string subject, CssProperty property) =>
        property is CssProperty.OverflowX or CssProperty.OverflowY or CssProperty.OverflowClipMargin
            && subject is "tr" or "thead" or "tbody" or "tfoot" or "col" or "colgroup"
        || property is CssProperty.Width or CssProperty.MinWidth or CssProperty.MaxWidth
            && subject is "tr" or "thead" or "tbody" or "tfoot"
        || property is CssProperty.MinHeight or CssProperty.MaxHeight
            && subject is "tr" or "td" or "th";

    // The box properties an inline element lays out as an inline box (InlineBox).
    private static bool InlineBoxProperty(CssProperty property) =>
        property is >= CssProperty.PaddingTop and <= CssProperty.PaddingLeft or CssProperty.BackgroundColor
            or CssProperty.BackgroundClip or >= CssProperty.BorderTopWidth and <= CssProperty.BorderLeftColor
            or CssProperty.BorderTopLeftRadius or CssProperty.BorderTopRightRadius or CssProperty.BorderBottomRightRadius or CssProperty.BorderBottomLeftRadius
            or CssProperty.OutlineWidth or CssProperty.OutlineStyle or CssProperty.OutlineColor or CssProperty.OutlineOffset
            or CssProperty.MarginLeft or CssProperty.MarginRight or CssProperty.BoxSizing
            // Relative top/bottom shifts an inline box; offsets without position:relative are ignored statics.
            or >= CssProperty.Position and <= CssProperty.ZIndex;

    // Width, height and the vertical margins do not apply to a non-replaced inline box, so a
    // declaration of them changes nothing and is validated and dropped, as a browser ignores it.
    private static bool InlineNoEffect(CssProperty property) =>
        property is CssProperty.Width or CssProperty.MinWidth or CssProperty.MaxWidth or CssProperty.Height
            or CssProperty.MinHeight or CssProperty.MaxHeight or CssProperty.MarginTop or CssProperty.MarginBottom;

    // Inline text elements lay out no box of their own: a zero margin or padding leaves the text
    // where it is, and a transparent background (also background:none) paints nothing. initial and
    // unset compute to those values; inherit could carry a parent block's inset or fill, so it fails.
    private static bool InlineZeroBox(string element, CssDeclaration declaration)
    {
        if (!HtmlDocumentReader.InlineTag(element)) return false;
        if (declaration.Value is "initial" or "unset") return declaration.Property is CssProperty.BackgroundColor
            or CssProperty.MarginTop or CssProperty.MarginRight or CssProperty.MarginBottom or CssProperty.MarginLeft
            or CssProperty.PaddingTop or CssProperty.PaddingRight or CssProperty.PaddingBottom or CssProperty.PaddingLeft;
        // A colour with zero alpha (#rgb0, #rrggbb00, rgba(..., 0) lowered to hex) paints nothing either.
        if (declaration.Property == CssProperty.BackgroundColor)
            return declaration.Value == "transparent" || declaration.Value is ['#', .. var hex]
                && (hex.Length == 4 && hex[3] == '0' || hex.Length == 8 && hex.EndsWith("00", StringComparison.Ordinal));
        return declaration.Property is CssProperty.MarginTop or CssProperty.MarginRight or CssProperty.MarginBottom
                or CssProperty.MarginLeft or CssProperty.PaddingTop or CssProperty.PaddingRight
                or CssProperty.PaddingBottom or CssProperty.PaddingLeft
            && CssBoxValues.TryLength(declaration.Value, out var length, out _, rootFontSize: 16,
                allowRem: true, elementFontSize: 16, allowEm: true) && length.Value == 0;
    }

    // Report stylesheets restate the table-part display values. A value that names what the table
    // already lays out is accepted and dropped in the cascade: the thead rows repeat on every
    // fragment (table-header-group), tbody rows are placed once in source order
    // (table-row-group), and rows and cells are table-row and table-cell. It is accepted only when
    // the declaration can reach nothing else: a style attribute of that element, or a rule whose
    // every selector names that element as its subject. Otherwise the syntax adapter rejects it while
    // parsing, with the message, location and order every other display value has.
    // A tfoot takes table-footer-group (its initial display: the rows repeat at the foot of every
    // fragment) and table-row-group (the rows are placed once after the body rows).
    internal static string? TablePartDisplayError(string value, CssSelector[]? selectors, string? element)
    {
        // table, table-row and table-cell also make a table of report panels (CssTable). A rule that reaches
        // elements only through classes, ids or attributes is checked per element by the cascade.
        if (value is "table" or "table-row" or "table-cell")
        {
            if (element is not null && HtmlDocumentReader.PanelDisplayHost(element.ToLowerInvariant())) return null;
            if (element is null && selectors is { Length: > 0 } && Array.TrueForAll(selectors, static s =>
                    s.PseudoElement == CssPseudoElement.None
                    && (s.Rightmost.Type is not { } type || HtmlDocumentReader.PanelDisplayHost(type.ToLowerInvariant()))))
                return null;
        }
        if (element is not null) return TablePartDisplayError(value, element);
        if (selectors is not { Length: > 0 }) return UnsupportedDisplay;
        // A clearfix: display:table on ::before and ::after only. The reader takes the blank box it
        // makes and refuses any other.
        if (value == "table" && Array.TrueForAll(selectors, static s => s.PseudoElement is CssPseudoElement.Before or CssPseudoElement.After))
            return null;
        foreach (var selector in selectors)
        {
            var error = selector.Rightmost.Type is { } type ? TablePartDisplayError(value, type) : UnsupportedDisplay;
            if (error is not null) return error;
        }
        return null;
    }

    private const string UnsupportedDisplay = "Report display supports only block, flex, grid and none.";

    // inline-block, inline-flex and inline-grid make an atomic inline box of an inline element, a custom
    // element or a report panel (HtmlDocumentReader), and inline-block lays an img, svg or other replaced
    // box out as inline does. A declaration whose host is known to be anything else (a style attribute, or
    // a rule whose selector names another element as its subject) fails while parsing; one that reaches
    // elements only through classes, ids or attributes is checked per element by the cascade.
    internal static string? InlineLevelDisplayError(string value, CssSelector[]? selectors, string? element)
    {
        bool Host(string type)
        {
            var host = type.ToLowerInvariant();
            return HtmlDocumentReader.InlineDisplayHost(host) || HtmlDocumentReader.PanelDisplayHost(host)
                || value == "inline-block" && host is "img" or "svg" or "canvas" or "video" or "iframe" or "input" or "button" or "select" or "textarea";
        }
        const string error = "display:inline-block, inline-flex and inline-grid are supported on inline elements (span, a, b, ...), custom elements and report panels (div, section, ...), and inline-block also on images and replaced elements; not on paragraphs, headings, lists, list items or table parts.";
        if (element is not null) return Host(element) ? null : error;
        if (selectors is null) return null;
        foreach (var selector in selectors)
            if (selector.PseudoElement is not (CssPseudoElement.Before or CssPseudoElement.After)
                && selector.Rightmost.Type is { } type && !Host(type)) return error;
        return null;
    }

    // display:inline changes nothing on an inline element and makes an inline box of a report panel, a dt
    // or a dd (HtmlDocumentReader.InlinedBlockHost). Null where every host the declaration can reach is
    // one of those; a rule that reaches elements only through classes, ids or attributes is checked per
    // element by the cascade.
    internal static string? InlineDisplayError(CssSelector[]? selectors, string? element)
    {
        static bool Host(string type)
        {
            var host = type.ToLowerInvariant();
            return !FormControls.Tag(host) && (HtmlDocumentReader.InlineDisplayHost(host) || HtmlDocumentReader.InlinedBlockHost(host));
        }
        if (element is not null) return Host(element) ? null : UnsupportedDisplay;
        if (selectors is not { Length: > 0 }) return UnsupportedDisplay;
        foreach (var selector in selectors)
            if (selector.PseudoElement != CssPseudoElement.None || selector.Rightmost.Type is { } type && !Host(type)) return UnsupportedDisplay;
        return null;
    }

    private static string? TablePartDisplayError(string value, string element)
    {
        var host = element.ToLowerInvariant();
        if ((host, value) is ("thead", "table-header-group") or ("tbody" or "tfoot", "table-row-group") or ("tfoot", "table-footer-group")
            or ("tr", "table-row") or ("td" or "th", "table-cell") or ("caption", "table-caption")
            // Real SEC/Workiva exhibits wrap every report table in display:inline-table. A block table
            // with the same table layout and width is the supported approximation; alignment differences
            // of shrink-to-fit inline tables remain visible in validation.
            or ("table", "inline-table")
            // An img or svg is an inline replaced box already, and inline-block lays it out the same.
            or ("img" or "svg" or "canvas" or "video" or "iframe" or "input" or "button" or "select" or "textarea", "inline" or "inline-block")
            // A replaced box has no inside to lay out, so display:table only makes it block-level.
            or ("img" or "svg", "table"))
            return null;
        return UnsupportedDisplay;
    }

    private static bool FooterDisplay(string subject, CssDeclaration declaration) =>
        subject == "tfoot" && declaration.Property == CssProperty.Display && declaration.Value is "table-row-group" or "table-footer-group";

    private static bool TablePartDisplay(CssDeclaration declaration) =>
        declaration.Property == CssProperty.Display
        && declaration.Value is not ("none" or "block" or "flex" or "grid" or "inline-block" or "inline-flex" or "inline-grid");

    // A zero margin is the initial value on table rows, row groups, columns, column groups and
    // cells (where CSS 2.1 section 8.3 margins do not apply at all), so *{margin:0} changes nothing
    // there and is dropped. Nonzero values still fail: the table parts keep rejecting declarations
    // they do not render. List items take real margins and are not dropped here.
    private static bool TablePartMargin(string element, CssDeclaration declaration)
    {
        if (declaration.Property is not (CssProperty.MarginTop or CssProperty.MarginRight
            or CssProperty.MarginBottom or CssProperty.MarginLeft)) return false;
        var wide = declaration.Value is "initial" or "unset";
        var length = CssBoxValues.TryLength(declaration.Value, out var value, out _, rootFontSize: 16,
            allowRem: true, elementFontSize: 16, allowEm: true);
        return element is "tr" or "td" or "th" or "thead" or "tbody" or "tfoot" or "col" or "colgroup" or "caption"
            && (wide || length && value.Value == 0);
    }

    private static bool TableZeroMargin(CssDeclaration declaration) => declaration.Value is "initial" or "unset"
        || CssBoxValues.TryLength(declaration.Value, out var length, out _, rootFontSize: 16,
            allowRem: true, elementFontSize: 16, allowEm: true) && length.Value == 0;

    // An svg takes no margin; rows, row groups, columns and column groups take no padding (CSS 2.1 section 8.4); a br
    // lays out no box at all. So the rest of *{margin:0;padding:0} changes nothing there and is dropped.
    // inherit could carry a parent panel's inset, and nonzero values would need real geometry, so
    // both still fail. Lists and the vertical margins of a table are real boxes and are not dropped.
    private static bool UnusedZeroInset(string element, CssDeclaration declaration)
    {
        var margin = declaration.Property is CssProperty.MarginTop or CssProperty.MarginRight
            or CssProperty.MarginBottom or CssProperty.MarginLeft;
        var padding = declaration.Property is CssProperty.PaddingTop or CssProperty.PaddingRight
            or CssProperty.PaddingBottom or CssProperty.PaddingLeft;
        if (!(margin && element is "br" or "svg"
            || padding && element is "tr" or "thead" or "tbody" or "tfoot" or "col" or "colgroup" or "br")) return false;
        return declaration.Value is "initial" or "unset"
            || CssBoxValues.TryLength(declaration.Value, out var length, out _, rootFontSize: 16,
                allowRem: true, elementFontSize: 16, allowEm: true) && length.Value == 0;
    }

    // Mirrors the branches of Compute that assign the element's box rather than its text style.
    private static bool BoxSizingNoOpHost(string element) => HtmlDocumentReader.InlineTag(element)
        || element is "html" or "tr" or "thead" or "tbody" or "tfoot" or "colgroup";

    // The properties ::marker applies that the marker models (CSS Lists 3, section 3.1.1).
    private static bool MarkerProperty(CssProperty property) => property is CssProperty.Color or CssProperty.Content
        or CssProperty.FontSize or CssProperty.FontWeight or CssProperty.FontStyle or CssProperty.FontStretch or CssProperty.FontFamily
        or CssProperty.FontSynthesisWeight or CssProperty.FontSynthesisStyle or CssProperty.LetterSpacing or CssProperty.WordSpacing;

    private static bool AvoidsBreak(Winner? winner, bool inherited) => winner?.Declaration.Value switch
    {
        "avoid" => true,
        "inherit" => inherited,
        _ => false
    };

    // The boxes whose forced breaks are box breaks (BoxStyle.BreakBefore/BreakAfter): report panels,
    // lists and list items. Paragraphs and headings keep theirs on the text style.
    private static bool BreakBox(string element) =>
        element is "div" or "section" or "article" or "header" or "footer" or "main" or "nav" or "aside" or "hgroup" or "search"
            or "blockquote" or "figure" or "figcaption" or "address" or "dl" or "dt" or "dd" or "ol" or "ul" or "menu" or "li";

    // The table parts whose vertical-align places cell content: a cell's own, or the one it inherits from
    // its row, and the row from its row group (tr, td and th are vertical-align:inherit in Chrome's sheet).
    private static bool CellAlignmentSource(string element) => element is "td" or "th" or "tr" or "thead" or "tbody" or "tfoot";

    private static bool WritesBox(string element, CssProperty property) =>
        property is CssProperty.Display or CssProperty.ListStyleType or CssProperty.ListStylePosition
            or CssProperty.VerticalAlign or CssProperty.BreakInside
        || (BreakBox(element) || element is "tr" or "td" or "th")
            && property is (CssProperty.BreakBefore or CssProperty.BreakAfter)
        || CssDeclarations.IsBoxProperty(property)
        || element is ("div" or "section" or "article" or "header" or "footer" or "main" or "nav" or "aside" or "hgroup" or "search" or "blockquote" or "figure" or "figcaption" or "address" or "dl" or "dt" or "dd" or "hr"
                or "ul" or "ol" or "menu" or "li" or "table" or "body" or "svg")
            && property is (CssProperty.MarginTop or CssProperty.MarginBottom);

    // Points per ex, ch, lh and rlh as Chrome computes them: the x-height (OS/2 sxHeight) and the advance of
    // "0" of the element's first font, the line height of lineHeightSource (the element's own, or its parent's
    // inside line-height itself, as CSS Values 4 defines lh there) and the root's. The built-in font has
    // Courier's metrics.
    private CssBoxValues.FontMetricScales FontMetricScales(TextStyle style, TextStyle root, int offset, TextStyle lineHeightSource)
    {
        var fonts = FontRoles.Chain(options, FontRoles.Role(style), offset);
        var font = fonts.Count == 0 ? null : fonts[0];
        var zero = font is null ? (ushort)0 : font.GlyphFor('0');
        return new(style.FontSize * (font is null ? 0.426 : font.XHeight1000 / 1000),
            style.FontSize * (font is null ? 0.6 : zero == 0 ? 0.5 : font.Width1000(zero) / 1000),
            LineHeightOf(lineHeightSource), LineHeightOf(ComputedRoot ?? root));

        double LineHeightOf(TextStyle target)
        {
            if (target.AbsoluteLineHeight is { } absolute) return absolute;
            if (!target.HasNormalLineHeight) return target.FontSize * target.LineHeight;
            var chain = FontRoles.Chain(options, FontRoles.Role(target), offset);
            return chain.Count == 0 ? target.FontSize * 1.2
                : TextLines.LineWrapper.NormalLineHeight(chain[0], target.FontSize, options.ChromePlatform);
        }
    }

    private int BoxKey(string element, string subject, BoxStyle parentBox, double rootFontSize, double fontSize, Rgb color,
        ListMarkerKind? listTypeHint, int first)
    {
        var hash = new HashCode();
        hash.Add(element);
        hash.Add(listTypeHint);
        hash.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(parentBox));
        hash.Add(rootFontSize);
        hash.Add(fontSize);
        hash.Add(color);
        for (var index = first; index < winners.Length; index++)
            if (winners[index] is { } winner && WritesBox(subject, winner.Declaration.Property))
            {
                hash.Add(winner.Declaration.Property);
                hash.Add(winner.Declaration.Value);
                hash.Add(winner.UserAgent);
            }
        return hash.ToHashCode();
    }

    // The computed LinearGradient or BackgroundImage of a winning background-image with the winning size, position
    // and repetition, or null for none. A gradient is as large as the padding box and starts at its corner; the
    // other values must leave it so.
    private object? BackgroundImageOf(CssDeclaration declaration, BoxStyle parentBox, string subject,
        CssPseudoElement pseudo, bool inlineBox, bool control, double rootFontSize, TextStyle style)
    {
        if (declaration.Value == "inherit" && parentBox.HasBackgroundImage)
            throw new FactsPdfException("FPDF1201", "background-image:inherit of an image is not supported; declare the image on the element.", declaration.Offset);
        if (declaration.Payload is not { } image) return null;
        if (pseudo != CssPseudoElement.None || !(inlineBox || GradientHost(subject) || control))
            throw new FactsPdfException("FPDF1201",
                "A background image is painted on report panels, paragraphs, headings, lists, tables, cells, inline text, buttons and form fields; not on the page (html and body), table rows or pseudo-elements.", declaration.Offset);
        string? Placement(CssProperty property) =>
            winners[(int)property]?.Declaration is { Value: not ("initial" or "unset") } placed ? placed.Value : null;
        var (size, position, repeat) = (Placement(CssProperty.BackgroundSize), Placement(CssProperty.BackgroundPosition), Placement(CssProperty.BackgroundRepeat));
        if (image is CssImageUrl url)
        {
            if (size == "inherit" || position == "inherit" || repeat == "inherit")
                throw new FactsPdfException("FPDF1202", "inherit in background-size, background-position and background-repeat is not supported with a background image.", declaration.Offset);
            return CssBackgrounds.Place(BackgroundResource(url.Source, declaration.Offset), size, position, repeat,
                declaration.Offset, rootFontSize, style.FontSize);
        }
        var source = (CssLinearGradient)image;
        // A first line has its own colour, which currentcolor in the inline boxes on it takes; it is not known here.
        if (inlineBox && HasFirstLineRules && source.UsesCurrentColor)
            throw new FactsPdfException("FPDF1202", "currentcolor in a linear-gradient background of inline text is not supported with ::first-line rules.", declaration.Offset);
        if (size is not null && !CssBackgrounds.SizeFillsBox(size))
            throw new FactsPdfException("FPDF1202", "A linear-gradient background fills the box; background-size supports auto, cover, contain and 100% with it.",
                winners[(int)CssProperty.BackgroundSize]!.Value.Declaration.Offset);
        if (position is not null && !CssBackgrounds.PositionKeepsBox(position))
            throw new FactsPdfException("FPDF1202", "background-position with a length is not supported with a linear-gradient background.",
                winners[(int)CssProperty.BackgroundPosition]!.Value.Declaration.Offset);
        var (tilingX, tilingY) = CssBackgrounds.Tiling(repeat ?? "repeat");
        var single = tilingX == BackgroundTiling.None && tilingY == BackgroundTiling.None;
        if (repeat == "inherit" || !single && !(tilingX is BackgroundTiling.Repeat or BackgroundTiling.Round && tilingY is BackgroundTiling.Repeat or BackgroundTiling.Round))
            throw new FactsPdfException("FPDF1202", "A linear-gradient background supports background-repeat:repeat, round and no-repeat.",
                winners[(int)CssProperty.BackgroundRepeat]!.Value.Declaration.Offset);
        return source.Resolve(rootFontSize, style.FontSize, style.Color, !single);
    }

    /// <summary>The data URL images of the document, from img elements and style rules alike.</summary>
    internal DataUriImages DataImages => dataImages ??= new(options, syntaxLimits.Cancellation);
    private DataUriImages? dataImages;

    private PdfImage BackgroundResource(string source, int offset)
    {
        PdfImage? image;
        if (DataUriImages.IsDataUri(source)) image = DataImages.Load(source, offset);
        else if (!ImageResources.ValidName(source))
            throw new FactsPdfException("FPDF1202", "url() in a background requires an explicit resource name or a data:image URL; paths and URLs are unsupported.", offset);
        else if (!options.Images.TryGetValue(source, out image))
            throw new FactsPdfException("FPDF1604", $"Image resource '{source}' was not supplied.", offset);
        return image.Svg is null ? image
            : throw new FactsPdfException("FPDF1202", "An SVG background image is not supported; use a PNG, JPEG or GIF image, or an img element.", offset);
    }

    // The controls whose boxes take author sizes, borders, backgrounds and effects (StyledControls); a checkbox or
    // radio button accepts the declarations too, and Chrome paints it natively whatever they say.
    private static bool StyledControl(string name) => name is "button" or "input" or "select" or "textarea";

    private static bool GradientHost(string subject) =>
        subject is "p" or "pre" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6"
            or "div" or "section" or "article" or "header" or "footer" or "main" or "nav" or "aside" or "hgroup" or "search"
            or "blockquote" or "figure" or "figcaption" or "address" or "dl" or "dt" or "dd"
            or "ul" or "ol" or "menu" or "li" or "table" or "td" or "th";

    private bool SameBoxInputs(ComputedBox computed, string element, string subject, BoxStyle parentBox, double rootFontSize,
        double fontSize, Rgb color, ListMarkerKind? listTypeHint, int first)
    {
        if (!string.Equals(computed.Element, element, StringComparison.Ordinal) || !ReferenceEquals(computed.ParentBox, parentBox)
            || !computed.RootFontSize.Equals(rootFontSize) || !computed.FontSize.Equals(fontSize) || computed.Color != color
            || computed.ListTypeHint != listTypeHint
            || computed.UserAgentVerticalAlign != winners[(int)CssProperty.VerticalAlign] is { UserAgent: true }) return false;
        var writes = computed.Writes; var count = 0;
        for (var index = first; index < winners.Length; index++)
        {
            if (winners[index] is not { } winner || !WritesBox(subject, winner.Declaration.Property)) continue;
            if (count == writes.Length || writes[count].Property != winner.Declaration.Property
                || !string.Equals(writes[count].Value, winner.Declaration.Value, StringComparison.Ordinal)) return false;
            count++;
        }
        return count == writes.Length;
    }

    private CssDeclaration[] BoxWrites(string element)
    {
        var count = 0;
        for (var index = 0; index < winners.Length; index++)
            if (winners[index] is { } winner && WritesBox(element, winner.Declaration.Property)) count++;
        var writes = new CssDeclaration[count]; count = 0;
        for (var index = 0; index < winners.Length; index++)
            if (winners[index] is { } winner && WritesBox(element, winner.Declaration.Property)) writes[count++] = winner.Declaration.Shared;
        return writes;
    }
}
