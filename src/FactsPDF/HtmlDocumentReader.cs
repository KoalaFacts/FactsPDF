namespace FactsPDF;

internal static class HtmlDocumentReader
{
    // ChildStart: for a frame with a Box, where the box's children begin in the reader's child stack.
    // FlexItem: an inline element that is a direct child of a flex container, so its text is a
    // flex item of its own (CSS blockifies it) rather than part of a shared anonymous paragraph.
    // After: the element's generated ::after content, a block box or inline text, added when it closes.
    // AlignStart: the element's computed text-align is its initial value, start, which a th or
    // caption child turns into the user-agent centre (see ReadTree).
    // Suppressed: a display:none element without a box of its own (inline text, a flat cell paragraph):
    // nothing inside it reaches the tree, and the text around it joins as if it were absent.
    // Detached: a display:none table, read and validated into a node that is never placed; its After holds the
    // anonymous paragraph that was open before it and continues after it.
    // Outer: set on an atomic inline box (inline-block, inline-flex, inline-grid), whose Box is placed in the
    // paragraph around it as an InlineBlockRun: the state of that paragraph, restored when the box closes.
    // The anonymous box around a run of floats: FlexLayout places its children as floats.
    private static readonly BoxStyle FloatRowBox = BoxStyle.Initial with
    {
        Flex = FlexStyle.Initial with { Display = BoxDisplay.Flex, Wrap = FlexWrapMode.Wrap, AlignItems = FlexAlign.FlexStart },
        Floats = FloatRole.Row
    };

    private readonly record struct Frame(string Name, TextStyle Style, BoxStyle BoxStyle, BlockNode? Box,
        int SourceOffset = -1, int ChildStart = 0, bool AlignStart = true, bool FlexItem = false, object? After = null,
        string? Source = null, InlineBox? Inline = null, bool Suppressed = false, bool Detached = false,
        OuterParagraph? Outer = null, PseudoText? FirstLetter = null, PseudoText? FirstLine = null,
        PseudoText? DetailsContent = null, bool HoldsBlocks = false);

    // The paragraph an atomic inline box interrupts while its own content is read (see Frame.Outer).
    // The atomic inline box of a display:inline-table table in a line with other content: a block that holds the
    // table, whose baseline is the table's first row's (InlineBlocks). It takes what places the table in the line:
    // the margins, vertical-align and a percentage width, which the table then fills.
    private static readonly BoxStyle InlineTableWrapper = BoxStyle.Initial with { Flex = BoxStyle.Initial.Flex with { InlineTable = true } };

    private static BlockNode InlineTableBox(TableNode table, BoxStyle written, TextStyle parent)
    {
        var box = new BlockNode("div", parent, InlineTableWrapper with
        {
            MarginTop = written.MarginTop, MarginRight = written.MarginRight, MarginBottom = written.MarginBottom, MarginLeft = written.MarginLeft,
            InlineAlign = written.InlineAlign, Width = written.Width is { IsPercent: true } ? written.Width : null
        }, table.SourceOffset);
        box.Add(table);
        return box;
    }

    // Inside its atomic box the table is a block table: the line takes the indent and the alignment.
    private static BoxStyle InLineTableStyle(BoxStyle box, int offset)
    {
        if (box.MarginLeftAuto || box.MarginRightAuto || box.MarginTop.IsPercent || box.MarginBottom.IsPercent)
            throw new FactsPdfException("FPDF1201", "Automatic horizontal margins and percentage vertical margins on an inline-table in a line with other content are not supported.", offset);
        return box with
        {
            Flex = box.Flex with { InlineTable = false, InlineTableIndent = null, InlineTableAlign = TextAlignment.Left },
            MarginTop = default, MarginRight = default, MarginBottom = default, MarginLeft = default, InlineAlign = default,
            Width = box.Width is { IsPercent: true } ? new CssLength(100, true) : box.Width
        };
    }

    // An absolutely positioned img: the box that is placed, which takes its position, margins and the percentage
    // widths that refer to the containing block, and the picture as the block that fills it.
    private static (BoxStyle Holder, BoxStyle Picture) AbsoluteImage(BoxStyle box, int offset)
    {
        if (box.Height is { IsPercent: true } || box.MinHeight is { IsPercent: true } || box.MaxHeight is { IsPercent: true })
            throw new FactsPdfException("FPDF1202", "A percentage height on an absolutely positioned img is not supported.", offset);
        var percent = box.Width is { IsPercent: true } || box.MinWidth is { IsPercent: true } || box.MaxWidth is { IsPercent: true };
        if (percent && (box.PaddingLeft.Value != 0 || box.PaddingRight.Value != 0 || box.BorderLeft.EffectiveWidth != 0 || box.BorderRight.EffectiveWidth != 0
                || box.PaddingLeft.IsPercent || box.PaddingRight.IsPercent))
            throw new FactsPdfException("FPDF1202", "A percentage width on an absolutely positioned img with padding or borders is not supported.", offset);
        if (box.InsetLeft is not null && box.InsetRight is not null && box.Width is null)
            throw new FactsPdfException("FPDF1202", "An absolutely positioned img with left and right and no width is not supported.", offset);
        if (box.InsetTop is not null && box.InsetBottom is not null && box.Height is null)
            throw new FactsPdfException("FPDF1202", "An absolutely positioned img with top and bottom and no height is not supported.", offset);
        var full = new CssLength(100, true);
        var holder = BoxStyle.Initial with
        {
            Offsets = box.Offsets,
            MarginTop = box.MarginTop, MarginRight = box.MarginRight, MarginBottom = box.MarginBottom, MarginLeft = box.MarginLeft,
            MarginLeftAuto = box.MarginLeftAuto, MarginRightAuto = box.MarginRightAuto,
            Width = box.Width is { IsPercent: true } ? box.Width : null,
            MinWidth = box.MinWidth is { IsPercent: true } ? box.MinWidth : null,
            MaxWidth = box.MaxWidth is { IsPercent: true } ? box.MaxWidth : null,
        };
        var picture = box with
        {
            Offsets = BoxOffsets.Initial, DisplayBlock = true, Float = BoxFloat.None,
            MarginTop = default, MarginRight = default, MarginBottom = default, MarginLeft = default, MarginLeftAuto = false, MarginRightAuto = false,
            Width = box.Width is { IsPercent: true } ? full : box.Width,
            MinWidth = box.MinWidth is { IsPercent: true } ? full : box.MinWidth,
            MaxWidth = box.MaxWidth is { IsPercent: true } ? full : box.MaxWidth,
        };
        return (holder, picture);
    }

    private sealed class OuterParagraph(Paragraph? current, bool anonymous, BoxStyle? padding, bool trimLeading, TableCellText? lastCellText)
    {
        internal readonly Paragraph? Current = current;
        internal readonly bool Anonymous = anonymous;
        internal readonly BoxStyle? Padding = padding;
        internal readonly bool TrimLeading = trimLeading;
        internal readonly TableCellText? LastCellText = lastCellText;
    }

    // The text and computed style of an inline ::before or ::after box.
    // Inline: the box around the text, when it has padding, a border, margins, a background or a line height of its own.
    private sealed record GeneratedText(string Text, TextStyle Style, InlineBox? Inline);
    // An inline ::before or ::after box laid out as an atomic inline box (display:inline-block).
    private sealed record GeneratedAtom(BlockNode Node);

    // Computed ::first-letter, ::first-line or ::details-content style. Consumed marks the first line ending
    // (or the single first character) so the pseudo style applies once per block.
    private sealed class PseudoText(TextStyle text, Rgb? background)
    {
        internal readonly TextStyle Text = text;
        internal readonly Rgb? Background = background;
        internal bool Consumed;
    }

    // A ::before or ::after box whose style is computed but whose content is not yet known: its counters
    // are read when the box is placed (::before after its element opens, ::after when it closes), after
    // the counters its element and children changed. Result caches the realised box.
    // An empty block ::before or ::after box in an inline element: it has no height and only ends the line
    // before it (CSS 2 section 9.2.1.1 splits the inline box around it).
    private sealed class GeneratedBreak;
    private static readonly GeneratedBreak LineSplit = new();

    private sealed class PendingPseudo(bool block, string content, TextStyle style, BoxStyle box, int offset, HtmlAttributes attributes,
        TextStyle parent, bool atomic = false)
    {
        internal readonly TextStyle Parent = parent;
        internal bool After { get; init; }
        internal readonly bool Atomic = atomic;
        internal readonly HtmlAttributes Attributes = attributes;
        internal readonly bool Block = block;
        internal readonly string Content = content;
        internal readonly TextStyle Style = style;
        internal readonly BoxStyle Box = box;
        internal readonly int Offset = offset;
        internal bool Done;
        internal object? Result;
    }
    // The metadata elements HTML also allows in body, where the user-agent sheet hides them.
    private static bool MetadataTag(string name) => name is "title" or "meta" or "link" or "base";
    internal static bool ParagraphTag(string name) => name is "p" or "pre" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6";
    internal static bool ListTag(string name) => name is "ol" or "ul" or "menu";

    // header, footer, main, nav, aside, hgroup, search and figcaption are blocks with no user-agent style beyond
    // display:block, so they render exactly like div, section and article; figure renders like
    // blockquote (the HTML user-agent sheet gives both the same margins).
    // dl, dt and dd are blocks like div; dl adds the paragraph-like block margins and dd the start
    // indent of the HTML user-agent sheet (see CssStylesheets).
    internal static bool Container(string name) => name is "div" or "section" or "article" or "header" or "footer"
        or "main" or "nav" or "aside" or "hgroup" or "search" or "body" or "html" or "ol" or "ul" or "menu" or "li" or "blockquote" or "figure" or "figcaption" or "address" or "dl" or "dt" or "dd"
        or "form" or "details" or "summary" or "fieldset"
        or "center" or "dir" or "listing" or "plaintext" or "xmp" or "legend";

    private const string BlockInParagraph =
        "A block inside a pre, a paragraph directly in a table cell, or a paragraph or heading with a ::first-line or ::first-letter would split that element into anonymous blocks, which is not supported yet; close the element before the block.";

    private static Paragraph Restyled(Paragraph paragraph, TextStyle style)
    {
        var restyled = new Paragraph(style, paragraph.SourceOffset, paragraph.Runs.Count);
        foreach (var run in paragraph.Runs) restyled.Runs.Add(run);
        return restyled;
    }

    // The styles of a paragraph element laid out as a panel around its content: its margins stand outside the panel.
    private static (TextStyle Style, BoxStyle Box) ParagraphPanel(TextStyle style, BoxStyle box) =>
        (style with
        {
            MarginBefore = 0, MarginAfter = 0, PercentMarginBefore = null, PercentMarginAfter = null,
            BreakBefore = false, BreakAfter = false, KeepWithNext = false
        },
            box with
            {
                BreakBefore = box.BreakBefore || style.BreakBefore, BreakAfter = box.BreakAfter || style.BreakAfter,
                MarginTop = style.PercentMarginBefore ?? new CssLength(style.MarginBefore),
                MarginBottom = style.PercentMarginAfter ?? new CssLength(style.MarginAfter)
            });

    // Whether a paragraph holds a continuation start of an inline box a block split (see InlineBoxRun).
    private static bool HasContinuation(Paragraph paragraph)
    {
        foreach (var run in paragraph.Runs)
            if (run is InlineBoxRun { Continuation: true }) return true;
        return false;
    }

    // The inline elements an author display can turn into a block box (block, flex, grid) or an atomic
    // inline box (inline-block, inline-flex, inline-grid): every inline text element and custom element
    // except those the reader gives content of their own (q's quotation marks, slot's display:contents,
    // picture's source selection, object and map).
    internal static bool InlineDisplayHost(string name) =>
        (InlineTag(name) || IsCustomElement(name)) && name is not ("q" or "slot" or "picture" or "object" or "map");

    // The report panels an author display can make atomic inline boxes (inline-block, inline-flex, inline-grid).
    internal static bool PanelDisplayHost(string name) => name is "div" or "section" or "article" or "header" or "footer"
        or "main" or "nav" or "aside" or "hgroup" or "search" or "blockquote" or "figure" or "figcaption" or "address";

    // The blocks an author display:inline makes an inline box, read as a span.
    internal static bool InlinedBlockHost(string name) => PanelDisplayHost(name) || name is "dt" or "dd";

    // The elements that, written directly in a td or th, make the cell's content a block tree laid out as
    // one block fragment (TableCellBlocks): lists and every flow block except p, which stays flat cell text.
    // Shared with HtmlElementPositions and DocumentStructure, which imply end tags as the reader does.
    internal static bool CellBlockTag(string name) => ListTag(name)
        || name is not ("p" or "body" or "html" or "li") && (ParagraphTag(name) || Container(name));

    // The elements the hidden attribute removes like display:none: everything with a box or inline content
    // except html and body (a blank page) and the table parts, whose removal would reshape the table grid.
    private static bool HideableElement(string name) =>
        (ParagraphTag(name) || Container(name) || InlineTag(name) || ReplacedTag(name) || FormControls.Tag(name)
            || name is "img" or "svg" or "hr" or "br" or "table")
        && name is not ("html" or "body");

    // The elements a document reads that are void and draw nothing themselves: wbr (a soft wrap
    // opportunity), source, track and area (display:none in the user-agent sheet) and an embed with
    // no src (which a browser lays out as nothing).
    internal static bool VoidInlineTag(string name) => name is "wbr" or "source" or "track" or "area" or "embed";

    // canvas, video and iframe are replaced boxes with no content to draw here: they lay out like an
    // inline svg of their own size (their children are never rendered).
    internal static bool ReplacedTag(string name) => name is "canvas" or "video" or "iframe";

    // datalist and a closed dialog are display:none, and an audio without controls is
    // display:none !important: the subtree is read for its end tag and dropped.
    internal static bool HiddenTag(string name) => name is "datalist" or "dialog" or "audio" or "noembed" or "noframes" or "rp";

    // form, details, summary and fieldset are blocks that lay out like a div, so author CSS is
    // validated as it is for a div; canvas, video and iframe like an svg.
    private static string? SubjectAlias(string name) => name switch
    {
        "form" or "details" or "summary" or "fieldset" or "legend" or "datalist" or "dialog" or "audio" => "div",
        "canvas" or "video" or "iframe" or "input" or "button" or "select" or "textarea" or "meter" or "progress" => "svg",
        _ => null
    };
    private static bool BoxTag(string name) => name is "img" or "svg" or "hr" or "table" or "col" or "td" or "th" or "caption"
        || ReplacedTag(name) || ParagraphTag(name) || Container(name) && name != "html";

    // Inline text elements: no box of their own, only a text style. code, kbd and samp keep the
    // supplied font (FactsPDF has no generic monospace face, as for pre); var, cite and dfn are
    // italic, as the HTML rendering section's user-agent sheet makes them. time and data have no
    // default style; their machine-readable datetime and value attributes are metadata only.
    // q is inline text wrapped in the quotation marks of the user-agent sheet's quotes:auto for
    // English: curly double quotes, and curly single quotes for every nested q. bdi only isolates
    // its text direction, and every run is laid out left to right, so it renders like span.
    // label, output and map are inline with no user-agent style (a label's pointer cursor, an
    // output's bidi isolation and a map's geometry change nothing on paper); picture is an inline
    // wrapper whose img child draws (see the source rule below); bdo with dir=ltr (the only
    // direction every left-to-right run can honour) is a span; a valid custom element name
    // (x-card) is an HTMLElement the user-agent sheet gives no style, so it is an inline span too.
    internal static bool InlineTag(string name) => name is "span" or "b" or "strong" or "i" or "em"
        or "small" or "big" or "u" or "s" or "del" or "ins" or "a" or "code" or "kbd" or "samp" or "var" or "cite" or "dfn"
        or "time" or "data" or "abbr" or "q" or "bdi" or "label" or "output" or "map" or "picture" or "bdo" or "object" or "slot" or "sub" or "sup" or "mark"
        or "strike" or "tt"
        || IsCustomElement(name);

    /// <summary>A valid custom element name (HTML Standard): a lower-case ASCII letter first, a hyphen
    /// somewhere and no reserved name. Such an element is never an HTML element with its own default
    /// style, so without author CSS it is an inline box.</summary>
    // The language of the innermost element of the path: its own lang attribute, else the nearest
    // ancestor's; null when none sets one (an empty value means an unknown language).
    private static string? ElementLanguage(List<CssElement> path)
    {
        for (var d = path.Count - 1; d >= 0; d--)
            if (path[d].Attributes.TryGetValue("lang", out var language)) return language;
        return null;
    }

    // English: the primary subtag "en", ASCII case-insensitively.
    private static bool IsEnglish(string language) =>
        language.StartsWith("en", StringComparison.OrdinalIgnoreCase) && (language.Length == 2 || language[2] == '-');

    internal static bool IsCustomElement(string name)
    {
        if (name.Length < 3 || name[0] is < 'a' or > 'z' || !name.Contains('-')) return false;
        foreach (var ch in name.AsSpan())
            if (ch is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_')) return false;
        return name is not ("annotation-xml" or "color-profile" or "font-face" or "font-face-src" or "font-face-uri"
            or "font-face-format" or "font-face-name" or "missing-glyph");
    }

    // Index loops: LINQ over the frame list boxes its enumerator per call on .NET 8.
    private static bool AnyFrame(List<Frame> stack, Func<Frame, bool> predicate)
    {
        for (var i = 0; i < stack.Count; i++) if (predicate(stack[i])) return true;
        return false;
    }

    /// <summary>
    /// The open elements the document reader will hold, replayed while the collecting pass reads
    /// the tokens, so a nesting flood fails with FPDF1003 before the rest of the page is tokenized
    /// (R1c1). It reads the tokens with the end tags the HTML parser implies already written out
    /// (HtmlImpliedElements), mirrors the reader's pushes and pops and is never deeper than the
    /// reader's stack, so it only fails documents the reader would fail at the same tag. It
    /// stops checking at the first table, unsupported element or unmatched end tag, leaving those
    /// to the reader and its own error codes. Because
    /// this pass runs before the reader, a reader-only error (an unsupported attribute, a nesting
    /// rule) on the same or an earlier tag is reported as FPDF1003 instead, as FPDF1002 and CSS
    /// errors from this pass already are.
    /// </summary>
    // The attributes an element takes that change nothing on paper: relations to other elements
    // (label for, output for, a form owner), names, and the form submission settings. A custom
    // element takes any attribute, since only author CSS (attribute selectors) can read it. A
    // picture's source offers image candidates the img chooses among (ImageSource); its media
    // condition would pick an image by the screen Chrome loaded the page on, then again for print.
    private static bool ElementAttribute(string name, string attribute, int offset)
    {
        switch (name)
        {
            case "label": return attribute is "for" or "form";
            case "output": return attribute is "for" or "form" or "name";
            case "map": return attribute == "name";
            case "form": return attribute is "action" or "method" or "enctype" or "target" or "name" or "autocomplete"
                or "novalidate" or "accept-charset" or "rel";
            case "source":
                if (attribute == "media")
                    throw new FactsPdfException("FPDF1103",
                        "source media conditions are not supported: Chrome picks the image for the screen it loaded the page on and again for print.", offset);
                return attribute is "src" or "srcset" or "sizes" or "type" or "width" or "height";
            case "track": return attribute is "kind" or "src" or "srclang" or "label" or "default";
            case "details": return attribute == "name";
            case "slot": return attribute == "name";
            case "fieldset": return attribute is "disabled" or "form" or "name";
            case "input" or "button" or "select" or "textarea" or "meter" or "progress": return FormControls.Attribute(name, attribute);
            case "datalist": return false;
            case "dialog":
                if (attribute == "open")
                    throw new FactsPdfException("FPDF1103",
                        "An open dialog is positioned absolutely and centred by the user-agent sheet, which is not supported; only a closed dialog (display:none) is.", offset);
                return attribute == "closedby";
            case "audio":
                if (attribute == "controls")
                    throw new FactsPdfException("FPDF1103", "audio controls draw a player, which is not supported; an audio without controls is not rendered.", offset);
                return attribute is "src" or "preload" or "autoplay" or "loop" or "muted" or "crossorigin" or "disableremoteplayback";
            case "canvas": return false;
            case "video":
                if (attribute is "controls" or "src" or "poster")
                    throw new FactsPdfException("FPDF1103",
                        $"video {attribute} needs a media resource or a player, which is not supported; a video with neither prints as a transparent box.", offset);
                return attribute is "autoplay" or "loop" or "muted" or "playsinline" or "preload" or "crossorigin"
                    or "disablepictureinpicture" or "disableremoteplayback";
            case "iframe":
                if (attribute is "src" or "scrolling")
                    throw new FactsPdfException("FPDF1103",
                        $"iframe {attribute} loads or scrolls a document, which is not supported; an iframe with none prints as an empty bordered box.", offset);
                return attribute is "name" or "allow" or "allowfullscreen" or "sandbox" or "loading" or "referrerpolicy" or "srcdoc";
            case "embed":
                if (attribute is "src" or "type")
                    throw new FactsPdfException("FPDF1103", $"embed {attribute} loads a plug-in resource, which is not supported.", offset);
                return attribute is "width" or "height";
            case "object":
                if (attribute is "data" or "type" or "usemap" or "typemustmatch")
                    throw new FactsPdfException("FPDF1103",
                        $"object {attribute} names a resource FactsPDF never loads; an object with none prints its fallback content.", offset);
                return attribute is "name" or "form" or "width" or "height";
            case "area": return attribute is "shape" or "coords" or "href" or "alt" or "target" or "download" or "ping"
                or "rel" or "referrerpolicy";
            default: return IsCustomElement(name);
        }
    }

    internal sealed class OpenElements(int maxDepth)
    {
        private readonly List<string> open = [];
        private bool stopped;

        public void Read(HtmlToken token)
        {
            if (stopped || token.Kind is not (HtmlTokenKind.Start or HtmlTokenKind.End)) return;
            var name = token.Value;
            if (name is "meta" or "link" or "base" or "br" || VoidInlineTag(name)) return; // the reader skips them before its depth check
            if (name is "style" or "img" or "hr" or "col" or "input")
            {
                // Checked by the reader like any element, but never pushed. An hr closes an open p first.
                if (token.Kind != HtmlTokenKind.Start) return;
                if (name == "hr" && open.Count > 0 && open[^1] == "p") open.RemoveAt(open.Count - 1);
                Check(token);
                return;
            }
            if (name == "table" || !(ParagraphTag(name) || Container(name) || InlineTag(name)
                || TableMarkup.IsTag(name) || name is "head" or "title"))
            {
                stopped = true;
                return;
            }
            // Omitted end tags are already written out (HtmlImpliedElements), so every end tag the
            // reader accepts closes the innermost open element.
            if (token.Kind == HtmlTokenKind.End)
            {
                if (open.Count == 0 || open[^1] != name) { stopped = true; return; }
                open.RemoveAt(open.Count - 1);
                return;
            }
            if (token.SelfClosing) { stopped = true; return; } // FPDF1101 in the reader
            Check(token);
            open.Add(name);
        }

        // The reader's stack also holds the document root: it fails when 1 + open > MaxDepth.
        private void Check(HtmlToken token)
        {
            if (open.Count >= maxDepth) throw new FactsPdfException("FPDF1003", "Nesting limit exceeded.", token.Offset);
        }
    }

    // Keep the old internal paragraph view for existing editor/tests; actual
    // conversions now receive a structured document via ReadTree.
    public static List<Paragraph> Read(string html, PdfOptions options, CancellationToken cancellation)
        => BlockTreeTraversal.Paragraphs(ReadTree(html, options, cancellation), cancellation).ToList();

    // The last reset copy made for a parent style and the parent it was made for: the next element
    // with the same parent shares it.
    private sealed class SharedDefaults
    {
        public TextStyle? Parent;
        public TextStyle? Style;
    }

    // The element's style before the cascade: the parent's computed style with the non-inherited text
    // properties (margins, page breaks, keep-with-next) reset. The element's own defaults come from
    // the user-agent stylesheet in CssStylesheets.Compute, below every author declaration. Returns the
    // parent itself when nothing needs resetting, and otherwise a copy shared with earlier siblings;
    // a shared style is copied before any declaration (see TextStyle).
    // What right-to-left content is not laid out with yet. Blocks, paragraphs, tables and images are.
    private static void CheckRightToLeft(string name, TextStyle style, TextStyle parent, BoxStyle box, bool directed,
        bool atomic, CssStylesheets sheets, int offset)
    {
        var refused = InlineTag(name) && !atomic && (directed || name is "bdi" or "bdo" || style.RightToLeft != parent.RightToLeft)
                ? "direction on inline text"
            : box.HasItems && !(box.Flex.Display == BoxDisplay.Flex && box.Flex.Direction is FlexFlowDirection.Row or FlexFlowDirection.RowReverse)
                || box.Flex.IsMultiColumn ? "a column flex, grid or multi-column container"
            : atomic || box.Flex.InlineTable ? "an inline-block or inline-table"
            : box.AbsolutePosition || box.RelativePosition && (box.InsetLeft is not null || box.InsetRight is not null)
                ? "a positioned box with a horizontal offset"
            : !style.RightToLeft ? null
            : ListTag(name) || name is "li" or "dl" or "dt" or "dd" ? "a list"
            : FormControls.Tag(name) || name is "details" or "summary" or "fieldset" or "legend" or "svg" ? $"'{name}'"
            : style.PreserveSpaces || style.BreakSpaces ? "preserved white space"
            : box.TextOverflowEllipsis && box.ClipsX ? "text-overflow:ellipsis"
            : style.LastLineAlignment is TextAlignment.Left or TextAlignment.Right ? "text-align-last with a side"
            : style.TextJustify == TextJustifyKind.InterCharacter ? "text-justify between characters"
            : null;
        if (refused is not null) throw new FactsPdfException("FPDF1201",
            $"{char.ToUpperInvariant(refused[0])}{refused[1..]} in right-to-left content is not supported.", offset);
        if (style.RightToLeft && sheets.LastLeftToRightSide() is >= 0 and var side) throw new FactsPdfException("FPDF1201",
            "An inline-start or inline-end side in right-to-left content is not supported; use left or right.", side);
    }

    private static TextStyle ElementDefaults(TextStyle parent, SharedDefaults shared)
    {
        if (parent.MarginBefore == 0 && parent.MarginAfter == 0 &&
            parent.PercentMarginBefore is null && parent.PercentMarginAfter is null && !parent.BreakBefore && !parent.BreakAfter
            && !parent.KeepWithNext && !parent.QuirkyMarginBefore && !parent.QuirkyMarginAfter)
            return parent;
        if (ReferenceEquals(shared.Parent, parent)) return shared.Style!;
        var style = parent with { };
        style.MarginBefore = 0;
        style.MarginAfter = 0;
        style.QuirkyMarginBefore = false;
        style.QuirkyMarginAfter = false;
        style.PercentMarginBefore = null;
        style.PercentMarginAfter = null;
        style.BreakBefore = false;
        style.BreakAfter = false;
        style.KeepWithNext = false;
        shared.Parent = parent;
        shared.Style = style;
        return style;
    }

    internal static DocumentRoot ReadTree(string html, PdfOptions options, CancellationToken cancellation)
    {
        // One token list per thread is reused across documents. It is taken out of its slot while
        // in use, so a read that starts during another on the same thread gets a list of its own.
        var tokens = pooledTokens ?? new List<HtmlToken>();
        pooledTokens = null;
        // The child stack is pooled the same way.
        var children = pooledChildren ?? new List<BlockChild>();
        pooledChildren = null;
        try { return ReadTree(html, options, tokens, children, cancellation); }
        finally
        {
            CssStylesheets.ReturnPooled();
            // Cleared before pooling so the list never keeps a finished document's tokens alive.
            tokens.Clear();
            if (tokens.Capacity <= MaxPooledTokens) pooledTokens = tokens;
            children.Clear();
            if (children.Capacity <= MaxPooledChildren) pooledChildren = children;
        }
    }

    // The children of every open block, in document order: an open block's children are the tail
    // from its frame's ChildStart, because children are only ever added to the innermost open
    // block. When the block closes they move into one exact-size array (or its lone-child slot),
    // so no block grows its own array by doubling and leaves the smaller copies behind.
    internal const int MaxPooledChildren = 8192;
    [ThreadStatic] private static List<BlockChild>? pooledChildren;

    /// <summary>The calling thread's pooled child stack, for tests: its count is always zero
    /// between reads.</summary>
    internal static (int Count, int Capacity)? PooledChildren =>
        pooledChildren is { } list ? (list.Count, list.Capacity) : null;

    // Keeps the pooled array under the large-object threshold (one 8-byte reference per token).
    internal const int MaxPooledTokens = 8192;
    [ThreadStatic] private static List<HtmlToken>? pooledTokens;

    /// <summary>The calling thread's pooled token list, for tests: its count is always zero
    /// between reads.</summary>
    internal static (int Count, int Capacity)? PooledTokens =>
        pooledTokens is { } list ? (list.Count, list.Capacity) : null;

    private static bool Moves(CssLength? inset) => inset is { } length && (length.Value != 0 || length.Fixed != 0);

    // An absolutely positioned box is out of flow. When it paints nothing and its subtree has no ink
    // (the empty spacer divs that SEC/Workiva exhibits put at the bottom of fixed-height panels), it
    // changes no rendered pixel and can be dropped exactly. Every other absolute box still fails, and so
    // does one whose descendants or pseudo-elements a stylesheet rule could paint: only their attributes are read here.
    private static bool AbsentAbsoluteBox(BoxStyle style, CssStylesheets sheets, List<HtmlToken> tokens, int start, int end)
    {
        if (sheets.HasPseudoRules) return false;
        if (InlineBox.HasBoxFeatures(style) || style.BackgroundColor is { IsInvisible: false }) return false;
        for (var i = start + 1; i < end; i++)
        {
            var token = tokens[i];
            if (token.Kind == HtmlTokenKind.Text)
            {
                foreach (var c in token.Value)
                    if (!char.IsWhiteSpace(c)) return false;
                continue;
            }
            if (token.Kind == HtmlTokenKind.End) continue;
            if (token.Kind != HtmlTokenKind.Start || token.Value is not ("div" or "span" or "font" or "br")) return false;
            if (sheets.HasBoxPaintRules) return false;
            if (token.Attributes is { } attributes)
            {
                if (attributes.TryGetValue("class", out _) || attributes.TryGetValue("id", out _)) return false;
                if (attributes.TryGetValue("style", out var inline)
                    && (inline.Contains("background", StringComparison.OrdinalIgnoreCase)
                        || inline.Contains("border", StringComparison.OrdinalIgnoreCase)
                        || inline.Contains("padding", StringComparison.OrdinalIgnoreCase))) return false;
            }
        }
        return true;
    }

    private static DocumentRoot ReadTree(string html, PdfOptions options, List<HtmlToken> tokens,
        List<BlockChild> children, CancellationToken cancellation)
    {
        // Compile every source before computing styles: a later style block can affect earlier content.
        // The tokens are read once, here, and walked again below.
        var sheets = CssStylesheets.Collect(html, options, tokens, cancellation);
        sheets.TrackPositions(tokens, cancellation);
        // CanvasText: black, or white on the dark scheme.
        var root = new TextStyle(options.FontSize, TextStyle.NormalLineHeight, sheets.Dark ? new Rgb(1, 1, 1) : new Rgb(0, 0, 0), TextAlignment.Left);
        var sharedDefaults = new SharedDefaults();
        // The last shared th/caption default and its centred copy (see the user-agent centring below).
        TextStyle? centredSource = null, centredStyle = null;
        var rootFontSize = root.FontSize; // Actual html computed size or configured initial size.
        var stack = new List<Frame> { new("#root", root, BoxStyle.Initial, null) };
        // CSS counters, tracked only when a stylesheet sets or prints one.
        var counterScopes = sheets.UsesCounters ? new CounterScopes() : null;
        // The quote depth q elements and open-quote/close-quote content share in document order.
        QuoteMarks? quoteMarks = null;
        var path = new List<CssElement>(); // Actual elements only; the synthetic document root is not selectable.
        var result = new DocumentRoot { PageRules = sheets.PageRules, Title = sheets.DocumentTitle, Dark = sheets.Dark, UsesPageAreaMedia = sheets.UsesPageAreaMedia };
        Paragraph? current = null;
        // The display:inline-table table last placed as a block table, the list it is the last child of, its
        // parent's text style, and whether white space followed it (see CreateAnonymousParagraph).
        TableNode? lineTable = null;
        object? lineTableHost = null;
        TextStyle? lineTableStyle = null;
        var lineTableSpace = false;
        // The box of the open cell paragraph when it has padding; cell paragraphs have no other box.
        BoxStyle? currentPadding = null;
        TableMarkup? table = null;
        List<int>? hiddenRows = options.Tagged ? [] : null;
        // The tables a nested table (a table in a cell of another) interrupts, innermost last, with the
        // block boxes that were open in the interrupted cell.
        Stack<(TableMarkup Table, int CellBlocks)>? outerTables = null;
        // Open block boxes (a list, a panel, a heading and what they hold) inside the current table cell:
        // their content is a block tree, kept whole as one cell content, while a flat cell holds text and
        // images only.
        var cellBlocks = 0;
        // Open display:none frames without a box (see Frame.Suppressed): while any is open, no text, image
        // or inline box edge is added.
        var suppressed = 0;
        // Whether any box floats: only then are the children of a closing box searched for runs of floats.
        var floats = false;
        // Elements painted in layers of their own (see AbsoluteBoxes.Layers).
        Dictionary<int, List<(StackPlace Stack, int Offset)>>? layers = null;
        List<(ContainingBlock Node, (StackPlace Stack, int Offset) Layer)>? blockLayers = null;
        // The last anonymous flat cell paragraph flushed into a cell, which a removed block box after it
        // resumes (text around a display:none block joins as if the block were absent).
        TableCellText? lastCellText = null;
        var anonymous = false;
        var elements = 0; var insideStyle = false; var baseSeen = false;
        // The base element's absolute http(s) URL, which relative link hrefs resolve against; null when
        // there is none or it is not one (a relative base resolves against the unknown document URL).
        Uri? baseUri = null;
        // The names in-document links (href="#name") point to, resolved to their elements at the end.
        HashSet<string>? fragmentNames = null;
        // Forward links are known before the tree is built so that a plain inline element that is a
        // fragment target still gets boundary runs; layout records the corner of its first border box.
        HashSet<string>? inlineTargetNames = null;
        foreach (var scan in tokens)
        {
            if (scan.Kind == HtmlTokenKind.Start && scan.Attributes is { } scanAttributes
                && scanAttributes.TryGetValue("href", out var scanHref) && scanHref.Length > 1 && scanHref[0] == '#')
                (inlineTargetNames ??= new(StringComparer.Ordinal)).Add(scanHref[1..]);
        }
        // An unknown start tag met outside a table cell is foster-parented before the table, as Chrome's
        // HTML parser does. Its text is collected into the inserted block until its matching end tag.
        string? fosterTag = null;
        int fosterDepth = 0;
        Paragraph? fosterParagraph = null;
        TextStyle? fosterTextStyle = null;
        // The source elements read so far directly in a picture, with that picture's source offset: the img
        // after them picks its image among them (ImageSource).
        List<(int Picture, HtmlToken Source)>? pictureSources = null;
        // Images written inline as data: URLs, decoded on first use.
        SvgImages? svgImages = null;
        SvgDocument? svg = null;
        var controlGlyphs = new Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)>();
        FormContext? forms = null;
        // html, head and body frames the HTML parser implied (HtmlImpliedElements): they are part of
        // the tree selectors see, but no element or depth limit counts them.
        var impliedOpen = 0; var impliedHead = false;
        // The details elements still open, innermost last: whether each is open, its first summary and
        // where its children end after it (what a closed details keeps).
        var detailsStates = new List<DetailsState>();
        // Collapsible white space right after a summary marker is at the start of its line.
        var trimLeading = false;
        // How many open inline boxes a block inside them has split with no inline content after the block
        // yet (see InlineBox.Interrupted).
        var interrupted = 0;

        // Where the innermost open block's children begin in the child stack (0 for the root).
        int ChildStart(int fromFrame)
        {
            for (var i = fromFrame; i >= 0; i--)
                if (stack[i].Box is not null) return stack[i].ChildStart;
            return 0;
        }

        // The current table cell holds flat text and images (no list box is open in it).
        bool FlatCell() => table?.Cell is not null && cellBlocks == 0;

        // The parent a flat cell's child is checked against (TableMarkup.CheckChild): a block or replaced
        // element inside inline elements written directly in the td or th is checked as the cell's own
        // child, because the block splits those inline elements (SplitInlines) and stands in the cell's
        // content like a block written there. A p keeps its own parent: a p inside an inline element of a
        // cell is not split here.
        string CellChildParent(string child)
        {
            if (!FlatCell() || child == "p" || !InlineTag(stack[^1].Name)) return stack[^1].Name;
            var k = stack.Count - 1;
            while (k > 0 && InlineTag(stack[k].Name)) k--;
            return stack[k].Name is "td" or "th" ? stack[k].Name : stack[^1].Name;
        }

        // The frame whose box holds the open inline content: the nearest block box (an atomic inline box
        // included), flat table cell or caption, or the root.
        int ContainingFrame()
        {
            var k = stack.Count - 1;
            while (k > 0 && stack[k].Box is null && stack[k].Name is not ("td" or "th" or "caption")) k--;
            return k;
        }

        // A block box starts inside inline elements (CSS 2.1 section 9.2.1.1): the inline boxes are broken
        // around it. The line boxes before it end with the boxes still open, so line layout closes them
        // without their end edges, as at a line wrap; the content after the block carries them on with
        // continuation starts (ResumeInlines). An anonymous paragraph that holds nothing but box starts
        // without a horizontal edge or collapsible spaces makes no line box (CSS 2.1 section 9.4.2), so it
        // is dropped and the block's margins collapse through it, as in Chrome. A paragraph or heading becomes a
        // panel around its blocks (HoldBlocks). A block inside a pre or a cell's flat paragraph, inside an inline child of a flex or grid container (a blockified item) or inside a
        // relatively positioned inline element is not split here.
        void SplitInlines(int offset)
        {
            if (suppressed > 0) return;
            HoldBlocks();
            var k = ContainingFrame();
            if (ParagraphTag(stack[k].Name) && !stack[k].HoldsBlocks)
                throw new FactsPdfException("FPDF1101", BlockInParagraph, offset);
            var split = false;
            for (var i = k + 1; i < stack.Count; i++)
            {
                var frame = stack[i];
                if (ParagraphTag(frame.Name))
                    throw new FactsPdfException("FPDF1101", BlockInParagraph, offset);
                if (frame.FlexItem)
                    throw new FactsPdfException("FPDF1101",
                        "A block inside an inline child of a flex or grid container (a blockified item that would hold anonymous blocks) is not supported.", offset);
                if (frame.BoxStyle.RelativePosition)
                    throw new FactsPdfException("FPDF1201",
                        "position:relative on an inline element that contains a block is not supported: the offset would move the block too.", offset);
                split = true;
                if (frame.Inline is { Interrupted: false } box)
                {
                    box.Interrupted = true;
                    interrupted++;
                }
            }
            if (split && current is not null && !current.Runs.HasBreak() && !TextLines.HasTextContent(current, cancellation))
            {
                current = null;
                anonymous = false;
                currentPadding = null;
            }
        }

        // A block starts in a p or heading (CSS 2.1 section 9.2.1.1): the element becomes a panel that holds the
        // block and, before and after it, anonymous paragraphs. Its margins then stand outside the panel. One
        // without a box of its own, with columns, or with a first line or letter of its own stays as it is, and SplitInlines
        // refuses the block.
        void HoldBlocks()
        {
            var k = ContainingFrame();
            var frame = stack[k];
            if (suppressed > 0 || frame.HoldsBlocks || frame.Box is not { } box || frame.Name != "p" && !HeadingKeep.IsHeading(frame.Name)
                || frame.FirstLine is not null || frame.FirstLetter is not null || frame.BoxStyle.Flex.IsMultiColumn) return;
            var (style, boxStyle) = ParagraphPanel(frame.Style, frame.BoxStyle);
            box.BecomePanel(style, boxStyle);
            stack[k] = frame with { Style = style, BoxStyle = boxStyle, HoldsBlocks = true };
            if (current is null) return;
            if (current.Runs.HasBreak() || TextLines.HasTextContent(current, cancellation))
            {
                current = Restyled(current, style);
                anonymous = true;
            }
            else current = null;
        }

        // Inline content follows a block that split the inline boxes around it: the boxes carry on in a new
        // anonymous paragraph with continuation starts, outermost first, which take no start edge.
        void ResumeInlines()
        {
            if (interrupted == 0) return;
            for (var i = ContainingFrame() + 1; i < stack.Count; i++)
            {
                if (stack[i].Inline is not { Interrupted: true } box) continue;
                box.Interrupted = false;
                interrupted--;
                if (current is null)
                {
                    current = FlatCell() && table!.Cell is { } cell
                        ? new Paragraph(cell.Style, cell.SourceOffset)
                        : new Paragraph(stack[^1].Style, stack[^1].SourceOffset);
                    anonymous = true;
                }
                current.Runs.Add(new InlineBoxRun(box, true, box.Style, Continuation: true));
            }
        }

        // text-indent moves the first line of a block only, not the text that goes on after a block inside it.
        bool FollowsBlock()
        {
            if (FlatCell()) return table!.Cell!.Contents.Count > 0;
            // Text between the items of a flex or grid container is an item, a block of its own.
            if (stack[ContainingFrame()].Box is { BoxStyle.HasItems: true }) return false;
            for (var i = children.Count - 1; i >= ChildStart(stack.Count - 1); i--)
                if (children[i] is not BlockNode { BoxStyle.Float: not BoxFloat.None }) return true;
            return false;
        }

        void Flush()
        {
            if (current is not null)
            {
                if (anonymous && current.Style.FirstLineIndent.Value != 0 && FollowsBlock())
                    current = Restyled(current, current.Style with { FirstLineIndent = default });
                if (FlatCell() && table!.Cell is { } cell)
                {
                    // Formatting whitespace and empty inline wrappers are not
                    // anonymous flow items. Explicit p margins are retained.
                    if (!anonymous || current.Runs.HasBreak() || TextLines.HasTextContent(current, cancellation))
                    {
                        var text = currentPadding is null ? new TableCellText(current) : new PaddedTableCellText(current, currentPadding);
                        cell.Contents.Add(text);
                        lastCellText = anonymous ? text : null;
                    }
                }
                // The boxes a block split carry on into a paragraph that then got no content (only
                // continuation starts and edges without width): it makes no line box.
                else if (!(anonymous && HasContinuation(current) && !current.Runs.HasBreak()
                    && !TextLines.HasTextContent(current, cancellation)))
                {
                    current.IsAnonymous = anonymous;
                    children.Add(current);
                }
            }
            current = null;
            currentPadding = null;
            anonymous = false;
        }
        // Replaces every run of floated boxes among the children from start on with one anonymous row
        // (FloatRole.Row), which FlexLayout lays out as floats. Nothing may flow beside a float: the
        // box after a run clears it, or the run ends its parent and the parent contains its floats.
        // The row of floats that is all a box holds, when the box is as wide as the one around it.
        static BlockNode? FloatShell(BlockNode node)
        {
            var box = node.BoxStyle;
            return node.Children is [BlockNode { BoxStyle.Floats: FloatRole.Row } row] && box.Width is null or { IsPercent: true, Value: 100, Fixed: 0 } && box.MinWidth is null && box.MaxWidth is null
                && box.MarginLeft.Value == 0 && box.MarginRight.Value == 0 && !box.MarginLeftAuto && !box.MarginRightAuto
                && box.PaddingLeft.Value == 0 && box.PaddingRight.Value == 0
                && box.BorderLeft.EffectiveWidth == 0 && box.BorderRight.EffectiveWidth == 0 && box.Clear == BoxClear.None ? row : null;
        }
        // Two boxes that hold nothing but floats, as one box with one row of both runs; null when they are not such
        // boxes or differ in direction.
        static BlockNode? JoinFloats(BlockNode first, BlockNode second)
        {
            if (FloatShell(first) is not { } row || FloatShell(second) is not { } later || first.Style.Direction != second.Style.Direction
                || row.FloatsBelow || later.FloatsBelow) return null;
            foreach (var floated in later.Children)
                if (floated is BlockNode { BoxStyle.Clear: not BoxClear.None }) return null;
            var joinedRow = new BlockNode("div", row.Style,
                row.BoxStyle with { FloatRunStarts = [.. row.BoxStyle.FloatRunStarts ?? [], row.Children.Count] }, row.SourceOffset);
            foreach (var floated in row.Children) joinedRow.Add(floated);
            foreach (var floated in later.Children) joinedRow.Add(floated);
            var joined = new BlockNode(first.Name, first.Style, first.BoxStyle, first.SourceOffset) { LeaksFloats = first.LeaksFloats || second.LeaksFloats };
            joined.Add(joinedRow);
            return joined;
        }
        // Boxes whose last floats reach below them (GatherFloats.Leak), with where those floats start, and the
        // ones that became the block content of a table cell, which must stay the cell's last content.
        Dictionary<BlockNode, int>? leaking = null;
        List<(TableCell Cell, BlockNode Node, int Offset)>? cellLeaks = null;
        void GatherFloats(int start, Frame? parent)
        {
            static bool Floated(BlockChild child) => child is BlockNode { BoxStyle.Float: not BoxFloat.None };
            // A box that holds nothing but the blank tables of a clearfix (or nothing at all): what those
            // tables clear together, or null when the box has other content.
            static BoxClear? ShellClear(BlockNode node)
            {
                var clear = BoxClear.None;
                foreach (var child in node.Children)
                {
                    if (child is not BlockNode { BoxStyle: { Floats: FloatRole.Barrier } barrier }) return null;
                    clear = barrier.Clear == BoxClear.None ? clear : clear == BoxClear.None || clear == barrier.Clear ? barrier.Clear : BoxClear.Both;
                }
                return clear;
            }
            const string notContained = "Floats that end a box which does not contain them are not supported: clear them (a clearfix, or an empty box with clear) or let the box contain them (overflow other than visible, a float, an inline-block or a flex item).";
            // Chrome's html and a box that starts a block formatting context are as tall as their floats.
            bool Contains(Frame? frame) => frame is not { } holder || holder.Name == "body" && !holder.BoxStyle.HasLayoutPaint
                || holder.BoxStyle.Float != BoxFloat.None || holder.Outer is not null
                || holder.BoxStyle.IsScrollContainer
                || holder.BoxStyle.Flex.TablePart != TablePart.None
                || stack.Count > 1 && stack[^2].Box is { BoxStyle.HasItems: true };
            // The floats reach below a box that does not contain them, down to the end of the block formatting
            // context around it. While nothing follows the box up to there, and the box shows nothing of its
            // own height (no paint, padding, margin or height), that looks as if the box contained them; the
            // box is noted and checked when what is around it closes. A box that shows where it ends (paint, a
            // top margin, vertical padding or borders) ends above the floats: the answer is true, and the row
            // of floats is then laid out below the boxes it ends (BlockNode.FloatsBelow).
            bool Leak(Frame holder, int offset, bool alone)
            {
                var box = holder.BoxStyle;
                // The margins of a box that holds nothing else collapse through it, and Chrome places the floats
                // below what they collapse to.
                if (alone && (box.MarginTop.Value != 0 || box.MarginBottom.Value != 0) && box.MinHeight is null
                    && box.PaddingTop.Value == 0 && box.PaddingBottom.Value == 0
                    && box.BorderTop.EffectiveWidth == 0 && box.BorderBottom.EffectiveWidth == 0)
                    throw new FactsPdfException("FPDF1201",
                        "Floats that are the only content of a box with a top or bottom margin, which then collapses through the box, are not supported: clear them inside the box.", offset);
                if (holder.Box is not { } node || box.HasItems || box.Flex.IsMultiColumn || box.Height is not null
                    || box.MaxHeight is not null || box.ClipsY || holder.Name == "fieldset"
                    || box.RelativePosition || box.AbsolutePosition || ListTag(holder.Name) || holder.Name == "li")
                    throw new FactsPdfException("FPDF1201", notContained, offset);
                // Before the node becomes a key: a record's hash covers its properties.
                node.LeaksFloats = true;
                (leaking ??= []).Add(node, offset);
                return box.HasPaint || box.MinHeight is not null || box.MarginTop.Value != 0 || box.MarginBottom.Value != 0
                    || box.PaddingTop.Value != 0 || box.PaddingBottom.Value != 0
                    || box.BorderTop.EffectiveWidth > 0 || box.BorderBottom.EffectiveWidth > 0;
            }
            // Whether the box holds nothing in the flow but floats, so that margins collapse through it.
            static bool Through(BlockNode node)
            {
                var box = node.BoxStyle;
                if (box.Floats == FloatRole.Row) return true;
                if (box.MinHeight is not null || box.PaddingTop.Value != 0 || box.PaddingBottom.Value != 0
                    || box.BorderTop.EffectiveWidth > 0 || box.BorderBottom.EffectiveWidth > 0) return false;
                for (var i = 0; i < node.Count; i++)
                    if (node[i] is not BlockNode child || !Through(child)) return false;
                return true;
            }
            // The row of floats that ends the box, through the boxes it ends.
            static void FloatsBelow(BlockNode node)
            {
                while (node.Count > 0 && node[^1] is BlockNode last)
                {
                    if (last.BoxStyle.Floats == FloatRole.Row)
                    {
                        last.FloatsBelow = true;
                        return;
                    }
                    node = last;
                }
            }
            if (leaking is { Count: > 0 })
                for (var i = start; i < children.Count; i++)
                {
                    if (children[i] is not BlockNode leaky || !leaking.Remove(leaky, out var offset)) continue;
                    // Boxes that hold nothing but floats have no height, so the floats of the next such box
                    // are placed after those of this one as if all stood in one box.
                    while (i + 1 < children.Count && children[i + 1] is BlockNode next && leaking.ContainsKey(next)
                        && JoinFloats(leaky, next) is { } joined)
                    {
                        leaking.Remove(next);
                        children.RemoveAt(i + 1);
                        children[i] = leaky = joined;
                    }
                    if (i != children.Count - 1) throw new FactsPdfException("FPDF1201", notContained, offset);
                    if (!Contains(parent) && Leak(parent!.Value, offset, i == start && Through(leaky))) FloatsBelow(leaky);
                }
            for (var i = start; i < children.Count; i++)
            {
                if (!Floated(children[i])) continue;
                var first = (BlockNode)children[i];
                if (i > start && children[i - 1] is Paragraph)
                    throw new FactsPdfException("FPDF1201",
                        "A float after text or inline content of the same box stands beside that line, which is not supported.", first.SourceOffset);
                var end = i + 1;
                bool left = first.BoxStyle.Float == BoxFloat.Left, right = !left;
                for (; end < children.Count && Floated(children[end]); end++)
                {
                    // clear on a float moves it below the earlier floats of that side, which the row does not lay out.
                    var later = ((BlockNode)children[end]).BoxStyle;
                    if (later.Clear == BoxClear.Both || later.Clear == BoxClear.Left && left || later.Clear == BoxClear.Right && right)
                        throw new FactsPdfException("FPDF1201", "clear on a float that follows other floats is not supported.", ((BlockNode)children[end]).SourceOffset);
                    if (later.Float == BoxFloat.Left) left = true;
                    else right = true;
                }
                var below = false;
                if (end == children.Count)
                {
                    if (!Contains(parent)) below = Leak(parent!.Value, first.SourceOffset, i == start);
                }
                else
                {
                    bool Covers(BoxClear value) => value == BoxClear.Both || value == BoxClear.Left && !right || value == BoxClear.Right && !left;
                    var (clear, plainTop) = children[end] switch
                    {
                        // The blank table of a clearfix has no margins and nothing collapses through it.
                        BlockNode { BoxStyle: { Floats: FloatRole.Barrier } barrier } => (barrier.Clear, true),
                        BlockNode { Children: [Paragraph only] } heading when ParagraphTag(heading.Name)
                            => (heading.BoxStyle.Clear, only.Style.MarginBefore == 0 && only.Style.PercentMarginBefore is null),
                        // An empty box with a clearfix of its own (<div class="clearfix">) does not clear, but
                        // its ::after table does: the box starts beside the floats and ends below them, so
                        // what follows stands as after a clearing box. Only paint of its own would show that
                        // it starts higher.
                        BlockNode { BoxStyle: var shell } node when !Covers(shell.Clear) && ShellClear(node) is { } inner && Covers(inner)
                            => (inner, shell.MarginTop.Value == 0 && shell.PaddingTop.Value == 0 && !shell.HasPaint
                                && shell.Height is null && shell.MinHeight is null && !shell.HasItems),
                        BlockNode { BoxStyle: var next } node => (next.Clear, next.MarginTop.Value == 0
                            && (ShellClear(node) is not null || next.PaddingTop.Value != 0 || next.BorderTop.EffectiveWidth > 0 || next.HasItems)),
                        // A table as wide as the box around it fits beside no float, so it stands below them all
                        // as with clear:both (CSS 2 section 9.5: a table's border box must not overlap a float).
                        TableNode nextTable => (nextTable.LayoutBox is { Width: { IsPercent: true, Value: >= 100, Fixed: 0 }, MarginLeftAuto: false, MarginRightAuto: false } wide
                                && wide.MarginLeft.Value >= 0 && wide.MarginRight.Value >= 0 ? BoxClear.Both : nextTable.LayoutBox.Clear,
                            nextTable.LayoutBox.MarginTop.Value == 0),
                        _ => (BoxClear.None, false)
                    };
                    if (!Covers(clear))
                        throw new FactsPdfException("FPDF1201",
                            "Content beside a float is not supported: what follows a run of floats must clear them (clear, or a clearfix on their parent).", first.SourceOffset);
                    // With clearance the top margin (the box's own, or a first child's that collapses
                    // through its top) shares the room of the floats, which is not laid out.
                    if (!plainTop)
                        throw new FactsPdfException("FPDF1201",
                            "A box that clears floats is supported with no top margin of its own and none collapsing through its top (an empty box, or one with top padding or a top border).", first.SourceOffset);
                }
                var row = new BlockNode("div", parent?.Style ?? first.Style, FloatRowBox, first.SourceOffset) { FloatsBelow = below };
                for (var k = i; k < end; k++) row.Add(children[k]);
                children.RemoveRange(i, end - i);
                children.Insert(i, row);
            }
        }
        // The stacking contexts around the element about to open, and its own place in them.
        StackPlace PlaceInStack(BoxStyle box, int offset)
        {
            var contexts = new List<(int, int)>();
            for (var i = 1; i < stack.Count; i++)
            {
                var (around, item) = (stack[i].BoxStyle, stack[i - 1].Box is { BoxStyle.HasItems: true });
                var ordered = around.ZIndex is not null && (around.RelativePosition || around.AbsolutePosition || item);
                if (ordered || around.FixedPosition || around.Effects.CreatesStackingContext)
                    contexts.Add((ordered ? around.ZIndex!.Value : 0, stack[i].SourceOffset));
            }
            contexts.Add((box.ZIndex ?? 0, offset));
            return new([.. contexts]);
        }
        // Whether the frame is a block the page's flow lays out directly: not in or as an item, a float, an inline-block,
        // a table, columns or an absolutely positioned box, which are laid out on their own.
        bool InPageFlow(int index)
        {
            if (stack[index].Box is null || stack[index].Outer is not null) return false;
            for (var i = 1; i <= index; i++)
            {
                var frame = stack[i];
                if (frame.Box is null && frame.Name is not ("html" or "body") || frame.Outer is not null || frame.BoxStyle.Float != BoxFloat.None
                    || i < index && (frame.BoxStyle.HasItems || frame.BoxStyle.Flex.IsMultiColumn)) return false;
            }
            return true;
        }
        // Whether what is placed in the frame finds its place on the page once it is laid out: the frame and those around it
        // are blocks in the page's flow, flex or grid items, floats or absolutely positioned boxes.
        bool Placeable(int index)
        {
            for (var i = 1; i <= index; i++)
            {
                var frame = stack[i];
                if (frame.Box is null && frame.Name is not ("html" or "body") || frame.Outer is not null && !frame.BoxStyle.AbsolutePosition
                    || i < index && frame.BoxStyle.Flex.IsMultiColumn || frame.BoxStyle.Flex.TablePart != TablePart.None) return false;
            }
            return table is null;
        }
        // An element Chrome paints in a layer of its own. own is its block, if it has one.
        void RecordLayer(BoxStyle box, ContainingBlock? own, int offset)
        {
            for (var i = stack.Count - 1; i > 0; i--)
            {
                if (!stack[i].BoxStyle.AbsolutePosition || stack[i].Outer is null && !stack[i].Detached) continue;
                if (result.Absolutes?.All.FindLast(absolute => absolute.SourceOffset == stack[i].SourceOffset) is not { } holder) return;
                // Painted inside that box, unless its z-index reaches past one that has none.
                if (box.ZIndex is not (null or 0) && stack[i].BoxStyle.ZIndex is null) holder.HoldsLevels = true;
                var place = PlaceInStack(box, offset);
                if (holder.LastLayer is not { } last || place.CompareTo(last) > 0) holder.LastLayer = place;
                return;
            }
            if (own is not null && Placeable(stack.Count - 1) && !stack[^1].BoxStyle.Flex.IsMultiColumn)
            {
                (blockLayers ??= []).Add((own, (PlaceInStack(box, offset), offset)));
                return;
            }
            var block = -1;
            for (var i = 1; i < stack.Count && (stack[i].Box is null && stack[i].Name is "html" or "body" || InPageFlow(i)); i++)
                if (stack[i].Box is not null) block = i;
            var key = block >= 0 ? stack[block].SourceOffset : -1;
            layers ??= [];
            if (!layers.TryGetValue(key, out var held)) layers.Add(key, held = []);
            held.Add((PlaceInStack(box, offset), offset));
        }
        // Hands a box with position:absolute or fixed to its containing block (CSS 2.1 section 10.1): the nearest
        // positioned or transformed ancestor, or the page area; a fixed one takes only a transformed ancestor.
        void PlaceOutOfFlow(string name, BlockChild node, TextStyle style, BoxStyle box, int offset)
        {
            var host = 0;
            for (var i = stack.Count - 1; i > 0 && host == 0; i--)
                if (stack[i].BoxStyle.Effects.HasTransform
                    || !box.FixedPosition && (stack[i].BoxStyle.RelativePosition || stack[i].BoxStyle.AbsolutePosition)) host = i;
            string? refused = null;
            if (name is "html" or "body") refused = "on html or body";
            else if (box.ZIndex < 0) refused = "with a negative z-index, which paints below the page's content,";
            else if (table is not null && !(box.FixedPosition && host == 0)) refused = "inside a table";
            else if (AnyFrame(stack, f => f.BoxStyle.Flex.TablePart != TablePart.None) && !(box.FixedPosition && host == 0)) refused = "inside a display:table box";
            else if (host == 0 && sheets.IgnoredRelative && !box.FixedPosition) refused = "beside position:relative on html or in a table";
            // The hint makes its box a containing block in Chrome, and it is not kept on the box here.
            else if (sheets.WillChangeContains || AnyFrame(stack, f => f.BoxStyle.ContainsHint))
                refused = "inside a box with a will-change that names transform, filter, contain, position or a property like them, which makes that box its containing block,";
            // Chrome places it in the grid area its grid-row and grid-column name, not in the padding box.
            else if (host > 0 && stack[host].BoxStyle.IsGridContainer
                && (box.Flex.RowStart != default || box.Flex.RowEnd != default || box.Flex.ColumnStart != default || box.Flex.ColumnEnd != default))
                refused = "with a grid-row or grid-column, which places it in a grid area of the grid that is its containing block,";
            else if (host > 0 && (stack[host].Box is null || !Placeable(host))) refused = "whose containing block is an inline element, or is or lies in an inline-block or columns,";
            else if (TranslucentHolder(host)) refused = "inside a translucent or transformed absolutely positioned box";
            else if (style.RightToLeft || (host > 0 ? stack[host].Style : stack[^1].Style).RightToLeft) refused = "in right-to-left content";
            bool TranslucentHolder(int last)
            {
                for (var i = 1; i <= last; i++)
                    if (stack[i].BoxStyle is { AbsolutePosition: true, Effects.CreatesStackingContext: true }) return true;
                return false;
            }
            for (var i = host + 1; i < stack.Count && refused is null; i++)
                if (stack[i].BoxStyle.Effects.CreatesStackingContext) refused = "inside a translucent box that is not its containing block";
                else if (stack[i].Inline is not null || stack[i].Box is null && InlineTag(stack[i].Name)) refused = "inside an inline element";
            if (refused is not null)
                throw new FactsPdfException("FPDF1202", $"position:{(box.FixedPosition ? "fixed" : "absolute")} {refused} is not supported.".Replace(", is", " is", StringComparison.Ordinal), offset);
            // Where the box would stand in the flow: known as long as only blocks lie between it and its containing block.
            List<BoxStyle>? between = [];
            for (var i = Math.Max(host, 1); i < stack.Count && between is not null; i++)
            {
                var frame = stack[i];
                if (frame.Box is null && frame.Name is "html" or "body") continue;
                if (frame.Box is null || ListTag(frame.Name) || frame.Name == "li" || frame.BoxStyle.HasItems || frame.BoxStyle.Flex.IsMultiColumn
                    || i > host && (frame.BoxStyle.Float != BoxFloat.None || frame.BoxStyle.AbsolutePosition)
                    || i > host && frame.BoxStyle.RelativePosition || TextDirection.BlockShare(frame.Style) is not null) between = null;
                else if (i > host) between.Add(frame.BoxStyle);
            }
            var ancestors = new int[stack.Count];
            for (var i = 0; i < ancestors.Length; i++) ancestors[i] = stack[i].SourceOffset;
            var absolute = new AbsoluteBox(node, between?.ToArray(), box.FixedPosition && host == 0,
                sheets.LastMarginAuto(CssProperty.MarginTop), sheets.LastMarginAuto(CssProperty.MarginBottom),
                PlaceInStack(box, offset), ancestors, offset)
            {
                // Nothing stands before it in its containing block: the flow would put it at the top of the content box.
                StaticTop = host > 0 && host == stack.Count - 1 && stack[host].ChildStart == children.Count && current is null
                    && stack[host].BoxStyle.PaddingTop is { IsPercent: false } above ? above.Value : null
            };
            var boxes = result.Absolutes ??= new();
            boxes.All.Add(absolute);
            if (host == 0) boxes.OnPage.Add(absolute);
            else (((ContainingBlock)stack[host].Box!).Absolutes ??= []).Add(absolute);
        }
        void Pop()
        {
            var closing = stack[^1];
            if (closing.Box is { BoxStyle.DisplayNone: true } hidden)
            {
                // Validate the hidden subtree normally, then remove it as a
                // single block. This keeps it out of heading lookahead, font
                // resolution, page layout and PDF paint/byte budgets.
                // Its own children are dropped with it; its siblings are the parent's tail.
                children.RemoveRange(closing.ChildStart, children.Count - closing.ChildStart);
                var siblingStart = ChildStart(stack.Count - 2);
                if (children.Count == siblingStart || !ReferenceEquals(children[^1], hidden))
                    throw new InvalidOperationException("Hidden report block is not the current sibling.");
                children.RemoveAt(children.Count - 1);
                // Hiding a block must not leave a phantom paragraph boundary
                // between adjacent direct text. The block's opening tag
                // flushed the preceding anonymous paragraph; resume it here
                // so subsequent direct text/inline runs behave exactly as
                // if the hidden block had never existed.
                // Inside a table only a block nested in a cell's block content has its siblings here;
                // the outermost block of a flat cell resumes the cell's anonymous paragraph instead.
                // (cellBlocks still counts the closing block.) A details' ::before box is no content:
                // content after a hidden summary starts anew.
                if (current is null && (table is null || cellBlocks > 1) && children.Count > siblingStart
                    && !(stack.Count > 1 && stack[^2].Name == "details" && detailsStates.Count > 0 && children.Count <= detailsStates[^1].ContentStart)
                    && children[^1] is Paragraph { IsAnonymous: true } before)
                {
                    children.RemoveAt(children.Count - 1);
                    current = before;
                    anonymous = true;
                }
                else if (current is null && cellBlocks == 1 && table?.Cell is { } hiddenCell && lastCellText is { } text
                    && hiddenCell.Contents.Count > 0 && ReferenceEquals(hiddenCell.Contents[hiddenCell.Contents.Count - 1], text))
                {
                    hiddenCell.Contents.RemoveLast();
                    current = text.Paragraph;
                    currentPadding = null;
                    anonymous = true;
                    lastCellText = null;
                }
            }
            else
            {
                if (floats && closing.Box is not null) GatherFloats(closing.ChildStart, closing);
                // A fieldset with a legend becomes the column of its legend and its body.
                if (closing.Name == "fieldset" && closing.Box is { } fieldset && closing.Outer is null
                    && ReferenceEquals(children[closing.ChildStart - 1], fieldset)
                    && FieldsetLegend.Split(fieldset, children, closing.ChildStart))
                {
                    if (table?.Cell is not null && cellBlocks == 1)
                        throw new FactsPdfException("FPDF1201", "A fieldset with a legend directly in a table cell is not supported; put it in a div.", fieldset.SourceOffset);
                    closing = closing with { Box = (BlockNode)children[closing.ChildStart - 1] };
                }
                else closing.Box?.TakeChildren(children, closing.ChildStart);
                // A display:table panel becomes a table of its row and cell children (CssTable).
                if (closing.Box is { BoxStyle.Flex.TablePart: not TablePart.None } part)
                {
                    var parentPart = stack.Count > 1 && stack[^2].Box is { } holder ? holder.BoxStyle.Flex.TablePart : TablePart.None;
                    var inCell = table?.Cell is not null && cellBlocks == 1;
                    if (closing.Outer is not null || closing.FlexItem || inCell && part.BoxStyle.Flex.TablePart != TablePart.Table
                        || !ReferenceEquals(children[^1], part))
                        throw new FactsPdfException("FPDF1201",
                            "display:table, table-row and table-cell are supported on report panels in block flow, not on a flex or grid item, an inline box or a positioned box.", part.SourceOffset);
                    // The innermost table closes first, so a nesting past the limit is refused before any is built.
                    if (part.BoxStyle.Flex.TablePart == TablePart.Table)
                        CheckTableDepth(CssTableDepth(stack) + (table is null ? 0 : 1 + (outerTables?.Count ?? 0)), part.SourceOffset);
                    // A floated table is a float as wide as its content with the table in it. A width would be the
                    // table's, and the float's from it, which is not laid out.
                    BlockNode? floated = null;
                    if (part.BoxStyle is { Flex.TablePart: TablePart.Table, Float: not BoxFloat.None } floatBox)
                    {
                        if (inCell || floatBox.Width is not null || floatBox.MinWidth is not null || floatBox.MaxWidth is not null)
                            throw new FactsPdfException("FPDF1201",
                                "A floated display:table box is supported without a width and not directly in a table cell.", part.SourceOffset);
                        floated = new BlockNode("div", part.Style, BoxStyle.Initial with
                        {
                            Float = floatBox.Float, Clear = floatBox.Clear,
                            MarginTop = floatBox.MarginTop, MarginBottom = floatBox.MarginBottom, MarginLeft = floatBox.MarginLeft, MarginRight = floatBox.MarginRight,
                        }, part.SourceOffset);
                        floated.Add(CssTable.Build(part, cancellation, floatBox with
                        {
                            Float = BoxFloat.None, Clear = BoxClear.None, MarginTop = default, MarginBottom = default, MarginLeft = default, MarginRight = default,
                            MarginLeftAuto = false, MarginRightAuto = false,
                        }));
                        children[^1] = floated;
                    }
                    else if (part.BoxStyle.Flex.TablePart == TablePart.Table) children[^1] = CssTable.Build(part, cancellation);
                    else if (parentPart != TablePart.Table && !(parentPart == TablePart.Row && part.BoxStyle.Flex.TablePart == TablePart.Cell))
                        throw new FactsPdfException("FPDF1201",
                            "A display:table-row or display:table-cell box outside a display:table box (which a browser wraps in anonymous table boxes) is not supported.", part.SourceOffset);
                    if (part.BoxStyle.Flex.TablePart == TablePart.Table)
                    {
                        // Directly in a td or th the table is the cell's block content, in an anonymous block.
                        var cellBlock = floated;
                        if (floated is not null) { }
                        else if (inCell)
                        {
                            cellBlock = new BlockNode("div", part.Style, BoxStyle.Initial, part.SourceOffset);
                            cellBlock.Add(children[^1]);
                            children[^1] = cellBlock;
                        }
                        // The frame opened as a block of the cell and no longer closes as one.
                        else if (table?.Cell is not null) cellBlocks--;
                        closing = closing with { Box = cellBlock };
                    }
                }
                // The outermost block (a list, panel, heading ...) of a cell becomes one content of the cell instead of a child of
                // the block that holds the table. An atomic inline box is in its paragraph instead.
                if (closing.Box is not null && closing.Outer is null && table?.Cell is { } listCell && cellBlocks == 1)
                {
                    if (!ReferenceEquals(children[^1], closing.Box))
                        throw new InvalidOperationException("Cell list is not the current child.");
                    children.RemoveAt(children.Count - 1);
                    // A cell contains its floats, as long as nothing in it follows the box they reach below
                    // but more boxes of floats alone, whose floats then join those of the first.
                    var leaks = leaking is not null && leaking.Remove(closing.Box, out var leakOffset) ? leakOffset : -1;
                    if (leaks >= 0 && cellLeaks is [.., var (leakCell, earlier, earlierOffset)] && ReferenceEquals(leakCell, listCell)
                        && listCell.Contents[^1] is TableCellBlock { Node: var lastBlock } && ReferenceEquals(lastBlock, earlier)
                        && JoinFloats(earlier, closing.Box) is { } joined)
                    {
                        listCell.Contents.RemoveLast();
                        listCell.Contents.Add(new TableCellBlock(joined));
                        cellLeaks[^1] = (listCell, joined, earlierOffset);
                    }
                    else
                    {
                        listCell.Contents.Add(new TableCellBlock(closing.Box));
                        if (leaks >= 0) (cellLeaks ??= []).Add((listCell, closing.Box, leaks));
                    }
                }
            }
            if (closing.Box is not null && table?.Cell is not null) cellBlocks--;
            if (closing.Suppressed) suppressed--;
            if (closing.Inline is { Interrupted: true } split)
            {
                split.Interrupted = false;
                interrupted--;
            }
            // The paragraph around an atomic inline box continues after it.
            if (closing.Outer is { } outer)
            {
                current = outer.Current;
                anonymous = outer.Anonymous;
                currentPadding = outer.Padding;
                trimLeading = outer.TrimLeading;
                lastCellText = outer.LastCellText;
            }
            stack.RemoveAt(stack.Count - 1);
            path.RemoveAt(path.Count - 1);
            counterScopes?.Close(stack.Count - 1);
        }
        // The open element's ::after: inline text joins its content, a block box is its last child.
        void AfterText() => AddGenerated(Realize(stack[^1].After));
        void AddGenerated(object? generated)
        {
            if (generated is GeneratedAtom atom && suppressed == 0) AddInlineBlock(atom.Node, atom.Node.SourceOffset);
            // The split ends a line that has content; where there is none it adds nothing.
            else if (generated is GeneratedBreak)
            {
                if (suppressed == 0 && current is { Runs: [.., { IsBreak: false }] }) Add("", stack[^1].Style, true);
            }
            else if (generated is GeneratedText text)
            {
                if (text.Inline is not null) AddInlineBoxEdge(text.Inline, true);
                Add(text.Text, text.Style);
                if (text.Inline is not null) AddInlineBoxEdge(text.Inline, false);
            }
        }
        void AfterBox() { if (Realize(stack[^1].After) is BlockNode box && !stack[^1].Suppressed) children.Add(box); }
        // A suppressed element added nothing and opened no paragraph, so the one around it stays open.
        void Close() { AfterText(); if (!stack[^1].Suppressed) Flush(); AfterBox(); Pop(); }
        // The first summary child has closed: the user-agent shadow tree shows it before the rest of
        // the details' children, so children written before it move behind it. Text on both sides of
        // it is one run of content (the content slot holds both), so the paragraph continues.
        void EndSummary(DetailsState state)
        {
            state.SummaryDepth = -1;
            var length = children.Count - state.SummaryStart;
            if (length <= 0) { state.AfterSummary = Math.Min(state.ContentStart, children.Count); return; }
            if (state.SummaryStart > state.ContentStart)
            {
                var summary = children.GetRange(state.SummaryStart, length);
                children.RemoveRange(state.SummaryStart, length);
                children.InsertRange(state.ContentStart, summary);
                state.AfterSummary = state.ContentStart + length;
                if (current is null && children.Count > state.AfterSummary && children[^1] is Paragraph { IsAnonymous: true } before)
                {
                    children.RemoveAt(children.Count - 1);
                    current = before;
                    anonymous = true;
                }
            }
            else state.AfterSummary = children.Count;
        }
        // A details without a summary child shows the default summary of its user-agent shadow tree:
        // the localized label (Details in Chrome's en-US locale) after the disclosure marker. It is
        // no element of the document, so author rules never match it; it inherits from the details.
        void DefaultSummary(TextStyle detailsStyle, BoxStyle detailsBox, int offset)
        {
            var state = detailsStates[^1];
            path.Add(new CssElement("summary", null, default, HtmlAttributes.None));
            var (summaryStyle, summaryBox) = sheets.Compute(ElementDefaults(detailsStyle, sharedDefaults), false, detailsStyle, root,
                rootFontSize, detailsBox, path, false, true, offset, default, pseudoName: "div", uaName: "summary", authorRules: false);
            var summary = new BlockNode("div", summaryStyle, summaryBox, offset);
            children.Add(summary);
            stack.Add(new("summary", summaryStyle, summaryBox, summary, offset, children.Count, stack[^1].AlignStart));
            if (table?.Cell is not null) cellBlocks++;
            AddReplaced(DisclosureMarker(summaryStyle, state.Open, offset), "summary marker", offset);
            trimLeading = true;
            Add(DefaultSummaryLabel, summaryStyle);
            Close();
            state.SummarySeen = true;
            state.SummaryStart = state.ContentStart;
            state.AfterSummary = children.Count;
        }
        // Computes an element's ::before or ::after (the element is the last entry of path) and
        // returns the box it generates: a block box (in a flex container, or with display:block or
        // flex), inline text, or null when content is none or normal or display is none.
        object? Generate(CssPseudoElement pseudo, string name, TextStyle style, BoxStyle box, int offset)
        {
            // A replaced image generates no ::before or ::after box in a browser,
            // nor does a text field, but a checkbox or radio button does.
            if (name == "img" || ReplacedTag(name) || name == "input"
                && path[^1].Attributes?.GetValueOrDefault("type")?.ToLowerInvariant() is not ("checkbox" or "radio")) return null;
            // Nor does an element that display:none removes, itself or through an ancestor.
            if (!options.Strict && (box.DisplayNone || suppressed > 0 || InHiddenSubtree())) return null;
            var (display, content) = sheets.PseudoKeys(path, pseudo);
            if (content is null || content[0] is not ('"' or CounterContent.Marker) || display == "none") return null;
            // A clearfix: a blank display:table box, which has no height and only keeps the margins on
            // its two sides apart (and, with clear, stands below the floats before it).
            var clearfix = display == "table";
            if (clearfix && (box.HasItems || !Container(name) || ListTag(name) || name == "html" || table is not null
                    || content[0] != '"' || !content.AsSpan(1).IsWhiteSpace() || content.Length > 1 && style.PreserveSpaces))
                throw new FactsPdfException("FPDF1201",
                    "display:table on ::before or ::after is supported only as the blank box of a clearfix (content \"\" or spaces) in a report panel outside tables, lists and flex or grid containers.", offset);
            // An absolutely positioned box is a block box whatever its display.
            var outOfFlow = sheets.PseudoOutOfFlow && !clearfix && display is not "flex";
            var block = box.HasItems || display is "block" or "flex" || clearfix || outOfFlow;
            if (outOfFlow) display = "block";
            if (display is not (null or "block" or "flex" or "inline" or "inline-block" or "table"))
                throw new FactsPdfException("FPDF1201",
                    "::before and ::after support only display inline, inline-block, block, flex or none, and table for a clearfix.", offset);
            var atomic = !block && display == "inline-block";
            if (atomic && style.RightToLeft)
                throw new FactsPdfException("FPDF1201", "An inline-block ::before or ::after box in right-to-left content is not supported.", offset);
            if (!(Container(name) || ParagraphTag(name) || InlineTag(name) || name is "td" or "th")
                || name is "html" or "q" || ListTag(name))
                throw new FactsPdfException("FPDF1201",
                    "::before and ::after content is supported only on report blocks, list items, paragraphs, inline text and table cells.", offset);
            if (block && display == "block" && content == "\"" && InlineTag(name) && table is null)
            {
                var (_, empty) = sheets.Compute(ElementDefaults(style, sharedDefaults), false, style, root, rootFontSize, box, path,
                    paragraph: false, block: true, offset, default, pseudo: pseudo, pseudoName: "div");
                if (empty.MarginTop.Value != 0 || empty.MarginBottom.Value != 0 || empty.PaddingTop.Value != 0 || empty.PaddingBottom.Value != 0
                    || empty.Height is not null || empty.MinHeight is not null || empty.HasPaint || empty.Float != BoxFloat.None || empty.Clear != BoxClear.None
                    || empty.HasItems || empty.RelativePosition || empty.AbsolutePosition
                    || box.HasPaint || box.PaddingLeft.Value != 0 || box.PaddingRight.Value != 0 || box.MarginLeft.Value != 0 || box.MarginRight.Value != 0
                    || style.FirstLineIndent is { Value: not 0 } or { Fixed: not 0 })
                    throw new FactsPdfException("FPDF1201",
                        "An empty block ::before or ::after box in an inline element is supported without margins, padding, borders, background, height, float or position, in an element without padding, margins, borders or background, and without text-indent.", offset);
                return LineSplit;
            }
            if (block && (!Container(name) || table is not null))
                throw new FactsPdfException("FPDF1201",
                    "A block ::before or ::after box is supported only in report panels, list items and body outside tables.", offset);
            var defaults = ElementDefaults(style, sharedDefaults);
            // Text decorations do not propagate into an atomic inline box (CSS Text Decoration 3).
            if (atomic && defaults.Decoration != TextDecoration.None)
                defaults = defaults with { Decoration = TextDecoration.None, DecorationColor = null, DecorationThickness = null,
                    DecorationPattern = TextDecorationPattern.Solid };
            var (generatedStyle, generatedBox) = sheets.Compute(defaults, false, style, root, rootFontSize, box, path,
                paragraph: false, block: block || atomic, offset, default, pseudo: pseudo, pseudoName: block || atomic ? "div" : "span",
                inlineLevel: atomic || block && display == "inline-block");
            if (!(generatedStyle.FontSize is >= 0 and <= InlineCss.MaxFontSize))
                throw new FactsPdfException("FPDF1202", "Computed font size is outside the supported range.", offset);
            if (generatedStyle.RightToLeft != style.RightToLeft || generatedStyle.RightToLeft && generatedBox.HasItems)
                throw new FactsPdfException("FPDF1201", "A flex ::before or ::after box in right-to-left content, or a ::before or ::after box with a direction of its own, is not supported.", offset);
            if (generatedBox.Effects.CreatesStackingContext && !generatedBox.AbsolutePosition)
                throw new FactsPdfException("FPDF1201", "opacity and transforms on a ::before or ::after box are supported only on an absolutely positioned one.", offset);
            if (block && generatedBox.RelativePosition)
                throw new FactsPdfException("FPDF1201", "position:relative on a ::before or ::after box is not supported.", offset);
            if (generatedBox.AbsolutePosition && (!outOfFlow || box.HasItems))
                throw new FactsPdfException("FPDF1202",
                    "position:absolute or fixed on ::before or ::after is supported on a box that is not a flex container and not in one, with the position written without var().", offset);
            if (clearfix)
            {
                if (generatedBox.MarginTop.Value != 0 || generatedBox.MarginBottom.Value != 0
                    || generatedBox.PaddingTop.Value != 0 || generatedBox.PaddingBottom.Value != 0
                    || generatedBox.Height is not null || generatedBox.MinHeight is not null || generatedBox.HasPaint
                    || generatedBox.Float != BoxFloat.None || generatedBox.HasItems)
                    throw new FactsPdfException("FPDF1201",
                        "The display:table box of a clearfix supports no margins, padding, borders, background, height or float.", offset);
                return new PendingPseudo(true, "\"", generatedStyle, generatedBox with { Floats = FloatRole.Barrier }, offset, path[^1].Attributes, style);
            }
            return new PendingPseudo(block, content, generatedStyle, generatedBox, offset, path[^1].Attributes, style, atomic) { After = pseudo == CssPseudoElement.After };
        }
        // The ::marker of the open element (the last entry of path): its text style, the item's with the
        // marker's own color, font and spacing, and its content, or null when no ::marker rule changes either.
        MarkerOverride? MarkerOf(TextStyle style, BoxStyle box, int? listValue, int offset)
        {
            var (_, content) = sheets.PseudoKeys(path, CssPseudoElement.Marker);
            var (computed, _) = sheets.Compute(ElementDefaults(style, sharedDefaults), false, style, root, rootFontSize, box, path,
                paragraph: false, block: false, offset, default, pseudo: CssPseudoElement.Marker, pseudoName: "span");
            if (!(computed.FontSize is >= 0 and <= InlineCss.MaxFontSize))
                throw new FactsPdfException("FPDF1202", "Computed font size is outside the supported range.", offset);
            string? text = null;
            if (content is not null && content[0] == '"') text = content[1..];
            else if (content == "none") text = "";
            else if (content is not null && CounterContent.IsEncoded(content))
            {
                // counter(list-item) beside a value attribute would need Chrome's value semantics for the counter.
                if (listValue.HasValue && CounterContent.HasCounters(content))
                    throw new FactsPdfException("FPDF1201", "::marker content with counters on a list item with a value attribute is not supported.", offset);
                counterScopes!.SetTop(stack.Count - 1);
                text = CounterContent.Evaluate(content, counterScopes, offset, path[^1].Attributes,
                    CounterContent.HasQuotes(content) ? Quotes(box, computed, offset) : null);
            }
            var restyled = computed.Color != style.Color || computed.FontSize != style.FontSize || computed.Weight != style.Weight
                || computed.Slant != style.Slant || computed.Stretch != style.Stretch || !ReferenceEquals(computed.Families, style.Families)
                || computed.FontSynthesis != style.FontSynthesis || computed.LetterSpacing != style.LetterSpacing
                || computed.WordSpacing != style.WordSpacing;
            if (text is null && !restyled) return null;
            var markerStyle = !restyled ? style : style with
            {
                Color = computed.Color, FontSize = computed.FontSize, Weight = computed.Weight, Slant = computed.Slant,
                Stretch = computed.Stretch, Families = computed.Families, FontSynthesis = computed.FontSynthesis,
                LetterSpacing = computed.LetterSpacing, WordSpacing = computed.WordSpacing
            };
            return new MarkerOverride(markerStyle, text);
        }
        // The computed style of a style-only pseudo-element (::first-letter, ::first-line, ::details-content).
        PseudoText? PseudoFor(CssPseudoElement pseudo, bool block, TextStyle parentStyle, BoxStyle parentBox, int offset)
        {
            var defaults = ElementDefaults(parentStyle, sharedDefaults);
            var (computed, computedBox) = sheets.Compute(defaults, false, parentStyle, root, rootFontSize, parentBox, path,
                paragraph: false, block: block, offset, default, pseudo: pseudo, pseudoName: block ? "div" : "span");
            var unsupportedBox = computedBox with { BackgroundColor = null, BackgroundUsesCurrentColor = false };
            if (unsupportedBox != BoxStyle.Initial)
                throw new FactsPdfException("FPDF1201",
                    $"Only colour, font properties and background-color are supported on ::{pseudo switch { CssPseudoElement.FirstLetter => "first-letter", CssPseudoElement.FirstLine => "first-line", _ => "details-content" }}.",
                    offset);
            var changed = computed.Color != parentStyle.Color || computed.TextFillColor != parentStyle.TextFillColor
                || computed.FontSize != parentStyle.FontSize || computed.Weight != parentStyle.Weight || computed.Slant != parentStyle.Slant
                || computed.Stretch != parentStyle.Stretch || !ReferenceEquals(computed.Families, parentStyle.Families)
                || computed.LetterSpacing != parentStyle.LetterSpacing || computed.WordSpacing != parentStyle.WordSpacing
                || computed.Transform != parentStyle.Transform || computed.TextShadows is not null
                || computedBox.BackgroundColor is not null;
            return changed ? new PseudoText(computed, computedBox.BackgroundColor) : null;
        }
        static TextStyle WithPseudo(TextStyle parent, PseudoText pseudo)
        {
            var text = pseudo.Text;
            var styled = parent with
            {
                Color = text.Color, TextFillColor = text.TextFillColor, FontSize = text.FontSize,
                Weight = text.Weight, Slant = text.Slant, Stretch = text.Stretch, Families = text.Families,
                FontSynthesis = text.FontSynthesis, LetterSpacing = text.LetterSpacing, WordSpacing = text.WordSpacing,
                Transform = text.Transform, TextShadows = text.TextShadows
            };
            return pseudo.Background is { } background ? styled with { TextBackground = background } : styled;
        }
        var readOffset = 0;
        // Places a pseudo-element box: applies its own counter properties, evaluates its content against
        // the counters in scope (the stack's innermost frame is its originating element) and builds the
        // inline text or block box. Done once; ::after is realised when its element closes.
        object? Realize(object? pending)
        {
            if (pending is GeneratedBreak) return pending;
            if (pending is not PendingPseudo pseudo) return null;
            if (pseudo.Done) return pseudo.Result;
            pseudo.Done = true;
            string text;
            if (CounterContent.IsEncoded(pseudo.Content))
            {
                // A subtree that display:none removes has no boxes, so counters there change nothing.
                if (InHiddenSubtree() || pseudo.Box.DisplayNone) text = "";
                else
                {
                    counterScopes!.SetTop(stack.Count - 1);
                    counterScopes.Apply(pseudo.Box.Counters);
                    text = CounterContent.Evaluate(pseudo.Content, counterScopes, pseudo.Offset, pseudo.Attributes,
                        CounterContent.HasQuotes(pseudo.Content) ? Quotes(pseudo.Box, pseudo.Style, pseudo.Offset) : null);
                    // A counter the pseudo-element nested under an outer one is out of scope after it.
                    counterScopes.Close(stack.Count - 1);
                }
            }
            else
            {
                if (counterScopes is not null && !InHiddenSubtree() && !pseudo.Box.DisplayNone)
                {
                    counterScopes.SetTop(stack.Count - 1);
                    counterScopes.Apply(pseudo.Box.Counters);
                    counterScopes.Close(stack.Count - 1);
                }
                text = pseudo.Content[1..];
            }
            if (!pseudo.Block && !pseudo.Atomic)
                return pseudo.Result = new GeneratedText(text, pseudo.Style, InlineBox.Needed(pseudo.Box, pseudo.Style, pseudo.Parent)
                    ? new InlineBox(pseudo.Box, pseudo.Style, pseudo.Parent, pseudo.Offset) : null);
            var node = new BlockNode("div", pseudo.Style, pseudo.Box, pseudo.Offset);
            if (text.Length > 0)
            {
                var paragraph = new Paragraph(pseudo.Style, pseudo.Offset) { IsAnonymous = true };
                paragraph.Runs.Add(new(text, pseudo.Style, false, pseudo.Offset));
                node.Add(paragraph);
            }
            if (pseudo.Box.AbsolutePosition)
            {
                // Its place in the paint order: right after its element's start for ::before, after everything in
                // the element for ::after. Neither is the offset of another element.
                if (suppressed == 0 && !InHiddenSubtree())
                    PlaceOutOfFlow("div", node with { BoxStyle = pseudo.Box with { Float = BoxFloat.None } }, pseudo.Style, pseudo.Box,
                        pseudo.After ? Math.Max(pseudo.Offset + 2, readOffset - 1) : pseudo.Offset + 1);
                return pseudo.Result = null;
            }
            return pseudo.Result = pseudo.Atomic ? new GeneratedAtom(node) : node;
        }
        // The quote context set to the quotes and font of the box that inserts the next mark. quotes:auto
        // picks the marks of the element's language (lang); FactsPDF has the English ones only, so auto in
        // any other known language fails.
        QuoteMarks Quotes(BoxStyle box, TextStyle style, int offset)
        {
            if (box.Quotes is null && ElementLanguage(path) is { Length: > 0 } language && !IsEnglish(language))
                throw new FactsPdfException("FPDF1103",
                    $"A quotation mark in language '{language}' would print that language's marks; only English (or no lang) is supported with quotes:auto.", offset);
            return (quoteMarks ??= new QuoteMarks()).For(box.Quotes, FontRoles.UsesBuiltInFont(options, style));
        }
        bool InHiddenSubtree()
        {
            for (var i = stack.Count - 1; i > 0; i--)
                if (stack[i].BoxStyle.DisplayNone) return true;
            return false;
        }
        // A closed details shows only its first summary. What is hidden stays in the flow, which drops it.
        bool InClosedDetails(bool firstSummary)
        {
            for (var i = 0; i < detailsStates.Count; i++)
            {
                var state = detailsStates[i];
                if (!state.Open && (state.SummaryDepth < 0 || stack.Count < state.SummaryDepth)
                    && !(firstSummary && i == detailsStates.Count - 1)) return true;
            }
            return false;
        }
        // Applies an element's own counter properties and the user-agent list counters (ol and ul reset
        // list-item, li increments it) in document order. An element with display:none, or inside one,
        // has no box and counts nothing.
        void ApplyCounters(string name, BoxStyle box, int? listStart, int? listValue, bool listReversed, int offset)
        {
            if (counterScopes is null) return;
            counterScopes.SetTop(stack.Count - 1);
            if (box.DisplayNone || InHiddenSubtree()) return;
            // A list item's counter-increment and counter-set of list-item step and set its number, as in
            // Chrome; any other element changing list-item, and counter-reset of it, is not supported.
            var itemIncrement = false;
            foreach (var author in new[] { box.Counters.Reset, box.Counters.Increment, box.Counters.Set })
                if (author is not null && Array.Exists(author, op => op.Name == "list-item"))
                {
                    if (name != "li" || ReferenceEquals(author, box.Counters.Reset))
                        throw new FactsPdfException("FPDF1201",
                            "Changing the list-item counter is supported only with counter-increment or counter-set on a list item.", offset);
                    if (ReferenceEquals(author, box.Counters.Increment)) itemIncrement = true;
                }
            if (name is "ol") counterScopes.Reset("list-item", (listStart ?? 1) - 1, listReversed);
            else if (name is "ul" or "menu") counterScopes.Reset("list-item", 0);
            // Chrome numbers counter(list-item) by the ol start and one per li (or the li's own increment of
            // list-item, which replaces the user-agent one); the li value attribute changes the marker only.
            if (name == "li" && !itemIncrement) counterScopes.Increment("list-item", 1);
            counterScopes.Apply(box.Counters);
            // An element that opens no frame has no descendants for a nested counter to serve.
            if (name is "br" or "img" or "svg" or "hr" or "col") counterScopes.Close(stack.Count - 1);
        }
        // An inline-table placed as a block table joins the line that inline content after it starts: it leaves
        // the block flow and becomes the first atomic box of that line, as in Chrome.
        Paragraph CreateAnonymousParagraph(int fallbackOffset = -1)
        {
            var paragraph = NewAnonymousParagraph(fallbackOffset);
            if (lineTable is { } pending && ReferenceEquals(lineTableHost, children) && children.Count > 0 && ReferenceEquals(children[^1], pending))
            {
                children.RemoveAt(children.Count - 1);
                paragraph.Runs.Add(new InlineBlockRun(InlineTableBox(pending with { BoxStyle = InLineTableStyle(pending.BoxStyle, pending.SourceOffset) }, pending.BoxStyle, lineTableStyle!), lineTableStyle!));
                if (lineTableSpace) paragraph.Runs.Add(new(" ", lineTableStyle!, false, pending.SourceOffset));
            }
            lineTable = null;
            return paragraph;
        }
        Paragraph NewAnonymousParagraph(int fallbackOffset)
        {
            if (FlatCell() && table!.Cell is { } cell)
                return new Paragraph(cell.Style, cell.SourceOffset);
            for (var i = stack.Count - 1; i >= 0; i--)
                if (stack[i].Box is not null || stack[i].FlexItem || stack[i].Name is "body" or "#root")
                    return new Paragraph(stack[i].Style, stack[i].SourceOffset < 0 && fallbackOffset >= 0 ? fallbackOffset : stack[i].SourceOffset);
            var top = stack[^1];
            return new Paragraph(top.Style, top.SourceOffset < 0 && fallbackOffset >= 0 ? fallbackOffset : top.SourceOffset);
        }
        void Add(string text, TextStyle style, bool lineBreak = false)
        {
            if (suppressed > 0) return;
            if (lineBreak)
            {
                for (var si = stack.Count - 1; si >= 0; si--)
                    if (stack[si].FirstLine is { } endedLine) { endedLine.Consumed = true; break; }
            }
            else
            {
                for (var si = stack.Count - 1; si >= 0; si--)
                    if (stack[si].FirstLine is { Consumed: false } lineStyle)
                    { style = WithPseudo(style, lineStyle); break; }
                for (var si = stack.Count - 1; si >= 0; si--)
                    if (stack[si].FirstLetter is { Consumed: false } letterStyle)
                    {
                        var first = 0;
                        while (first < text.Length && char.IsWhiteSpace(text[first])) first++;
                        if (first < text.Length)
                        {
                            var length = char.IsHighSurrogate(text[first]) && first + 1 < text.Length ? 2 : 1;
                            letterStyle.Consumed = true;
                            if (first > 0) Add(text[..first], style);
                            Add(text.Substring(first, length), WithPseudo(style, letterStyle));
                            if (first + length < text.Length) Add(text[(first + length)..], style);
                            return;
                        }
                        break;
                    }
            }
            if (trimLeading)
            {
                if (lineBreak) trimLeading = false;
                else if (!style.PreserveSpaces)
                {
                    text = text.TrimStart(HtmlWhitespace);
                    if (text.Length == 0) return;
                    trimLeading = false;
                }
            }
            // Inherited pre/pre-wrap spaces (and pre-line authored breaks) are
            // meaningful even before the first inline run of an anonymous
            // report paragraph. Retain them for the same PDF measurement and
            // tab/control validation used by explicitly styled paragraphs.
            if (current is null && !lineBreak && HtmlTokens.AllSpace(text) &&
                !style.PreserveSpaces && !style.PreserveLineBreaks)
            {
                if (lineTable is not null && text.Length > 0) lineTableSpace = true;
                return;
            }
            ResumeInlines();
            if (current is null)
            {
                current = CreateAnonymousParagraph();
                anonymous = true;
            }
            // Keep is a block hint, never part of glyph-run coalescing.
            current.Runs.Add(new(text, style.KeepWithNext ? style with { KeepWithNext = false } : style, lineBreak, stack[^1].SourceOffset));
        }
        // A select's options (tokens[index] is its start tag; index ends on its end tag): only option elements holding text,
        // each with the label it shows. Author styling that changes an option's text width fails, since Chrome
        // sizes the closed select by the widest option measured in its own style.
        List<FormControls.SelectOption> ReadSelectOptions(ref int index)
        {
            var list = new List<FormControls.SelectOption>();
            System.Text.StringBuilder? text = null;
            HtmlAttributes? optionAttributes = null;
            // An option ends at its end tag, or (as the HTML parser closes it) at the next option start tag
            // or the select's end tag.
            void EndOption()
            {
                var shown = optionAttributes!.GetValueOrDefault("label") is { Length: > 0 } given ? given : text!.ToString();
                list.Add(new(string.Join(' ', shown.Split(HtmlWhitespace, StringSplitOptions.RemoveEmptyEntries)),
                    optionAttributes.ContainsKey("selected"), optionAttributes.ContainsKey("disabled")));
                text = null;
            }
            for (var i = index + 1; i < tokens.Count; i++)
            {
                var inner = tokens[i];
                if (text is not null && (inner.Kind == HtmlTokenKind.Start && inner.Value == "option"
                    || inner.Kind == HtmlTokenKind.End && inner.Value == "select"))
                    EndOption();
                if (inner.Kind == HtmlTokenKind.Text)
                {
                    var decoded = HtmlTokens.Decode(inner.Value);
                    // The HTML parser ignores character tokens that are not inside an option.
                    if (text is not null) text.Append(decoded);
                }
                else if (inner.Kind == HtmlTokenKind.Start && inner.Value == "option" && text is null && !inner.SelfClosing)
                {
                    if (++elements > options.MaxElements) throw new FactsPdfException("FPDF1002", "Element limit exceeded.", inner.Offset);
                    optionAttributes = inner.Attributes!;
                    foreach (var (attribute, _) in optionAttributes)
                        if (!(attribute is "selected" or "disabled" or "label" or "value" or "style" || HtmlGlobalAttributes.NoEffect(attribute)))
                            throw new FactsPdfException("FPDF1103", $"The option attribute '{attribute}' is not supported in a select.", inner.Offset);
                    path.Add(CssElement.From(inner, i));
                    var styled = sheets.OptionTextOffset(path, (inner as StyledHtmlToken)?.InlineDeclarations ?? default);
                    path.RemoveAt(path.Count - 1);
                    if (styled >= 0)
                        throw new FactsPdfException("FPDF1201",
                            "Fonts, letter or word spacing and text-transform on an option change how wide Chrome makes the select, which is not supported; style the select instead.", styled);
                    text = new();
                }
                else if (inner.Kind == HtmlTokenKind.End && inner.Value == "option")
                {
                    // The tree builder nests an option started inside an open one and writes both end tags at
                    // the select's end; the inner start tag already ended the outer option here.
                    if (text is not null) EndOption();
                }
                else if (inner.Kind == HtmlTokenKind.End && inner.Value == "select" && text is null)
                {
                    index = i;
                    return list;
                }
                else if (inner.Kind == HtmlTokenKind.Start && inner.Value == "optgroup")
                    throw new FactsPdfException("FPDF1103", "optgroup in a select is not supported yet: Chrome's closed select with option groups is not measured.", inner.Offset);
                else if (inner.Kind == HtmlTokenKind.Start && inner.Value == "hr")
                    throw new FactsPdfException("FPDF1103", "hr in a select (a separator in its drop-down list) is not supported yet.", inner.Offset);
                else if (inner.Kind is HtmlTokenKind.Start or HtmlTokenKind.End
                    && inner.Value is not ("option" or "select" or "optgroup" or "hr"))
                {
                    // Chrome's "in select" insertion mode ignores unknown start and end tags, and the
                    // text inside them becomes a direct text token that is ignored too.
                    continue;
                }
                else
                    throw new FactsPdfException("FPDF1101", "A select holds only option elements with text; other content is not supported.", inner.Offset);
            }
            throw new FactsPdfException("FPDF1101", "Unclosed element 'select'.", tokens[index].Offset);
        }

        // An img or svg with display:inline is an atomic inline in the current paragraph, aligned
        // to (and linked by) its parent inline; display:block makes it a block box, which cannot
        // sit inside a paragraph, inline element or list here.
        void AddReplaced(ImageNode node, string name, int offset)
        {
            // display:none (or a hidden ancestor without a box) removes the replaced box; its resource and
            // CSS were validated already.
            if (suppressed > 0 || node.BoxStyle.DisplayNone) return;
            // The picture takes the opacity as its constant alpha. Paint under it, or shapes on one another, would need a group.
            if (node.BoxStyle.Effects.Opacity < 1 && (node.Vector is not null || node.BoxStyle.HasPaint))
                throw new FactsPdfException("FPDF1201",
                    "opacity is supported on a JPEG or PNG image without a background, border, outline or shadow of its own; put it on a div around the image.", offset);
            // A flex or grid item is blockified (CSS Display 3), so a replaced child of a flex or
            // grid container is a block box whatever its display.
            if (node.BoxStyle.DisplayBlock
                || (table is null || cellBlocks > 0) && stack[^1].Box is { BoxStyle.IsFlexContainer: true } or { BoxStyle.IsGridContainer: true })
            {
                if (AnyFrame(stack, f => ListTag(f.Name) || f.Name == "li"))
                    throw new FactsPdfException("FPDF1101", name == "svg"
                        ? "An svg with display:block must be a standalone block outside lists."
                        : "An img with display:block must be a standalone block outside lists.", offset);
                // Inside inline elements the block splits them (CSS 2.1 section 9.2.1.1).
                SplitInlines(offset);
                Flush();
                if (FlatCell() && table!.Cell is { } cell)
                {
                    var box = node.BoxStyle;
                    if (box.MarginTop.Value != 0 || box.MarginRight.Value != 0 || box.MarginBottom.Value != 0 || box.MarginLeft.Value != 0
                        || box.MarginLeftAuto || box.MarginRightAuto)
                        throw new FactsPdfException("FPDF1201", $"Margins on a block {name} directly in a table cell are not supported; wrap it in a div.", offset);
                    cell.Contents.Add(new TableCellImage(node));
                }
                else children.Add(node);
                return;
            }
            // Margins, padding, borders and a background are part of the inline box (TextLines.AppendLine).
            // A form control's own margins are part of its drawing.
            var inlineBox = node.BoxStyle;
            if (name is not ("img" or "svg") && (inlineBox.MarginTop.Value != 0 || inlineBox.MarginRight.Value != 0 || inlineBox.MarginBottom.Value != 0
                || inlineBox.MarginLeft.Value != 0 || inlineBox.MarginLeftAuto || inlineBox.MarginRightAuto
                || inlineBox.HasRoundedCorners))
                throw new FactsPdfException("FPDF1201",
                    $"Margins, rounded corners and outlines on an inline {name} are not supported; use display:block.", offset);
            var parentStyle = stack[^1].Style;
            trimLeading = false;
            ResumeInlines();
            if (current is null)
            {
                current = CreateAnonymousParagraph(offset);
                anonymous = true;
            }
            current.Runs.Add(new InlineImageRun(node, parentStyle.KeepWithNext ? parentStyle with { KeepWithNext = false } : parentStyle));
        }

        // A form control with author styling: a block box as a flex or grid item or with display:block, and an
        // atomic inline box in the open paragraph otherwise.
        void AddControl(BlockNode node, bool block, int offset)
        {
            if (!block)
            {
                AddInlineBlock(node, offset);
                return;
            }
            SplitInlines(offset);
            Flush();
            if (FlatCell() && table!.Cell is { } cell) cell.Contents.Add(new TableCellBlock(node));
            else children.Add(node);
        }

        // The box of a canvas, video or iframe: an svg-like vector box with nothing to draw, sized as a
        // browser sizes it without a resource. A canvas is as large as its width and height (300 by
        // 150 CSS px by default) and keeps that ratio when CSS gives only one dimension; a video
        // and an iframe take the width and height attributes as CSS hints, each defaulting to
        // 300px or 150px independently.
        ImageNode ReplacedBox(string tag, TextStyle style, BoxStyle box, string? widthAttribute, string? heightAttribute, int offset, string? srcdoc = null)
        {
            svg ??= new SvgDocument(options.MaxDisplayCommands, cancellation);
            if (tag == "canvas")
            {
                var canvasWidth = CanvasLength(widthAttribute, 300, offset);
                var canvasHeight = CanvasLength(heightAttribute, 150, offset);
                var canvas = svg.Add(new SvgGraphic { ViewBox = (0, 0, canvasWidth, canvasHeight), Shapes = [] });
                if (box.Width is null && box.Height is null) box = box with { Width = new CssLength(canvasWidth * 0.75) };
                return new ImageNode(null, style, box, offset, null, canvas);
            }
            var width = box.Width ?? new CssLength(225);
            var height = box.Height ?? new CssLength(112.5);
            var empty = svg.Add(new SvgGraphic { ViewBox = (0, 0, 1, 1), Shapes = [] });
            ControlText[]? texts = null;
            if (tag == "iframe" && !string.IsNullOrEmpty(srcdoc))
            {
                if (srcdoc.AsSpan().IndexOf('<') >= 0)
                    throw new FactsPdfException("FPDF1103", "iframe srcdoc with markup is not supported yet; plain text only.", offset);
                var text = string.Join(' ', srcdoc.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                if (text.Length > 0)
                {
                    // A srcdoc document has its own defaults: black text, the default font and size, no outer CSS.
                    var innerStyle = new TextStyle(options.FontSize, TextStyle.NormalLineHeight, new Rgb(0, 0, 0), TextAlignment.Left);
                    double baseline;
                    try { baseline = FormControls.ControlFont(innerStyle, options, offset).Baseline; }
                    catch (FactsPdfException error) when (error.Code == "FPDF1301")
                    {
                        // No supplied font chain: TextLines uses the built-in standard font; use its normal baseline.
                        baseline = 13;
                    }
                    var glyphs = TextLines.ShapeText(text, innerStyle, offset, options, controlGlyphs ??= new());
                    var textWidth = 0d;
                    foreach (var glyph in glyphs) textWidth += glyph.Width;
                    // The inner document's body margin is 8px, then the first baseline in its font.
                    texts = [new ControlText(glyphs, textWidth, 6, (8 + baseline) * 0.75)];
                }
            }
            return new ImageNode(null, style, box with { Width = width, Height = height }, offset, null, empty, texts);
        }

        // The triangle of a summary's list-style:disclosure-closed or -open marker, measured against
        // Chrome: a box 1.059em wide that stands on the baseline, holding a triangle centred 0.34em
        // above it (right-pointing 0.57em by 0.656em when closed, down-pointing 0.667em by 0.5625em
        // when open) that starts at the box's left edge, in the summary's text colour.
        ImageNode DisclosureMarker(TextStyle style, bool open, int offset)
        {
            svg ??= new SvgDocument(options.MaxDisplayCommands, cancellation);
            var size = style.FontSize;
            double advance = 1.059 * size, boxHeight = 0.67 * size, centre = boxHeight - 0.34 * size;
            SvgSegment[] path;
            if (open)
            {
                double width = 0.667 * size, half = 0.5625 * size / 2;
                path = [SvgSegment.Move(0, centre - half), SvgSegment.Line(width, centre - half),
                    SvgSegment.Line(width / 2, centre + half), SvgSegment.Close];
            }
            else
            {
                double width = 0.57 * size, half = 0.656 * size / 2;
                path = [SvgSegment.Move(0, centre - half), SvgSegment.Line(width, centre),
                    SvgSegment.Line(0, centre + half), SvgSegment.Close];
            }
            var shape = new SvgShape { Path = path, Transform = SvgMatrix.Identity, Fill = style.Color, SourceOffset = offset };
            var graphic = svg.Add(new SvgGraphic { ViewBox = (0, 0, advance, boxHeight), Shapes = [shape] });
            var box = BoxStyle.Initial with { Width = new CssLength(advance), Height = new CssLength(boxHeight) };
            return new ImageNode(null, style, box, offset, null, graphic);
        }

        // An inline-block, inline-flex or inline-grid box: an atomic inline in the current paragraph, aligned
        // to (and linked by) its parent inline, whose own content is read into its block node.
        void AddInlineBlock(BlockNode node, int offset)
        {
            var parentStyle = stack[^1].Style;
            trimLeading = false;
            ResumeInlines();
            if (current is null)
            {
                current = CreateAnonymousParagraph(offset);
                anonymous = true;
            }
            current.Runs.Add(new InlineBlockRun(node, parentStyle.KeepWithNext ? parentStyle with { KeepWithNext = false } : parentStyle));
        }

        // The start or end of an inline element's box (see InlineBox) in the open paragraph. An element
        // that holds nothing and has no horizontal edge takes no part in layout, so its start is dropped
        // again (and the paragraph it opened with it).
        void AddInlineBoxEdge(InlineBox box, bool start)
        {
            if (suppressed > 0) return;
            if (start)
            {
                ResumeInlines();
                if (current is null)
                {
                    current = CreateAnonymousParagraph();
                    anonymous = true;
                    box.OpenedParagraph = true;
                }
                current.Runs.Add(new InlineBoxRun(box, true, box.Style));
                return;
            }
            if (box.Interrupted)
            {
                if (InlineBox.HasOutline(box.Box))
                    throw new FactsPdfException("FPDF1201", "An outline on an inline element that holds a block is not supported.", box.SourceOffset);
                // The element ends right after a block that split it: only an end edge that takes room
                // makes a line box (Chrome 158, CSS 2.1 section 9.4.2); it carries the box on to show it.
                if (!box.HasEndEdge)
                {
                    box.Interrupted = false;
                    interrupted--;
                    return;
                }
                ResumeInlines();
            }
            if (current is null) return;
            var runs = current.Runs.Count;
            if (runs > 0 && !box.HasHorizontalEdge && current.Runs[runs - 1] is InlineBoxRun { IsStart: true } last
                && ReferenceEquals(last.Box, box))
            {
                if (InlineBox.HasOutline(box.Box))
                    throw new FactsPdfException("FPDF1201", "An outline on an empty inline element is not supported.", box.SourceOffset);
                current.Runs.RemoveLast();
                if (box.OpenedParagraph && runs == 1) { current = null; anonymous = false; currentPadding = null; }
                return;
            }
            current.Runs.Add(new InlineBoxRun(box, false, box.Style));
        }
        void FosterBeforeTable(string elementName, int offset)
        {
            if (table is not { FosterHost: { } fosterHost, FosterStyle: { } fosterStyle })
                throw new FactsPdfException("FPDF1102", $"Element '{elementName}' is not supported in this development slice.", offset);
            var fosterBlock = new BlockNode("div", fosterStyle, BoxStyle.Initial, offset);
            fosterHost.Insert(Math.Min(fosterHost.Count, table.FosterIndex + table.FosterCount), fosterBlock);
            table.FosterCount++;
            table.MarkFoster();
            var paragraph = new Paragraph(fosterStyle) { IsAnonymous = true };
            fosterBlock.Add(paragraph);
            fosterTag = elementName;
            fosterDepth = 1;
            fosterParagraph = paragraph;
            fosterTextStyle = fosterStyle;
        }

        for (var t = 0; t < tokens.Count; t++)
        {
            var token = tokens[t];
            readOffset = token.Offset;
            cancellation.ThrowIfCancellationRequested();
            if (token.Kind == HtmlTokenKind.Start) sheets.InHiddenSubtree = !options.Strict && (suppressed > 0 || InHiddenSubtree());
            if (fosterTag is not null)
            {
                if (token.Kind == HtmlTokenKind.Text)
                {
                    var fosterText = HtmlTokens.Decode(token.Value);
                    if (fosterText.Length > 0 && fosterParagraph is { } fused && fosterTextStyle is { } fusedStyle)
                        fused.Runs.Add(new(fosterText, fusedStyle, false, token.Offset));
                    continue;
                }
                if (token.Kind == HtmlTokenKind.Start && token.Value == fosterTag) { fosterDepth++; continue; }
                if (token.Kind == HtmlTokenKind.End && token.Value == fosterTag)
                {
                    if (--fosterDepth == 0)
                    {
                        fosterTag = null;
                        fosterParagraph = null;
                        fosterTextStyle = null;
                    }
                    continue;
                }
                throw new FactsPdfException("FPDF1102", "Only text inside a foster-parented unknown element in a table is supported.", token.Offset);
            }
            if (token.Kind == HtmlTokenKind.StyleText) continue;
            if (token.Kind == HtmlTokenKind.Text)
            {
                if (stack[^1].Name == "title") continue;
                if (stack[^1].Name == "head")
                {
                    if (!HtmlTokens.AllSpace(token.Value))
                        throw new FactsPdfException("FPDF1101", "Non-metadata text inside head is not supported.", token.Offset);
                    continue;
                }
                var raw = token.Value;
                // A newline right after the start tag of pre is not part of its text (the HTML parser drops it).
                if (stack[^1].Name == "pre" && t > 0 && tokens[t - 1] is { Kind: HtmlTokenKind.Start, Value: "pre" } && raw.Length > 0)
                    raw = raw.StartsWith("\r\n", StringComparison.Ordinal) ? raw[2..] : raw[0] is '\n' or '\r' ? raw[1..] : raw;
                var decoded = HtmlTokens.Decode(raw);
                if (table is not null && table.Cell is null)
                {
                    if (!HtmlTokens.AllSpace(decoded))
                        throw new FactsPdfException("FPDF1101", "Structural list/table elements cannot contain direct text.", token.Offset);
                    continue;
                }
                // Chrome makes no box for white space written directly in a display:table or table-row box, so
                // it does not separate the inline elements around it, whatever white-space says.
                if (stack[^1].BoxStyle.Flex.TablePart is TablePart.Table or TablePart.Row && raw.Length > 0 && HtmlTokens.AllSpace(raw)) continue;
                Add(decoded, stack[^1].Style);
                continue;
            }
            var name = token.Value;
            // The element's own name, which selectors and its end tag use; a custom element that CSS
            // makes a block is read as a div (below), and its frame remembers the name it was written with.
            var source = name;
            if (token.Kind == HtmlTokenKind.End && stack.Count > 1 && stack[^1].Source == name) name = stack[^1].Name;
            // Legacy <font> is an inline text element like span (its color/face/size attributes are
            // presentational hints; inline style, the common SEC/Workiva form, is read like any span).
            else if (name == "font") name = "span";
            var implied = token is ImpliedHtmlToken;
            if (implied && token.Kind == HtmlTokenKind.Start) { impliedOpen++; impliedHead |= name == "head"; }
            else if (token.Kind == HtmlTokenKind.End && name == "head" && impliedHead) { impliedOpen--; impliedHead = false; }
            else if (implied && token.Kind == HtmlTokenKind.End && source is "tbody" or "tr" or "colgroup") impliedOpen--;
            // An inline element (a custom element too) whose author display is block, flex or grid is read as a
            // div, which remembers the name it was written with. One whose display is inline-block,
            // inline-flex or inline-grid, like a report panel with such a display, is an atomic inline box
            // (atomic): a block box read into its own node and placed in the paragraph around it. As the child
            // of a flex or grid container such an element is a blockified item (blockified) instead. The
            // display is read ahead, from the rules and the style attribute; Compute checks that the cascade
            // agrees (var(), all and cascade layers can change it).
            var atomic = false;
            var displayRead = false;
            // An absolutely positioned box, read into a node of its own that its containing block places (AbsoluteBox).
            var outOfFlow = false;
            // The element as selectors see it, when the display was read ahead: built once for both reads.
            CssElement? preRead = null;
            var blockified = false;
            // A report panel, dt or dd whose author display is inline, read as a span.
            var inlined = false;
            // A table whose author display is block, flex or grid (a responsive table on narrow paper) is read as a
            // div, and so are its groups, rows and cells. A part that keeps a table display would stand in
            // anonymous table boxes, which are not made here.
            var blockTable = false;
            if (token.Kind == HtmlTokenKind.Start && TableMarkup.IsTag(name) && (name == "table"
                ? sheets.HasBlockTableRules || CssStylesheets.CouldShowElement((token as StyledHtmlToken)?.InlineDeclarations ?? default)
                : stack[^1] is { Name: "div", Source: { } around } && TableMarkup.IsTag(around)))
            {
                preRead = CssElement.From(token, t) with { BoxName = "div" };
                path.Add(preRead.Value);
                var tableDisplay = sheets.AuthorDisplay(path, (token as StyledHtmlToken)?.InlineDeclarations ?? default);
                path.RemoveAt(path.Count - 1);
                if (tableDisplay is "block" or "flex" or "grid")
                {
                    name = "div";
                    displayRead = blockTable = true;
                }
                else if (name == "table") preRead = null;
                // A part that is display:none, or an empty one (which makes no box), is dropped.
                else if (tableDisplay == "none" || EndOfElement(tokens, t, name, null) is var partEnd
                    && tokens[(t + 1)..partEnd].TrueForAll(static inner => inner.Kind == HtmlTokenKind.Text && HtmlTokens.AllSpace(inner.Value)))
                {
                    if (implied) impliedOpen--;
                    t = EndOfElement(tokens, t, name, null);
                    continue;
                }
                else throw new FactsPdfException("FPDF1201",
                    $"A {name} that is not display:block, flex, grid or none in a table made a block by its display (which a browser wraps in anonymous table boxes) is not supported.", token.Offset);
            }
            // A span that is a child of a flex or grid container is blockified: it is laid out as the
            // block item it becomes, with its width, padding, borders and margins.
            var spanItem = name == "span" && token.Kind == HtmlTokenKind.Start && suppressed == 0
                && (table is null || cellBlocks > 0) && stack[^1].Box is { BoxStyle.HasItems: true };
            if (token.Kind == HtmlTokenKind.Start && !token.SelfClosing && !blockTable && (IsCustomElement(name) || spanItem
                || (InlineDisplayHost(name) || InlinedBlockHost(name))
                    && (sheets.HasDisplayRules || CssStylesheets.CouldShowElement((token as StyledHtmlToken)?.InlineDeclarations ?? default))
                || InlineDisplayHost(name) && !IsCustomElement(name)
                    && (sheets.HasOutOfFlowRules || CssStylesheets.PlacesOutOfFlow((token as StyledHtmlToken)?.InlineDeclarations ?? default))))
            {
                preRead = CssElement.From(token, t);
                path.Add(preRead.Value);
                var authorDisplay = sheets.AuthorDisplay(path, (token as StyledHtmlToken)?.InlineDeclarations ?? default);
                // An absolutely positioned inline element is a block box: read as a div, like a flex item.
                // Only as the child of a block with no line open, and not when empty (an empty one paints nothing).
                var lifted = InlineDisplayHost(name) && !IsCustomElement(name) && suppressed == 0 && table is null
                    && current is null && stack[^1].Box is not null
                    && !(t + 1 < tokens.Count && tokens[t + 1].Kind == HtmlTokenKind.End)
                    && authorDisplay is null or "inline" or "block"
                    && (sheets.HasOutOfFlowRules || CssStylesheets.PlacesOutOfFlow((token as StyledHtmlToken)?.InlineDeclarations ?? default))
                    && sheets.AuthorOutOfFlow(path, (token as StyledHtmlToken)?.InlineDeclarations ?? default);
                path.RemoveAt(path.Count - 1);
                if (lifted) { spanItem = true; authorDisplay = authorDisplay == "block" ? "block" : null; }
                if (authorDisplay == "none" && IsCustomElement(name))
                {
                    // display:none removes the whole subtree, unread, as it does for datalist.
                    t = EndOfElement(tokens, t, name, null);
                    continue;
                }
                var itemParent = (table is null || cellBlocks > 0) && stack[^1].Box is { BoxStyle.HasItems: true };
                if (spanItem && authorDisplay is null or "inline") name = "div";
                else if (authorDisplay == "inline" && InlinedBlockHost(name) && !itemParent)
                {
                    name = "span";
                    displayRead = inlined = true;
                }
                else if (authorDisplay is "block" or "flex" or "grid" && !PanelDisplayHost(name))
                {
                    name = "div";
                    displayRead = true;
                }
                else if (authorDisplay is "inline-block" or "inline-flex" or "inline-grid")
                {
                    if (!PanelDisplayHost(name)) name = "div";
                    displayRead = true;
                    blockified = itemParent;
                    atomic = !itemParent;
                }
            }
            if (name == "style")
            {
                if (ListTag(stack[^1].Name) || table is not null)
                    throw new FactsPdfException("FPDF1101", "style cannot be a direct list child or table descendant.", token.Offset);
                if (token.Kind == HtmlTokenKind.End)
                {
                    if (!insideStyle) throw new FactsPdfException("FPDF1101", "Unexpected style end tag.", token.Offset);
                    insideStyle = false; continue;
                }
                if (++elements > options.MaxElements) throw new FactsPdfException("FPDF1002", "Element limit exceeded.", token.Offset);
                // In a paragraph or inline element a style is a display:none child, as anywhere else: its
                // stylesheet applies to the whole document and the text around it collapses as if it were
                // absent.
                if (!(stack[^1].Name is "#root" or "head" || Container(stack[^1].Name) || ParagraphTag(stack[^1].Name) || InlineTag(stack[^1].Name)))
                    throw new FactsPdfException("FPDF1101", "style must be at document, head, container, paragraph or inline level.", token.Offset);
                if (stack.Count - impliedOpen > options.MaxDepth) throw new FactsPdfException("FPDF1003", "Nesting limit exceeded.", token.Offset);
                insideStyle = true; continue;
            }
            if (!(ParagraphTag(name) || Container(name) || InlineTag(name) || TableMarkup.IsTag(name)
                || VoidInlineTag(name) || ReplacedTag(name) || HiddenTag(name) || FormControls.Tag(name)
                || name is "img" or "svg" or "hr" or "br" or "head" or "title" or "meta" or "link" or "base" or "marquee"))
            {
                if (token.Kind == HtmlTokenKind.Start && token.SelfClosing && table is { Cell: null }) continue;
                if (token.Kind == HtmlTokenKind.Start && table is { Cell: null })
                {
                    FosterBeforeTable(name, token.Offset);
                    continue;
                }
                throw new FactsPdfException("FPDF1102", FormControls.UnsupportedReason(name)
                    ?? $"Element '{name}' is not supported in this development slice.", token.Offset);
            }
            if (token.Kind == HtmlTokenKind.End)
            {
                if (stack.Count == 1 || stack[^1].Name != name)
                    throw new FactsPdfException("FPDF1101", name == "p"
                        ? "An unmatched </p> (for example after a table that closed its paragraph) would make a browser insert an empty paragraph; remove it."
                        : $"Unexpected end tag '{name}'.", token.Offset);
                if (TableMarkup.IsTag(name))
                {
                    if (name is "td" or "th" or "caption") { AfterText(); Flush(); }
                    table!.End(name, token.Offset);
                    if (name == "table")
                    {
                        table.Node.IgnoresPositions = sheets.IgnoredRelative;
                        if (outerTables is not { Count: > 0 } && table.Node.BoxStyle.Flex.InlineTable && !stack[^1].Detached
                            && !table.EmptyTable && !InlineTag(stack[^2].Name))
                            (lineTable, lineTableHost, lineTableStyle, lineTableSpace) = (table.Node, children, stack[^2].Style, false);
                        if (table.EmptyTable && table.FosterHost is { } trimmedHost)
                        {
                            for (var hi = trimmedHost.Count - 1; hi >= 0; hi--)
                                if (ReferenceEquals(trimmedHost[hi], table.Node)) { trimmedHost.RemoveAt(hi); break; }
                        }
                        if (outerTables is { Count: > 0 }) (table, cellBlocks) = outerTables.Pop();
                        else table = null;
                        // A display:none table leaves the paragraph around it to continue.
                        if (stack[^1].Detached && stack[^1].After is Paragraph resumed)
                        {
                            current = resumed;
                            anonymous = true;
                        }
                    }
                    Pop(); continue;
                }
                if (name == "details")
                {
                    // The details' content (its children other than the first summary) is one block
                    // after the summary; a closed details hides it (content-visibility:hidden in the
                    // user-agent shadow tree). Its ::after box follows that block and always shows.
                    Flush();
                    var state = detailsStates[^1];
                    detailsStates.RemoveAt(detailsStates.Count - 1);
                    if (!state.Open) children.RemoveRange(state.AfterSummary, children.Count - state.AfterSummary);
                }
                AfterText();
                if ((ParagraphTag(name) || Container(name)) && !stack[^1].Suppressed) Flush();
                AfterBox();
                if (name == "q" && suppressed == 0)
                    Add(Quotes(stack[^1].BoxStyle, stack[^1].Style, stack[^1].SourceOffset).Next("c"), stack[^1].Style);
                if (stack[^1].Inline is { } endingBox) AddInlineBoxEdge(endingBox, false);
                if (stack[^1].FlexItem) Flush();
                var firstSummaryEnd = name == "summary" && detailsStates.Count > 0 && detailsStates[^1].SummaryDepth == stack.Count;
                Pop();
                if (firstSummaryEnd) EndSummary(detailsStates[^1]);
                continue;
            }
            if (!implied && ++elements > options.MaxElements) throw new FactsPdfException("FPDF1002", "Element limit exceeded.", token.Offset);
            // A stylesheet link with other link types fails as an unsupported style source wherever it
            // appears, before any placement check; rel="stylesheet" alone was applied by CssStylesheets.
            var stylesheetLink = false;
            if (name == "link")
                foreach (var (attribute, value) in token.Attributes!)
                    if (attribute == "rel") stylesheetLink = LinkRelations(value, token.Offset);
            // An svg is foreign content, where a self-closing tag closes the element.
            if (token.SelfClosing && !VoidInlineTag(name) && name is not ("img" or "svg" or "hr" or "br" or "meta" or "link" or "base" or "col" or "input"))
                throw new FactsPdfException("FPDF1101", "Non-void HTML tags cannot be XML-self-closed in this subset.", token.Offset);
            if (name == "table" && table is not null)
                CheckNestedTable(table, outerTables?.Count ?? 0, cellBlocks, stack[^1].Name, token.Offset);
            if (name == "table")
                CheckTableDepth(CssTableDepth(stack) + 1 + (table is null ? 0 : 1 + (outerTables?.Count ?? 0)), token.Offset);
            if (TableMarkup.IsTag(name) && name != "table" && table is null)
                throw new FactsPdfException("FPDF1101", "Table structural elements require their explicit table parents.", token.Offset);
            // pre, blockquote, figure, dl, dt, dd and every other flow block lay out with the ordinary block
            // layout wherever a block can stand: in a list item, a dd, or a td or th (where the cell's content
            // becomes a block fragment, see TableCellBlocks), nested as deep as the limits allow.
            // Metadata in a cell is cell content the user-agent sheet hides; anywhere else in a table
            // the parser would move it in front of the table (foster parenting), which is not reproduced.
            if (token.Kind == HtmlTokenKind.Start && table is { Cell: null } && name != "table" && IsCustomElement(source))
            {
                if (token.SelfClosing) continue;
                FosterBeforeTable(source, token.Offset);
                continue;
            }
            if (name != "table" && !(MetadataTag(name) && table?.Cell is not null))
                table?.CheckChild(CellChildParent(name), name, token.Offset, cellBlocks > 0);
            // A rule is a block: in a heading, a pre (or a p of a flat table cell) it would split that box
            // around itself, which is not implemented; inline elements around it are split (SplitInlines).
            // A table start tag closes an open p (the HTML parser, standards mode); any other text
            // element still open around it would have to be split around the table, which only inline
            // elements in a block, list item or body can be (the text before it is its own line box).
            // HtmlImpliedElements drops a form start tag while the parser's form element pointer is
            // set, so a form reaches here inside another only after a </form> that could not close
            // the outer one (it was out of scope, past a table cell); the parser then nests the forms.
            if (name == "form" && AnyFrame(stack, f => f.Name == "form"))
                throw new FactsPdfException("FPDF1101", "A form nested in another form after a </form> that could not close it (past a table cell) is not supported.", token.Offset);
            if (name == "table" && AnyFrame(stack, f => ParagraphTag(f.Name)))
                throw new FactsPdfException("FPDF1101",
                    "A table cannot be placed inside a heading, pre or an inline element of a paragraph; close the element before the table.", token.Offset);
            // A block inside inline elements splits them into the line boxes before and after it (CSS 2.1
            // section 9.2.1.1), and a paragraph or heading too; inside a pre it fails (SplitInlines). A slot is
            // display:contents: it is no box, so a block inside it joins the block around the slot.
            if ((ParagraphTag(name) || Container(name) || name is "hr" or "table") && !atomic)
            {
                // A start tag that ends an open p reaches here inside one only where the parser would reopen a
                // formatting element after it (<p><b>A<div>), which is not modelled: the block is not in the p.
                if (stack[ContainingFrame()].Name == "p" && HtmlImpliedElements.ClosesParagraph(source))
                    throw new FactsPdfException("FPDF1101", BlockInParagraph, token.Offset);
                SplitInlines(token.Offset);
            }
            if (ListTag(stack[^1].Name) && name != "li" && !MetadataTag(name) && !InlineTag(name) || name == "li" && !ListTag(stack[^1].Name))
                throw new FactsPdfException("FPDF1101", "li must be a direct child of ol/ul, whose only element children are li.", token.Offset);
            if (ListTag(name)) result.HasLists = true;
            if (stack[^1].Name == "title" || (stack[^1].Name == "head" && name is not ("title" or "meta" or "link" or "base")))
                throw new FactsPdfException("FPDF1101", "Unsupported head/title content.", token.Offset);
            if (name == "head" && stack[^1].Name is not ("html" or "#root"))
                throw new FactsPdfException("FPDF1101", "head must be at document level.", token.Offset);
            // In body the parser inserts title, meta, link and base where they are written (the "in
            // head" rules from "in body"); the user-agent sheet hides them, so they print nothing
            // unless author CSS shows them, which would need a box this reader never builds.
            if (MetadataTag(name) && stack[^1].Name != "head")
            {
                path.Add(CssElement.From(token, t));
                var metadataDisplay = sheets.AuthorDisplay(path, (token as StyledHtmlToken)?.InlineDeclarations ?? default);
                path.RemoveAt(path.Count - 1);
                if (metadataDisplay is not (null or "none"))
                    throw new FactsPdfException("FPDF1201",
                        $"{name} is display:none in the user-agent sheet; an author display that shows it is not supported.", token.Offset);
            }
            if (name == "base")
            {
                if (baseSeen) throw new FactsPdfException("FPDF1101", "A document may have only one base element.", token.Offset);
                baseSeen = true;
            }

            var parent = stack[^1].Style;
            // Text decorations do not propagate into an atomic inline box (CSS Text Decoration 3).
            if (atomic && parent.Decoration != TextDecoration.None)
                parent = parent with { Decoration = TextDecoration.None, DecorationColor = null, DecorationThickness = null,
                    DecorationPattern = TextDecorationPattern.Solid };
            var parentBox = stack[^1].BoxStyle;
            var boxStyle = BoxStyle.Initial;
            var style = ElementDefaults(parent, sharedDefaults);
            var styleOwned = false;
            // The HTML user-agent sheet's th and caption {text-align:-internal-center}: centred when
            // the parent's computed text-align is its initial value (start), otherwise the
            // parent's alignment is inherited as usual. Author declarations still win below.
            var parentAlignStart = stack[^1].AlignStart;
            // The first summary child of a details, wherever it is among the children, is the one the
            // user-agent shadow tree shows first and the user-agent sheet gives the disclosure marker
            // (details > summary:first-of-type).
            var firstSummary = name == "summary" && stack[^1].Name == "details" && detailsStates[^1] is { SummarySeen: false };
            if (firstSummary) detailsStates[^1].SummarySeen = true;
            if ((name is "th" or "caption" || blockTable && source == "th") && parentAlignStart && style.Alignment != TextAlignment.Center)
            {
                // A shared default stays shared: sibling cells reuse one centred copy of it.
                if (styleOwned)
                {
                    style.Alignment = TextAlignment.Center;
                    style.Direction |= TextDirection.PhysicalAlign;
                }
                else if (ReferenceEquals(centredSource, style)) style = centredStyle!;
                else
                {
                    centredSource = style;
                    style = style with { Alignment = TextAlignment.Center, Direction = (byte)(style.Direction | TextDirection.PhysicalAlign) };
                    centredStyle = style;
                }
            }
            var columnSpan = 1;
            var rowSpan = 1;
            string? href = null;
            var hidden = false;
            var linkRel = false;
            var baseHrefOrTarget = false;
            string? widthAttribute = null, heightAttribute = null, srcdoc = null;
            string? cellPaddingHint = null;
            var cellBorderHint = false;
            var borderless = false;
            var noshade = false;
            var detailsOpen = false;
            var contentTypePragma = false;
            int? listStart = null, listValue = null;
            var listReversed = false;
            ListMarkerKind? listTypeHint = null;
            CssDeclaration? widthHint = null, heightHint = null, spacingHint = null;
            List<CssDeclaration>? extraHints = null;
            var directed = false;
            foreach (var (attribute, value) in token.Attributes!)
            {
                if (attribute == "style")
                {
                    // Declarations were parsed once during source collection (and validated there). The
                    // metadata elements of head are display:none, so what a style attribute declares on
                    // them changes nothing, except a display that would show head itself.
                    if (name == "head" && CssStylesheets.CouldShowElement((token as StyledHtmlToken)?.InlineDeclarations ?? default))
                        throw new FactsPdfException("FPDF1103", "A head with a display other than none would print its content, which is not supported.", token.Offset);

                }
                else if (attribute == "href" && source == "a")
                {
                    // Non-strict mode keeps the text as a link (blue, underlined) without an annotation
                    // when the target is not an absolute HTTPS or mailto URI. An in-document link ("#name")
                    // jumps to a named destination at the element the name targets (LinkTargets).
                    href = PdfLinkAnnotations.ValidateUri(value, token.Offset, options.CssWarnings, baseUri);
                    if (href is { Length: > 1 } && href[0] == PdfLinkAnnotations.FragmentMarker)
                        (fragmentNames ??= new(StringComparer.Ordinal)).Add(href[1..]);
                }
                // A PDF link annotation always opens its URI outside the document, so the browsing
                // context (target) and the hyperlink relations (noopener, nofollow, ...) change nothing.
                else if (source == "a" && attribute == "target") AnchorTarget("a", value, token.Offset);
                // base sets the URL that relative link hrefs resolve against (when it is an absolute
                // http or https URL) and the default link target, held to the a rule. Images and
                // stylesheets are caller-supplied resources named by their exact text, never resolved.
                else if (name == "base" && attribute == "href")
                {
                    baseHrefOrTarget = true;
                    baseUri = PdfLinkAnnotations.BaseUri(value);
                }
                else if (name == "base" && attribute == "target")
                {
                    AnchorTarget("base", value, token.Offset);
                    baseHrefOrTarget = true;
                }
                else if (source == "a" && attribute == "rel") AnchorRelations(value, token.Offset);
                // br clear (left, right, all or both) is the presentational hint clear on the break: it moves
                // the following line below earlier floats. float accepts only none, so no float exists and the
                // break lays out as without it, as in Chrome; any other value maps to nothing in HTML.
                else if (name == "br" && attribute == "clear") { }
                else if (attribute == "colspan" && name is "td" or "th")
                    columnSpan = ParseColumnSpan(value, table!.Node.Columns.Count == 0 ? TableMarkup.MaxColumns : table.Node.Columns.Count,
                        token.Offset, cancellation);
                else if (attribute == "start" && name == "ol")
                    listStart = ParseListOrdinal(value, token.Offset, cancellation);
                // start is an ol attribute: Chrome numbers a ul or menu from 1 whatever it says.
                else if (attribute == "start" && name is "ul" or "menu") { }
                // A list item's value sets its ordinal in any list (Chrome numbers a decimal ul or menu by it too).
                else if (attribute == "value" && name == "li" && ListTag(stack[^1].Name))
                    listValue = ParseListOrdinal(value, token.Offset, cancellation);
                else if (attribute == "reversed" && name == "ol")
                {
                    if (value.Length != 0 && !value.Equals("reversed", StringComparison.OrdinalIgnoreCase))
                        throw new FactsPdfException("FPDF1103",
                            "ol reversed accepts only an empty boolean attribute or 'reversed'.", token.Offset);
                    listReversed = true;
                }
                // A presentational hint below every author declaration (see CssStylesheets.Compute).
                else if (attribute == "type" && name is "ol" or "ul" or "li")
                    listTypeHint = ListMarkerTypes.TypeAttribute(name, value, token.Offset);
                // meta's own attributes were judged when the tags were collected (HtmlMeta): a UTF-8
                // charset, any other name, property, content, http-equiv or itemprop that a static
                // render never reads, and a color-scheme that resolves to light.
                else if (name == "meta" && attribute is "charset" or "name" or "property" or "content" or "http-equiv" or "itemprop" or "media") { }
                // A link that only names a related resource (icon, canonical, alternate, preconnect,
                // manifest) is never fetched or painted by a static render. A stylesheet link would
                // change the render, and external resources are never loaded, so it fails FPDF1204 like @import.
                else if (name == "link" && attribute == "rel") linkRel = true; // validated before placement
                // A stylesheet link's media query list was evaluated when its stylesheet was applied.
                else if (name == "link" && attribute == "media" && stylesheetLink) { }
                else if (name == "link" && attribute is "href" or "type" or "sizes" or "hreflang" or "crossorigin"
                    or "as" or "color" or "integrity" or "referrerpolicy") { }
                // srcset and sizes pick the image (ImageSource); an image map (usemap) adds no link
                // annotation and paints nothing in Chrome's print output, so it changes nothing on paper.
                else if (name == "img" && attribute is "src" or "alt" or "srcset" or "sizes" or "usemap") { }
                // Presentational hints for CSS width and height, below every author declaration.
                else if (name == "img" && attribute == "border")
                {
                    if (HtmlPresentationalHints.Border(value, token.Offset) is { } borderHints)
                        (extraHints ??= []).AddRange(borderHints);
                }
                else if (name == "img" && attribute == "align")
                {
                    if (HtmlPresentationalHints.ImageAlign(value, token.Offset) is { } imageHints)
                        (extraHints ??= []).AddRange(imageHints);
                }
                // align sets text-align on every element but those it places (images, tables, rules, captions).
                else if (attribute == "align" && HtmlAttributeNames.AlignsText(source))
                {
                    if (HtmlPresentationalHints.Align(name, value, token.Offset) is { } alignHint)
                        (extraHints ??= []).Add(alignHint);
                }
                else if (attribute == "rowspan" && name is "td" or "th") rowSpan = ParseRowSpan(value);
                else if (attribute == "size" && name == "hr") { }
                else if (attribute == "align" && (name == "hr" || name == "table" && value.Equals("center", StringComparison.OrdinalIgnoreCase)))
                    (extraHints ??= []).AddRange(HtmlPresentationalHints.AlignMargins(value, token.Offset));
                else if (name == "hr" && attribute == "noshade") noshade = true;
                else if (HtmlPresentationalHints.Legacy(source, attribute, value, token.Offset, out var legacyHints))
                {
                    if (legacyHints is not null) (extraHints ??= []).AddRange(legacyHints);
                }
                else if (attribute == "popover")
                {
                    if (!(name is "source" or "track" or "area" or "embed" || HiddenTag(name) || HideableElement(name)))
                        throw new FactsPdfException("FPDF1103",
                            "popover is not supported on html, body, head metadata, table rows, row groups, cells, captions or columns, or wbr.", token.Offset);
                    hidden = true;
                }
                else if (attribute == "width" && HtmlPresentationalHints.Width(name))
                    widthHint = HtmlPresentationalHints.Declaration(CssProperty.Width, attribute, value, token.Offset);
                else if (attribute == "height" && HtmlPresentationalHints.Height(name))
                    heightHint = HtmlPresentationalHints.Declaration(CssProperty.Height, attribute, value, token.Offset);
                // border on a table: an outset border of that many pixels on the table and a 1px inset
                // border on each of its cells, as presentational hints; 0 asks for none.
                else if (attribute == "border" && name == "table")
                {
                    var tableBorder = HtmlPresentationalHints.TableBorder(value);
                    cellBorderHint = tableBorder > 0;
                    if (cellBorderHint)
                    {
                        var colour = token.Attributes!.GetValueOrDefault("bordercolor") is { } named
                            ? HtmlPresentationalHints.LegacyColor(named) : null;
                        (extraHints ??= []).AddRange(HtmlPresentationalHints.Borders(
                            tableBorder.ToString(System.Globalization.CultureInfo.InvariantCulture) + "px", colour is null ? "outset" : "solid",
                            token.Offset, colour ?? "currentcolor"));
                    }
                }
                else if (attribute == "cellspacing" && name == "table")
                    spacingHint = HtmlPresentationalHints.CellSpacing(value, token.Offset);
                else if (attribute == "cellpadding" && name == "table")
                    cellPaddingHint = HtmlPresentationalHints.Dimension(value, absoluteOnly: true);
                // The svg's own attributes (size, viewBox, paint, accessibility) are read by SvgReader.
                else if (name == "svg" && SvgReader.RootAttribute(attribute)) { }
                else if (name == "time" && attribute == "datetime" || name == "data" && attribute == "value"
                    || name == "q" && attribute == "cite") { }
                // The user-agent rule [dir]{direction}: a presentational hint below every author declaration. On
                // inline text it would also isolate the text (CheckRightToLeft); auto still fails below.
                else if (attribute == "dir" && (value.Equals("ltr", StringComparison.OrdinalIgnoreCase)
                    || value.Equals("rtl", StringComparison.OrdinalIgnoreCase)))
                {
                    directed = true;
                    if (value.Length == 3 && (value[0] is 'r' or 'R' || parent.RightToLeft))
                        (extraHints ??= []).Add(CssDeclaration.Create(CssProperty.Direction, "direction", value.ToLowerInvariant(), false, 0, token.Offset));
                }
                // The user-agent rule [hidden]{display:none}: accepted wherever display:none is (every
                // block, list, list item, inline element, replaced element, rule and table, in lists and
                // table cells too); until-found would need find-in-page.
                else if (attribute == "hidden")
                {
                    if (value.Length != 0 && !value.Equals("hidden", StringComparison.OrdinalIgnoreCase))
                        throw new FactsPdfException("FPDF1103", "hidden accepts only an empty boolean attribute or 'hidden'.", token.Offset);
                    // Elements that are display:none anyway (or have no box) take it as they are.
                    if (!(name is "source" or "track" or "area" or "embed" || HiddenTag(name) || HideableElement(name)))
                        throw new FactsPdfException("FPDF1103",
                            "hidden is not supported on html, body, head metadata, table rows, row groups, cells, captions or columns, or wbr: removing a table part would reshape the table grid.", token.Offset);
                    hidden = true;
                }
                // Global attributes Chrome prints nothing for (HtmlGlobalAttributes): identity, event handlers
                // (FactsPDF runs no script and a printed page receives no events), accessibility, focus and
                // editing hints, microdata.
                else if (HtmlGlobalAttributes.NoEffect(attribute)) { }
                else if (name == "html" && attribute == "xmlns" && value == HtmlGlobalAttributes.HtmlNamespace) { }
                // A canvas's width and height are its intrinsic size, not CSS hints (video and iframe use the
                // presentational hints above).
                else if (name == "canvas" && attribute is "width" or "height")
                {
                    if (attribute == "width") widthAttribute = value; else heightAttribute = value;
                }
                else if (name == "iframe" && attribute == "srcdoc") srcdoc = value;
                else if (name == "iframe" && attribute == "frameborder")
                {
                    if (value is "0" or "no") borderless = true;
                    else if (value is not ("1" or "yes"))
                        throw new FactsPdfException("FPDF1103", "iframe frameborder accepts only 0, 1, no or yes.", token.Offset);
                }
                else if (name == "details" && attribute == "open") detailsOpen = true;
                else if (ElementAttribute(source, attribute, token.Offset)) { }
                // size belongs to input, select, hr and font; on any other element it is a name without a meaning.
                else if (attribute == "size" && name is not ("input" or "select" or "hr" or "font" or "basefont")) { }
                // A custom attribute (one neither HTML nor SVG defines) and the global attributes that only affect
                // interaction, editing or accessibility print nothing; they are kept for attribute selectors.
                else if (HtmlAttributeNames.Ignored(attribute) || HtmlAttributeNames.WithoutEffect(source, attribute)) { }
                else
                {
                    var unsupported = new FactsPdfException("FPDF1103", $"Attribute '{attribute}' is not supported.", token.Offset);
                    if (!options.SkipUnsupported) throw unsupported;
                    options.CssWarnings!.Add(unsupported, skipped: true);
                }
            }
            if (source == "a")
            {
                if (AnyFrame(stack, frame => (frame.Source ?? frame.Name) == "a"))
                    throw new FactsPdfException("FPDF1101", "Nested links are not supported.", token.Offset);
                if (href is not null)
                {
                    if (!styleOwned) { style = style with { }; styleOwned = true; }
                    style.LinkUri = href;
                }
            }
            if (name == "link")
            {
                if (!linkRel) throw new FactsPdfException("FPDF1103", "link requires a rel attribute.", token.Offset);
                continue;
            }
            if (name == "base")
            {
                if (!baseHrefOrTarget) throw new FactsPdfException("FPDF1103", "base requires an href or target attribute.", token.Offset);
                continue;
            }
            if (name == "meta")
            {
                if (contentTypePragma && token.Attributes!.GetValueOrDefault("content") is { } content
                    && HtmlEncoding.ContentCharset(content) is { } charset)
                    HtmlEncoding.RequireLabel(charset, token.Offset);
                continue;
            }
            if (VoidInlineTag(name))
            {
                if (name == "source" && stack[^1].Name == "picture") (pictureSources ??= []).Add((stack[^1].SourceOffset, token));
                path.Add(CssElement.From(token, t));
                var voidDeclarations = (token as StyledHtmlToken)?.InlineDeclarations ?? default;
                if (name == "wbr")
                {
                    // A soft wrap opportunity with no glyph: the zero-width space the line breaker
                    // knows (TextLines.WordBreakOpportunity), in the style it would have in the text.
                    var (wordBreakStyle, _) = sheets.Compute(style, styleOwned, parent, root, rootFontSize, parentBox, path,
                        false, false, token.Offset, voidDeclarations);
                    path.RemoveAt(path.Count - 1);
                    // Where white-space forbids soft wrapping (nowrap, pre) a browser still honours the
                    // opportunity in ways this line breaker does not model, so it fails there.
                    if (wordBreakStyle.NoWrap)
                        throw new FactsPdfException("FPDF1201", "wbr inside white-space:nowrap or pre text is not supported.", token.Offset);
                    Add(((char)TextLines.WordBreakOpportunity).ToString(), wordBreakStyle);
                    continue;
                }
                // source, track and area (and embed) are display:none or box-less in the user-agent sheet.
                var (voidStyle, voidBox) = sheets.Compute(style, styleOwned, parent, root, rootFontSize, parentBox, path,
                    false, true, token.Offset, voidDeclarations, hidden: true, pseudoName: "div");
                path.RemoveAt(path.Count - 1);
                // An embed never gets a box, whatever its display (probed in Chrome); source, track and
                // area get an empty block box when an author display shows them.
                if (name == "embed" || voidBox.DisplayNone) continue;
                if (table is not null || AnyFrame(stack, f => ParagraphTag(f.Name) || InlineTag(f.Name) || ListTag(f.Name) || f.Name == "li"))
                    throw new FactsPdfException("FPDF1101",
                        $"A {name} shown by an author display must be a standalone block outside paragraphs, inline elements, lists and tables.", token.Offset);
                Flush();
                children.Add(new BlockNode("div", voidStyle, voidBox, token.Offset));
                continue;
            }
            if (name is "td" or "th" && table?.CellPaddingHint is { } cellPadding
                && HtmlPresentationalHints.CellPadding(cellPadding, token.Offset) is { } paddingHints)
                (extraHints ??= []).AddRange(paddingHints);
            if (name is "td" or "th" && table is { CellBorderHint: true })
                (extraHints ??= []).AddRange(HtmlPresentationalHints.Borders("1px", table.SolidCellBorders ? "solid" : "inset", token.Offset));
            path.Add(preRead ?? CssElement.From(token, t));
            if (name is not ("head" or "title"))
                (style, boxStyle) = sheets.Compute(style, styleOwned, parent, root, rootFontSize, parentBox, path,
                    ParagraphTag(name), BoxTag(name) || HiddenTag(name) || FormControls.Tag(name),
                    token.Offset, (token as StyledHtmlToken)?.InlineDeclarations ?? default, allowStyling: name != "br",
                    hidden: hidden || HiddenTag(name), listTypeHint: listTypeHint, widthHint: widthHint, heightHint: heightHint,
                    pseudoName: inlined ? "span" : SubjectAlias(name) ?? (name != source && Container(name) ? name : null), uaName: blockTable ? source + " block" : firstSummary ? "summary" : name == "iframe" ? borderless ? "iframe-borderless" : "iframe" : name == "fieldset" ? name : name == "hr" && noshade ? "hr-noshade" : null,
                    inlineLevel: atomic || blockified, spacingHint: spacingHint, extraHints: extraHints, inlined: inlined);
            // A table is placed by -webkit-left, -webkit-center or -webkit-right and starts its own cells afresh.
            var alignReset = name == "table" && TextDirection.BlockShare(style) is not null;
            if (alignReset) style = style with { Alignment = style.RightToLeft ? TextAlignment.Right : TextAlignment.Left, Direction = (byte)(style.Direction & ~TextDirection.AlignMask) };
            if (name is not ("head" or "title"))
            {
                style = TextDirection.Resolve(style, parent);
                if ((style.RightToLeft || parent.RightToLeft) && !boxStyle.DisplayNone && suppressed == 0 && !sheets.InHiddenSubtree)
                    CheckRightToLeft(name, style, parent, boxStyle, directed, atomic || blockified, sheets, token.Offset);
            }
            if (name == "table" && boxStyle is { AbsolutePosition: false } && (boxStyle.MarginLeft.Value < 0 || boxStyle.MarginRight.Value < 0))
                throw new FactsPdfException("FPDF1201",
                    $"A negative margin-{(boxStyle.MarginLeft.Value < 0 ? "left" : "right")} is supported only on a block box in block flow, not on text, a table, an inline box or a flex or grid item.", token.Offset);
            // On a list or table only position:absolute counts; in the flow its offsets and z-index change nothing.
            if (boxStyle is { AbsolutePosition: false } && name is "table" or "ul" or "ol" or "menu" && boxStyle.Offsets != BoxOffsets.Initial)
            {
                if (boxStyle.RelativePosition && !boxStyle.DisplayNone)
                    throw new FactsPdfException("FPDF1201",
                        "position:relative is supported on paragraphs, headings, report panels and body outside lists, tables and flex or grid items (and on html without offsets); this box stays static.",
                        token.Offset);
                boxStyle = boxStyle with { Offsets = BoxOffsets.Initial };
            }
            if (name is "table" or "td" or "th")
                boxStyle = HtmlPresentationalHints.TableBorderInk(boxStyle, style.Color,
                    name != "table" && table is { CellBorderHint: true } ? table.BorderColourSources : null);
            // The display read ahead must be the one the cascade computes, unless display:none on an
            // ancestor removes the element, where no box is made of either.
            if (displayRead && !sheets.InHiddenSubtree && !(inlined ? sheets.LastDisplay == "inline" : atomic || blockified
                    ? sheets.LastDisplay is "inline-block" or "inline-flex" or "inline-grid"
                    : sheets.LastDisplay is "block" or "flex" or "grid"))
                throw new FactsPdfException("FPDF1201",
                    $"The display of this {source} element depends on var(), all or cascade layers, which decide between an inline and a block box only after it is read; declare display directly.", token.Offset);
            // An outline is not painted around the line boxes of an inline box.
            if (inlined && boxStyle.Outline.EffectiveWidth > 0)
                throw new FactsPdfException("FPDF1201", "An outline is not supported on a block with display:inline.", token.Offset);
            if (!(style.FontSize is >= 0 and <= InlineCss.MaxFontSize)) throw new FactsPdfException("FPDF1202", "Computed font size is outside the supported range.", token.Offset);
            if (name is not ("head" or "title")) ApplyCounters(name, boxStyle, listStart, listValue, listReversed, token.Offset);
            if (name == "slot")
            {
                // A slot is display:contents: it generates no box, so no box property can show, a text
                // decoration is not drawn on it, and as the child of a flex or grid container its content
                // would become items of that container.
                if (boxStyle with { MarkerKind = BoxStyle.Initial.MarkerKind, MarkerInside = false, MarkerString = null, Quotes = null, BorderBoxSizing = false } != BoxStyle.Initial
                    || style.Decoration != parent.Decoration)
                    throw new FactsPdfException("FPDF1201",
                        "A slot is display:contents and draws no box: margins, padding, borders, backgrounds, sizes and text decorations on it are not supported.", token.Offset);
                if ((table is null || cellBlocks > 0) && stack[^1].Box is { BoxStyle.HasItems: true })
                    throw new FactsPdfException("FPDF1201", "A slot directly inside a flex or grid container is not supported.", token.Offset);
            }
            if (HiddenTag(name))
            {
                // The subtree is display:none, so it is dropped unread (only its end tag is looked
                // for). An author display that shows a dialog or datalist would need a box this
                // renderer never builds, so it fails; an audio's display:none is !important.
                path.RemoveAt(path.Count - 1);
                if (name != "audio" && !boxStyle.DisplayNone)
                    throw new FactsPdfException("FPDF1201", $"{name} is display:none; an author display that shows it is not supported.", token.Offset);
                t = EndOfElement(tokens, t, name, null);
                continue;
            }
            var winningTextAlign = name is "head" or "title" ? null : sheets.LastTextAlign;
            var alignStart = alignReset || winningTextAlign switch
            {
                null => parentAlignStart && name is not ("th" or "caption") && !(blockTable && source == "th"),
                "start" or "initial" => true,
                "inherit" or "unset" => parentAlignStart,
                _ => false
            };
            if (name == "html")
            {
                rootFontSize = style.FontSize;
                result.RootStyle = style;
                result.RootBox = boxStyle;
                sheets.ComputedRoot = style;
                result.CanvasColor = boxStyle.BackgroundColor;
                if (boxStyle.IsFlexContainer) result.FlexRootOffset = Math.Max(token.Offset, 0);
            }
            // CSS Overflow 3, section 3.3: while the root element's overflow is visible the body's applies to
            // the viewport, which clips nothing on a printed page, and the body box itself keeps visible.
            if (name == "body" && result.RootBox is null or { OverflowX: OverflowKind.Visible, OverflowY: OverflowKind.Visible }
                && (boxStyle.OverflowX != OverflowKind.Visible || boxStyle.OverflowY != OverflowKind.Visible))
                boxStyle = boxStyle with { OverflowX = OverflowKind.Visible, OverflowY = OverflowKind.Visible };
            // ::details-content wraps the content after the summary: apply its colour and background to a
            // direct content child before the painted box is created.
            if (suppressed == 0 && stack.Count > 0 && name != "summary"
                && stack[^1].Name == "details" && stack[^1].DetailsContent is { } detailsPseudo)
            {
                style = style with { Color = detailsPseudo.Text.Color, TextFillColor = detailsPseudo.Text.TextFillColor };
                if (detailsPseudo.Background is { } detailsBackground)
                    boxStyle = boxStyle with { BackgroundColor = detailsBackground };
            }
            // CSS Backgrounds 3, section 2.11.2: when the root element has no background the body's
            // background paints the canvas, and the body box itself paints none.
            var paintedBodyBox = boxStyle;
            // The lines of a paragraph in columns are the content of a panel: the columns take the paragraph's
            // box, and its margins stand outside them.
            var paragraphColumns = name is "p" or "pre" && boxStyle.Flex.IsMultiColumn;
            // A paragraph that is a flex or grid container is a panel too: its inline children and text are its items.
            var paragraphItems = ParagraphTag(name) && boxStyle.HasItems;
            if (paragraphColumns || paragraphItems)
            {
                (style, boxStyle) = ParagraphPanel(style, boxStyle);
                paintedBodyBox = boxStyle;
            }
            if (name == "body" && result.CanvasColor is null && boxStyle.BackgroundColor is { } bodyBackground)
            {
                result.CanvasColor = bodyBackground;
                paintedBodyBox = boxStyle with { BackgroundColor = null, BackgroundUsesCurrentColor = false };
            }
            if (name == "br") { path.RemoveAt(path.Count - 1); if (!boxStyle.DisplayNone) Add("", parent, true); continue; }
            if (stack.Count - impliedOpen > options.MaxDepth) throw new FactsPdfException("FPDF1003", "Nesting limit exceeded.", token.Offset);
            if (token.Kind == HtmlTokenKind.Start && !implied && boxStyle.AbsolutePosition && !boxStyle.DisplayNone && suppressed == 0
                && name != "img" && !InHiddenSubtree() && !InClosedDetails(firstSummary))
            {
                var absoluteEnd = EndOfElement(tokens, t, name, null);
                if (AbsentAbsoluteBox(boxStyle, sheets, tokens, t, absoluteEnd))
                {
                    t = absoluteEnd;
                    path.RemoveAt(path.Count - 1);
                    continue;
                }
                // A painted absolute child anchored to the bottom of an empty, fixed-height relative
                // report panel (Workiva page-number footers): lay the panel out as a column flex
                // container justified to the end, which places the child at the same bottom edge.
                var parentFrame = stack[^1];
                var parentStyle = parentFrame.BoxStyle;
                if (parentFrame.Box is not null && parentFrame.ChildStart == children.Count && current is null
                    && parentStyle.RelativePosition && parentStyle.Height is { IsPercent: false, Value: > 0 }
                    && !InlineBox.HasBoxFeatures(parentStyle) && parentStyle.BackgroundColor is null or { IsInvisible: true }
                    && boxStyle.InsetBottom is { IsPercent: false, Value: 0 } && boxStyle.InsetTop is null
                    && boxStyle.InsetLeft is null && boxStyle.InsetRight is null && boxStyle.Width is not null
                    && !InlineBox.HasBoxFeatures(boxStyle))
                {
                    var footerPanelStyle = parentStyle with
                    {
                        Flex = parentStyle.Flex with
                        {
                            Display = BoxDisplay.Flex, Direction = FlexFlowDirection.Column,
                            JustifyContent = FlexJustify.FlexEnd
                        }
                    };
                    var originalPanel = parentFrame.Box;
                    var footerPanel = new BlockNode(originalPanel.Name, originalPanel.Style, footerPanelStyle,
                        originalPanel.SourceOffset)
                    {
                        ListStart = originalPanel.ListStart, ListValue = originalPanel.ListValue,
                        ListReversed = originalPanel.ListReversed
                    };
                    children[parentFrame.ChildStart - 1] = footerPanel;
                    stack[^1] = parentFrame with { Box = footerPanel, BoxStyle = footerPanelStyle };
                    boxStyle = boxStyle with
                    {
                        AbsolutePosition = false, InsetTop = null, InsetBottom = null, InsetLeft = null, InsetRight = null
                    };
                }
                else
                {
                    if (name != "table" && !ListTag(name) && !ParagraphTag(name) && !Container(name))
                        throw new FactsPdfException("FPDF1202",
                            $"position:{(boxStyle.FixedPosition ? "fixed" : "absolute")} is supported on blocks, paragraphs, lists, tables and images, not on {source}; wrap it in a div.", token.Offset);
                    outOfFlow = true;
                    atomic = false;
                    boxStyle = boxStyle with { Float = BoxFloat.None };
                    paintedBodyBox = boxStyle;
                }
            }
            object? before = null, after = null;
            if (sheets.HasPseudoRules && name is not ("head" or "title"))
            {
                before = Generate(CssPseudoElement.Before, name, style, boxStyle, token.Offset);
                after = Generate(CssPseudoElement.After, name, style, boxStyle, token.Offset);
            }
            if (name == "table")
            {
                // A display:none table (or one inside a hidden inline element) is read and validated into a
                // node that is never placed, and the paragraph open around it continues after it.
                var detached = boxStyle.DisplayNone || suppressed > 0 || outOfFlow;
                Paragraph? resume = null;
                if (detached)
                {
                    resume = current;
                    current = null;
                    currentPadding = null;
                    anonymous = false;
                }
                // An inline-table after inline content of its line is an atomic box of that line.
                var inLine = false;
                if (!detached && table is null && boxStyle.Flex.InlineTable && !InlineTag(stack[^1].Name))
                {
                    if (current is null && lineTable is not null)
                    {
                        current = CreateAnonymousParagraph(token.Offset);
                        anonymous = true;
                        if (current.Runs.Count == 0) current = null;
                    }
                    inLine = current is { Runs.Count: > 0 } && !current.Runs[^1].IsBreak && TextLines.HasTextContent(current, cancellation);
                }
                var written = boxStyle;
                if (inLine)
                {
                    boxStyle = InLineTableStyle(boxStyle, token.Offset);
                    detached = true;
                }
                else if (!detached) Flush();
                var node = new TableNode(style, boxStyle, token.Offset);
                if (inLine)
                {
                    AddInlineBlock(InlineTableBox(node, written, stack[^1].Style), token.Offset);
                    resume = current;
                    current = null;
                    currentPadding = null;
                    anonymous = false;
                }
                if (outOfFlow) PlaceOutOfFlow(name, node, style, boxStyle, token.Offset);
                if (table is not null)
                {
                    // A table directly in a cell is block content of that cell, laid out like a list in one:
                    // a wrapper block holds it, and the cell lays the wrapper out as a fragment. Inside the
                    // cell's block content it is a child of the open block, as in any block.
                    if (!detached && cellBlocks > 0) children.Add(node);
                    else if (!detached)
                    {
                        var cell = table.Cell!;
                        var wrapper = new BlockNode("div", cell.Style, BoxStyle.Initial, token.Offset);
                        wrapper.Add(node);
                        cell.Contents.Add(new TableCellBlock(wrapper));
                    }
                    (outerTables ??= new()).Push((table, cellBlocks));
                    cellBlocks = 0;
                }
                else if (!detached) children.Add(node);
                table = new(node)
                {
                    CellPaddingHint = cellPaddingHint,
                    CellBorderHint = cellBorderHint,
                    SolidCellBorders = cellBorderHint && HtmlPresentationalHints.LegacyColor(token.Attributes!.GetValueOrDefault("bordercolor") ?? "") is not null,
                    HiddenRows = hiddenRows,
                    FosterHost = outerTables is null && !detached ? children : null,
                    FosterIndex = outerTables is null && !detached ? children.Count - 1 : 0,
                    FosterStyle = stack[^1].Style
                };
                stack.Add(new(name, style, boxStyle, null, token.Offset, 0, alignStart, After: resume, Detached: detached));
                continue;
            }
            if (TableMarkup.IsTag(name))
            {
                if (boxStyle.DisplayNone && name is "td" or "th")
                {
                    table!.HiddenCell();
                    t = EndOfElement(tokens, t, name, null);
                    path.RemoveAt(path.Count - 1);
                    continue;
                }
                if (boxStyle.DisplayNone && name == "tr")
                {
                    table!.HiddenRow(token.Offset);
                    t = EndOfElement(tokens, t, name, null);
                    path.RemoveAt(path.Count - 1);
                    continue;
                }
                table!.Start(name, style, boxStyle, token.Offset, columnSpan, rowSpan);
                if (name == "col") { path.RemoveAt(path.Count - 1); continue; }
                stack.Add(new(name, style, boxStyle, null, token.Offset, 0, alignStart, After: after));
                AddGenerated(Realize(before));
                continue;
            }
            if (name == "marquee")
            {
                // Chrome's user-agent marquee is an inline-block whose animated text is not printed, leaving
                // a blank box of its line height. The line box adds the baseline strut below its 18px height,
                // so the blank block is 22px tall (16.5pt).
                t = EndOfElement(tokens, t, name, null);
                path.RemoveAt(path.Count - 1);
                if (boxStyle.DisplayNone || suppressed > 0) continue;
                Flush();
                var blank = new BlockNode("div", style,
                    boxStyle with { Height = new CssLength(16.5), MinHeight = null, MaxHeight = null }, token.Offset);
                if (FlatCell() && table!.Cell is { } marqueeCell) marqueeCell.Contents.Add(new TableCellBlock(blank));
                else children.Add(blank);
                continue;
            }
            if (FormControls.Tag(name))
            {
                var controlItem = (table is null || cellBlocks > 0) && stack[^1].Box is { BoxStyle.HasItems: true };
                if (name is "meter" or "progress" && !boxStyle.DisplayNone && suppressed == 0 && controlItem)
                    throw new FactsPdfException("FPDF1201", "A meter or progress bar as a flex or grid item is not supported yet.", token.Offset);
                // Text decorations do not reach an atomic inline box, and a control starts its text afresh.
                if (style.Decoration != TextDecoration.None)
                    style = style with { Decoration = TextDecoration.None, DecorationColor = null, DecorationThickness = null,
                        DecorationPattern = TextDecorationPattern.Solid };
                // Read before any other element is computed: it asks which properties the author set.
                var look = StyledControls.Read(name, token.Attributes!, style, boxStyle, sheets, controlItem, options.ChromePlatform, options.QuirksMode, token.Offset);
                StyledControls.Part? part = null;
                BlockNode? bareControl = null;
                if (name == "input" && !boxStyle.DisplayNone && token.Attributes!.GetValueOrDefault("type")?.ToLowerInvariant() is { } check
                    && check is "checkbox" or "radio")
                    if (sheets.LastAppearance == "none") bareControl = StyledControls.Bare(check == "radio", style, boxStyle, sheets, token.Offset);
                    else part = StyledControls.ReadPart(check == "radio", boxStyle, sheets, controlItem ? stack[^1].BoxStyle.Flex : null, token.Offset);
                string? label = null;
                List<FormControls.SelectOption>? selectOptions = null;
                if (name == "button")
                {
                    // The label is the button's text; elements inside a button are not supported.
                    var labelBuilder = new System.Text.StringBuilder();
                    var closed = false;
                    for (var i = t + 1; i < tokens.Count && !closed; i++)
                    {
                        var inner = tokens[i];
                        if (inner.Kind == HtmlTokenKind.Text) labelBuilder.Append(HtmlTokens.Decode(inner.Value));
                        else if (inner.Kind == HtmlTokenKind.End && inner.Value == "button") { t = i; closed = true; }
                        else throw new FactsPdfException("FPDF1101", "A button holds only text; elements inside a button are not supported yet.", inner.Offset);
                    }
                    if (!closed) throw new FactsPdfException("FPDF1101", "Unclosed element 'button'.", token.Offset);
                    label = string.Join(' ', labelBuilder.ToString().Split(HtmlWhitespace, StringSplitOptions.RemoveEmptyEntries));
                }
                else if (name == "textarea")
                {
                    // RCDATA (HtmlTokens): at most one text token, then the end tag. The parser drops one newline
                    // right after the start tag.
                    var raw = "";
                    var next = t + 1;
                    if (next < tokens.Count && tokens[next].Kind == HtmlTokenKind.Text) raw = tokens[next++].Value;
                    if (next >= tokens.Count || tokens[next] is not { Kind: HtmlTokenKind.End, Value: "textarea" })
                        throw new FactsPdfException("FPDF1101", "Unclosed element 'textarea'.", token.Offset);
                    raw = raw.StartsWith("\r\n", StringComparison.Ordinal) ? raw[2..] : raw.Length > 0 && raw[0] is '\n' or '\r' ? raw[1..] : raw;
                    label = HtmlTokens.Decode(raw);
                    t = next;
                }
                else if (name == "select") selectOptions = ReadSelectOptions(ref t);
                // The children of a meter or progress are fallback content Chrome does not render.
                else if (name is "meter" or "progress") t = EndOfElement(tokens, t, name, null);
                // A display:none control (or one in a hidden inline element, or in non-strict mode inside any
                // display:none element) has no box to build.
                if (boxStyle.DisplayNone || suppressed > 0 || sheets.InHiddenSubtree) { path.RemoveAt(path.Count - 1); continue; }
                svg ??= new SvgDocument(options.MaxDisplayCommands, cancellation);
                forms ??= new FormContext(path, sheets);
                FormControls.PlaceholderLook? placeholderLook = null;
                if (sheets.HasPlaceholderRules && (name is "input" or "textarea"))
                {
                    var placeholderParent = style with { Color = FormControls.PlaceholderColor };
                    var (placeholderStyle, placeholderBox) = sheets.Compute(ElementDefaults(placeholderParent, sharedDefaults), false,
                        placeholderParent, root, rootFontSize, boxStyle, path, paragraph: false, block: false, token.Offset, default,
                        pseudo: CssPseudoElement.Placeholder, pseudoName: "span");
                    if (!(placeholderStyle.FontSize is >= 0 and <= InlineCss.MaxFontSize))
                        throw new FactsPdfException("FPDF1202", "Computed font size is outside the supported range.", token.Offset);
                    placeholderLook = new FormControls.PlaceholderLook(placeholderStyle, placeholderBox);
                }
                var control = bareControl ?? FormControls.Build(name, token.Attributes!, label, style, boxStyle, token.Offset, options, svg, controlGlyphs, forms,
                    look, part, selectOptions, placeholderLook);
                path.RemoveAt(path.Count - 1);
                if (control is null) continue;
                if (control is BlockNode styled) AddControl(styled, boxStyle.DisplayBlock || controlItem, token.Offset);
                else AddReplaced((ImageNode)control, name, token.Offset);
                continue;
            }
            if (name == "img")
            {
                List<HtmlToken>? sources = null;
                if (stack[^1].Name == "picture" && pictureSources is not null)
                    foreach (var (picture, sourceToken) in pictureSources)
                        if (picture == stack[^1].SourceOffset) (sources ??= []).Add(sourceToken);
                // A hidden image without a source (a slot that a script fills) has nothing to check or draw.
                if ((boxStyle.DisplayNone || suppressed > 0) && string.IsNullOrWhiteSpace(token.Attributes!.GetValueOrDefault("src"))
                    && !token.Attributes.ContainsKey("srcset") && sources is null)
                {
                    path.RemoveAt(path.Count - 1);
                    continue;
                }
                if (ImageSource(token, sources) is not { } resourceName)
                    throw new FactsPdfException("FPDF1103", "img requires an explicit resource name in src or srcset; paths and URLs are unsupported.", token.Offset);
                PdfImage? image;
                if (DataUriImages.IsDataUri(resourceName)) image = sheets.DataImages.Load(resourceName, token.Offset);
                else if (!ImageResources.ValidName(resourceName))
                    throw new FactsPdfException("FPDF1103", "img requires an explicit resource name or a data:image URL in src; paths and URLs are unsupported.", token.Offset);
                else if (!options.Images.TryGetValue(resourceName, out image))
                    throw new FactsPdfException("FPDF1604", $"Image resource '{resourceName}' was not supplied.", token.Offset);
                var drawing = image.Svg is null ? null
                    : (svgImages ??= new(options, cancellation)).Draw(image, resourceName, ref boxStyle, path.Exists(open => open.Name is "td" or "th"), token.Offset);
                if (drawing is not null) drawing.IsImage = true;
                if (boxStyle.Float != BoxFloat.None) throw new FactsPdfException("FPDF1201", CssStylesheets.FloatHosts, token.Offset);
                if (boxStyle.RelativePosition)
                    throw new FactsPdfException("FPDF1201", "position:relative on an img is not supported; put it on a div around the image.", token.Offset);
                if (boxStyle.AbsolutePosition)
                {
                    var shown = !boxStyle.DisplayNone && suppressed == 0 && !InHiddenSubtree() && !InClosedDetails(false);
                    var (placed, picture) = AbsoluteImage(boxStyle, token.Offset);
                    var pictureNode = new ImageNode(image, style, picture, token.Offset, token.Attributes.GetValueOrDefault("alt"), drawing);
                    if (shown)
                    {
                        if (picture.Effects.Opacity < 1 && (drawing is not null || picture.HasPaint))
                            throw new FactsPdfException("FPDF1201",
                                "opacity is supported on a JPEG or PNG image without a background, border, outline or shadow of its own; put it on a div around the image.", token.Offset);
                        var holderNode = new BlockNode("div", style, placed, token.Offset);
                        holderNode.Add(pictureNode);
                        PlaceOutOfFlow("div", holderNode, style, placed, token.Offset);
                    }
                    path.RemoveAt(path.Count - 1); continue;
                }
                AddReplaced(new ImageNode(image, style, boxStyle, token.Offset, token.Attributes.GetValueOrDefault("alt"), drawing),
                    name, token.Offset);
                path.RemoveAt(path.Count - 1); continue;
            }
            if (name == "svg")
            {
                svg ??= new SvgDocument(options.MaxDisplayCommands, cancellation);
                var graphic = SvgReader.Read(tokens, ref t, svg, sheets, path, stack.Count - impliedOpen, options.MaxDepth, style.Color);
                AddReplaced(new ImageNode(null, style, SvgSizing(boxStyle, graphic), token.Offset, null, graphic),
                    name, token.Offset);
                path.RemoveAt(path.Count - 1); continue;
            }
            if (ReplacedTag(name))
            {
                AddReplaced(ReplacedBox(name, style, boxStyle, widthAttribute, heightAttribute, token.Offset, srcdoc), name, token.Offset);
                path.RemoveAt(path.Count - 1);
                t = EndOfElement(tokens, t, name, name == "video"
                    ? source => throw new FactsPdfException("FPDF1103",
                        "video source needs a media resource, which is not supported; a video with none prints as a transparent box.", source.Offset)
                    : null);
                continue;
            }
            if (name == "hr")
            {
                path.RemoveAt(path.Count - 1);
                // A display:none rule leaves no box and no paragraph boundary.
                if (boxStyle.DisplayNone || suppressed > 0) continue;
                Flush();
                var rule = new BlockNode(name, style, FlatOpacity(boxStyle, style.Color, token.Offset), token.Offset);
                // Directly in a td or th the rule makes the cell's content a block fragment.
                if (FlatCell() && table!.Cell is { } ruleCell) ruleCell.Contents.Add(new TableCellBlock(rule));
                else children.Add(rule);
                continue; // void block; no open frame or text runs
            }
            // An implied body with no box declarations (box-sizing alone changes nothing without a
            // width) adds no box, so a page without body tags keeps its read tree; a styled one paints
            // and lays out like an explicit body. Directly in a flat table cell only a flow block other than
            // p opens a box, which makes the cell's content a block fragment.
            var boxed = BoxTag(name) && (table?.Cell is null || cellBlocks > 0 || CellBlockTag(name))
                && !(implied && paintedBodyBox with { BorderBoxSizing = false, Quotes = null } == BoxStyle.Initial);
            // A block inside a display:none inline element (which has no box to remove) is removed with it.
            if (suppressed > 0) boxed = false;
            // A hidden atomic inline box is removed like a hidden block (see Pop).
            if (atomic && (boxStyle.DisplayNone || !boxed)) atomic = false;
            // float does nothing on a flex or grid item. Any other float is a block box that Pop gathers,
            // with the floats beside it, into one row (GatherFloats).
            if (boxStyle.Float != BoxFloat.None && !boxStyle.DisplayNone && suppressed == 0 && !sheets.InHiddenSubtree)
            {
                if (stack[^1].Box is { BoxStyle.HasItems: true })
                    paintedBodyBox = boxStyle = paintedBodyBox with { Float = BoxFloat.None };
                // The cascade has refused a float on any other kind of element.
                else if (!boxed || atomic || table?.Cell is not null && cellBlocks == 0)
                    throw new FactsPdfException("FPDF1201",
                        "A float is supported among block boxes, not as an inline-block or directly in a table cell.", token.Offset);
                else floats = true;
            }
            // A display:none element without a box (inline text, a flat cell paragraph) is suppressed: it
            // adds nothing and does not end the paragraph around it.
            var frameSuppressed = !boxed && (boxStyle.DisplayNone || suppressed > 0);
            // Style-only pseudo-elements are computed from the originating element's box and then applied to
            // the matching glyph range or details content.
            PseudoText? firstLetter = null, firstLine = null, detailsContent = null;
            if (!frameSuppressed && name is not ("head" or "title"))
            {
                if (name == "details" && sheets.HasDetailsContentRules)
                    detailsContent = PseudoFor(CssPseudoElement.DetailsContent, true, style, boxStyle, token.Offset);
                // A flex or grid container has no first line or letter of its own.
                if (ParagraphTag(name) && !paragraphItems)
                {
                    if (sheets.HasFirstLetterRules)
                        firstLetter = PseudoFor(CssPseudoElement.FirstLetter, false, style, boxStyle, token.Offset);
                    if (sheets.HasFirstLineRules)
                        firstLine = PseudoFor(CssPseudoElement.FirstLine, false, style, boxStyle, token.Offset);
                }
            }
            if ((ParagraphTag(name) || Container(name)) && !frameSuppressed && !atomic && !outOfFlow) Flush();
            // `html`, head/title metadata and spans remain structural
            // inheritance/style contexts, never painted block boxes.
            BlockNode? box = null;
            if (boxed)
            {
                var boxName = name is "form" or "details" or "summary" or "fieldset" || paragraphColumns || paragraphItems ? "div" : name;
                box = boxStyle.RelativePosition || boxStyle.AbsolutePosition || boxStyle.Effects.CreatesStackingContext || boxStyle.ZIndex is not null
                    ? new ContainingBlock(boxName, style, paintedBodyBox, token.Offset)
                    {
                        ListStart = listStart, ListValue = listValue, ListReversed = listReversed
                    }
                    : new BlockNode(boxName, style, paintedBodyBox, token.Offset)
                    {
                        ListStart = listStart, ListValue = listValue, ListReversed = listReversed
                    };
                if (paintedBodyBox.AvoidBreakBefore || paintedBodyBox.AvoidBreakAfter) result.HasBreakAvoid = true;
                // A paragraph element holds at most its own paragraph (block children are rejected
                // or close it first), which the child list keeps in its first slot without an array.
                // An atomic inline box goes into the paragraph around it instead.
                if (outOfFlow) PlaceOutOfFlow(name, box, style, boxStyle, token.Offset);
                else if (!atomic) children.Add(box);
                if (name == "li" && sheets.HasMarkerRules && ListTag(stack[^1].Name) && !boxStyle.DisplayNone
                    && MarkerOf(style, boxStyle, listValue, token.Offset) is { } marker)
                    (result.MarkerStyles ??= new(ReferenceEqualityComparer.Instance))[box] = marker;
            }
            if (!frameSuppressed && !outOfFlow && !sheets.InHiddenSubtree && !InHiddenSubtree() && !InClosedDetails(firstSummary)
                && (boxStyle.RelativePosition || boxStyle.Effects.CreatesStackingContext
                    || boxStyle.ZIndex is not null && stack[^1].Box is { BoxStyle.HasItems: true }))
                RecordLayer(boxStyle, atomic ? null : box as ContainingBlock, token.Offset);
            OuterParagraph? outer = null;
            if (atomic || outOfFlow && box is not null)
            {
                if (atomic) AddInlineBlock(box!, token.Offset);
                outer = new OuterParagraph(current, anonymous, currentPadding, trimLeading, lastCellText);
                current = null;
                anonymous = false;
                currentPadding = null;
                trimLeading = false;
                lastCellText = null;
            }
            if (firstSummary && sheets.HasMarkerRules && MarkerOf(style, boxStyle, null, token.Offset) is not null)
                throw new FactsPdfException("FPDF1201", "::marker on a summary is not supported.", token.Offset);
            // Each inline child of a flex or grid container, and each run of text between them, is its own
            // item: close the anonymous paragraph before and after the inline element.
            // A suppressed inline child generates no item, so the text runs around it form one item.
            var flexItem = !frameSuppressed && InlineTag(name) && (table is null || cellBlocks > 0) && stack[^1].Box is { BoxStyle.HasItems: true };
            if (flexItem) Flush();
            if (flexItem && InlineBox.HasBoxFeatures(boxStyle))
                throw new FactsPdfException("FPDF1201",
                    "Padding, borders, margins, a background, an outline or vertical-align on an inline child of a flex or grid container are not supported; the child is a blockified item.", token.Offset);
            if (InlineTag(name) && boxStyle.RelativePosition
                && (boxStyle.InsetTop is { IsPercent: true } || boxStyle.InsetTop is null && Moves(boxStyle.InsetBottom)
                    || Moves(boxStyle.InsetLeft) || boxStyle.InsetLeft is null && Moves(boxStyle.InsetRight)))
                throw new FactsPdfException("FPDF1201",
                    "An inline element supports only a relative top length offset; bottom, horizontal or percentage offsets are not supported.", token.Offset);
            if (boxStyle.RelativePosition && !frameSuppressed && InlineTag(name)
                && stack.FindLast(static frame => frame.Box is not null).Box is { } holder) holder.HoldsPositionedInline = true;
            var inlineTarget = inlineTargetNames is not null && token.Attributes is { } targetAttributes
                && targetAttributes.TryGetValue("id", out var targetId) && inlineTargetNames.Contains(targetId);
            var elementBox = !frameSuppressed && InlineTag(name) && !flexItem
                && (InlineBox.Needed(boxStyle, style, parent) || inlineTarget)
                ? new InlineBox(boxStyle, style, parent, token.Offset) : null;
            stack.Add(new(name, style, boxStyle, box, token.Offset, children.Count, alignStart, flexItem, after,
                name != source ? source : null, elementBox, Suppressed: frameSuppressed, Outer: outer,
                FirstLetter: firstLetter, FirstLine: firstLine, DetailsContent: detailsContent, HoldsBlocks: paragraphItems));
            if (frameSuppressed) suppressed++;
            if (box is not null && table?.Cell is not null) cellBlocks++;
            if (elementBox is not null) AddInlineBoxEdge(elementBox, true);
            // A q is wrapped in its quotes' marks (q::before and q::after are open-quote and close-quote).
            if (name == "q" && suppressed == 0) Add(Quotes(boxStyle, style, token.Offset).Next("o"), style);
            if (name == "details") detailsStates.Add(new DetailsState { Open = detailsOpen });
            if (firstSummary)
            {
                detailsStates[^1].SummaryDepth = stack.Count;
                detailsStates[^1].SummaryStart = box is not null && children.Count > 0 && ReferenceEquals(children[^1], box) ? children.Count - 1 : children.Count;
                if (boxStyle.MarkerKind == ListMarkerKind.Disclosure)
                {
                    if (!boxStyle.MarkerInside)
                        throw new FactsPdfException("FPDF1201", "A summary marker outside the summary (list-style-position:outside) is not supported.", token.Offset);
                    AddReplaced(DisclosureMarker(style, detailsStates[^1].Open, token.Offset), "summary marker", token.Offset);
                    trimLeading = true;
                }
                else if (boxStyle.MarkerKind != ListMarkerKind.None)
                    throw new FactsPdfException("FPDF1201",
                        "A summary marker other than the disclosure triangle (the default) and list-style-type:none is not supported.", token.Offset);
            }
            if (ParagraphTag(name) && !frameSuppressed && !paragraphItems)
            {
                current = new Paragraph(style, token.Offset, RunCount(tokens, t + 1, name));
                anonymous = false;
                if (FlatCell() && (boxStyle.PaddingTop.Value != 0 || boxStyle.PaddingRight.Value != 0
                    || boxStyle.PaddingBottom.Value != 0 || boxStyle.PaddingLeft.Value != 0))
                    currentPadding = boxStyle;
            }
            var realizedBefore = Realize(before);
            if (realizedBefore is BlockNode beforeBox && !frameSuppressed) children.Add(beforeBox);
            else AddGenerated(realizedBefore);
            if (name == "details")
            {
                // The ::before box precedes the summary slot; the content starts after it.
                Flush();
                detailsStates[^1].ContentStart = children.Count;
                if (!HasSummaryChild(tokens, t)) DefaultSummary(style, boxStyle, token.Offset);
            }
        }
        // The end of the input closes every element: HtmlImpliedElements has written the end tags of
        // all but body and html, which close here.
        readOffset = html.Length;
        while (table is null && stack.Count > 1 && stack[^1].Name is "p" or "body" or "html")
        {
            Close(); // attach under the correct parent BEFORE popping
        }
        if (stack.Count > 1) throw new FactsPdfException("FPDF1101", $"Unclosed element '{stack[^1].Name}'.", html.Length);
        Flush();
        svg?.Resolve(tokens);
        if (floats) GatherFloats(0, null);
        if (cellLeaks is not null)
            foreach (var (cell, node, offset) in cellLeaks)
                if (cell.Contents[^1] is not TableCellBlock last || !ReferenceEquals(last.Node, node))
                    throw new FactsPdfException("FPDF1201",
                        "Floats that end a box which does not contain them are not supported when other content of the table cell follows the box: clear them (a clearfix, or an empty box with clear).", offset);
        if (leaking is { Count: > 0 })
            throw new FactsPdfException("FPDF1201", "Floats that end a box which does not contain them are not supported here: clear them (a clearfix, or an empty box with clear).", leaking.Values.Min());
        result.Children.TakeChildren(children, 0);
        if (result.Absolutes is { } absolutes)
        {
            absolutes.Layers = layers;
            foreach (var (node, layer) in blockLayers ?? []) node.Layers = [layer];
            Dictionary<int, StackPlace>? lasts = null;
            foreach (var absolute in absolutes.All)
                if (absolute.LastLayer is { } last) (lasts ??= []).Add(absolute.SourceOffset, last);
            if (lasts is not null)
                foreach (var absolute in absolutes.All)
                    if (absolute.LiesBelow(lasts))
                        throw new FactsPdfException("FPDF1201",
                            "An absolutely positioned box inside another one, which holds a later positioned, translucent or transformed element, is not supported.", absolute.SourceOffset);
            absolutes.Rank();
        }
        if (options.Tagged)
        {
            result.Structure = DocumentStructure.Build(tokens, cancellation);
            foreach (var row in hiddenRows!) result.Structure.RemoveRow(row);
        }
        if (fragmentNames is not null) result.LinkTargets = LinkTargets.Resolve(fragmentNames, tokens, sheets.Dropped, cancellation);
        result.MediaPageArea = sheets.MediaAreaUsed;
        return result;
    }
    /// <summary>
    /// An svg's width and height attributes are presentational hints: they become its CSS width
    /// and height unless author CSS sets them. Without a viewBox (no intrinsic ratio) a missing
    /// dimension takes the replaced-element default of 300 by 150 px; with one, a missing dimension
    /// follows the viewBox ratio, and with neither attribute the svg fills its containing block's
    /// width, as Chrome lays it out.
    /// </summary>
    private static BoxStyle SvgSizing(BoxStyle box, SvgGraphic graphic)
    {
        var width = box.Width ?? graphic.WidthHint;
        var height = box.Height ?? (graphic.HeightHint is { } hint ? new CssLength(hint) : null);
        if (graphic.ViewBox is null)
        {
            width ??= new CssLength(225);
            height ??= new CssLength(112.5);
        }
        else if (width is null && height is null)
        {
            // The width that fills the containing block leaves room for the svg's own margins.
            var margins = (box.MarginLeftAuto || box.MarginLeft.IsPercent ? 0 : box.MarginLeft.Value)
                + (box.MarginRightAuto || box.MarginRight.IsPercent ? 0 : box.MarginRight.Value);
            width = new CssLength(100, IsPercent: true, Fixed: -margins);
        }
        return width == box.Width && height == box.Height ? box : box with { Width = width, Height = height };
    }

    private static readonly char[] HtmlWhitespace = [' ', '\t', '\r', '\n', '\f'];

    /// <summary>A rule that paints only its background or only its borders takes its opacity as the alpha of those
    /// colours, which looks the same: nothing in it lies on anything else.</summary>
    private static BoxStyle FlatOpacity(BoxStyle box, Rgb color, int offset)
    {
        var opacity = box.Effects.Opacity;
        if (opacity >= 1) return box;
        var bordered = box.BorderTop.EffectiveWidth > 0 || box.BorderRight.EffectiveWidth > 0
            || box.BorderBottom.EffectiveWidth > 0 || box.BorderLeft.EffectiveWidth > 0;
        if (box.Gradient is not null || box.BackgroundImage is not null || box.Outline.EffectiveWidth > 0
            || bordered && box.BackgroundColor is { IsInvisible: false })
            throw new FactsPdfException("FPDF1201",
                "opacity on an hr is supported when it paints only a background colour or only borders; put it on a div around the rule.", offset);
        Rgb Faded(Rgb paint) => new(paint.R, paint.G, paint.B, paint.A * opacity);
        BorderEdge Edge(BorderEdge edge) => edge with { Color = Faded(edge.Color ?? color) };
        return box with
        {
            Effects = box.Effects with { Opacity = 1 },
            BackgroundColor = box.BackgroundColor is { } background ? Faded(background) : null,
            BorderTop = Edge(box.BorderTop), BorderRight = Edge(box.BorderRight),
            BorderBottom = Edge(box.BorderBottom), BorderLeft = Edge(box.BorderLeft)
        };
    }

    // The image Chrome draws for an img (HTML "select an image source"): inside a picture, the first source
    // before it that has a srcset with a candidate; otherwise the img's own srcset, which wins over src when
    // it has a 1x candidate; otherwise src. Only what needs no device pixel ratio or viewport is decided: a
    // srcset with one candidate, without a descriptor or with 1x. A source Chrome would select for a type
    // other than PNG, JPEG, GIF or SVG (FactsPDF draws no other) or with its own width or height fails FPDF1103.
    private static string? ImageSource(HtmlToken img, List<HtmlToken>? sources)
    {
        if (sources is not null)
            foreach (var source in sources)
            {
                var attributes = source.Attributes!;
                if (!attributes.TryGetValue("srcset", out var set) || Candidate(set, source.Offset) is not { } candidate) continue;
                if (attributes.TryGetValue("type", out var type) && !DrawnImageType(type))
                    throw new FactsPdfException("FPDF1103",
                        $"A picture source of type '{type}' would be the one Chrome selects; FactsPDF draws only image/png, image/jpeg, image/gif and image/svg+xml sources.", source.Offset);
                if (attributes.ContainsKey("width") || attributes.ContainsKey("height"))
                    throw new FactsPdfException("FPDF1103",
                        "The width and height of a selected picture source replace the img's dimensions, which is not supported.", source.Offset);
                return candidate;
            }
        var attributesOfImg = img.Attributes!;
        if (attributesOfImg.TryGetValue("srcset", out var own) && Candidate(own, img.Offset) is { } chosen) return chosen;
        return attributesOfImg.GetValueOrDefault("src");
    }

    // The single image candidate of a srcset, or null when it has none (only white space).
    private static string? Candidate(string srcset, int offset)
    {
        var parts = srcset.Split(HtmlWhitespace, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        if (parts.Length > 2 || parts[0][0] == ',' || parts[^1][^1] == ',' || parts.Length == 2 && parts[1] != "1x")
            throw new FactsPdfException("FPDF1103",
                "srcset supports one image candidate with no descriptor or 1x; Chrome picks among several, or by a density or width descriptor, from the device pixel ratio and viewport.", offset);
        return parts[0];
    }

    // The MIME types of the images FactsPDF draws, as an img or picture source type names them.
    private static bool DrawnImageType(string type)
        => type.Trim(HtmlWhitespace).ToLowerInvariant() is "image/png" or "image/x-png" or "image/jpeg" or "image/jpg" or "image/pjpeg" or "image/gif" or "image/svg+xml";

    private sealed class DetailsState
    {
        public bool Open, SummarySeen;
        // The depth of the first summary's frame; where the content starts (after the ::before box),
        // where the first summary's boxes start, and where the content after the summary starts.
        public int SummaryDepth = -1, ContentStart, SummaryStart, AfterSummary;
    }

    // The label of a details' default summary in Chrome's en-US locale (IDS_DETAILS_WITHOUT_SUMMARY_LABEL).
    internal const string DefaultSummaryLabel = "Details";

    // Whether the details whose start tag is tokens[start] has a summary child element.
    private static bool HasSummaryChild(List<HtmlToken> tokens, int start)
    {
        var depth = 0;
        for (var i = start + 1; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Kind == HtmlTokenKind.End)
            {
                if (depth == 0) return false;
                depth--;
            }
            else if (token.Kind == HtmlTokenKind.Start)
            {
                if (depth == 0 && token.Value == "summary") return true;
                if (!token.SelfClosing && !HtmlImpliedElements.Void(token.Value)) depth++;
            }
        }
        return false;
    }

    // The index of the end tag that closes the element whose start tag is tokens[start], counting
    // nested elements of the same name; inspect sees every token in between.
    private static int EndOfElement(List<HtmlToken> tokens, int start, string name, Action<HtmlToken>? inspect)
    {
        var depth = 1;
        for (var i = start + 1; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Kind is not (HtmlTokenKind.Start or HtmlTokenKind.End)) continue;
            if (token.Kind == HtmlTokenKind.Start && token.Value == "source") inspect?.Invoke(token);
            if (token.Value != name) continue;
            if (token.Kind == HtmlTokenKind.End) { if (--depth == 0) return i; }
            else if (!token.SelfClosing) depth++;
        }
        throw new FactsPdfException("FPDF1101", $"Unclosed element '{name}'.", tokens[start].Offset);
    }

    // A canvas width or height attribute: a non-negative integer of ASCII digits in CSS px.
    private static double CanvasLength(string? value, double fallback, int offset)
    {
        if (value is null) return fallback;
        if (value.Length == 0 || value.Length > 5 || !value.All(char.IsAsciiDigit) || value == "0")
            throw new FactsPdfException("FPDF1103", "canvas width and height must be positive integers of at most five digits.", offset);
        return int.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The most tables that may nest, each in a cell of the one around it. Templates made with email
    /// builders nest six deep. Converting takes time in proportion to the size of the input at any depth up to
    /// twelve (measured on chains and trees of tables with fixed, percentage and automatic widths, heights,
    /// footers and row spans), because a cell's content is laid out once for each width
    /// (TableCellBlocks.Measure); the limit bounds the recursion, not the time.</summary>
    internal const int MaxTableNesting = 8;

    // A table may start directly in a td or th, or inside the block content of one (a panel, list item or
    // other block in the cell), where it is laid out like a table in any block; anywhere else (a caption, a
    // row, a flat cell's inline element) the nesting would need layout this engine does not have.
    private static void CheckNestedTable(TableMarkup outer, int outerCount, int cellBlocks, string parent, int offset)
    {
        if (outer.Cell is null || parent is not ("td" or "th") && cellBlocks == 0)
            throw new FactsPdfException("FPDF1101",
                "A table can be nested only inside a td or th cell (directly or in block content of the cell), not in a caption, a row or an inline element of a cell.", offset);
        CheckTableDepth(outerCount + 2, offset);
    }

    // Table elements and display:table boxes count alike.
    private static void CheckTableDepth(int depth, int offset)
    {
        if (depth > MaxTableNesting)
            throw new FactsPdfException("FPDF1003",
                $"Tables nest at most {MaxTableNesting} levels deep (each in a cell of the one around it).", offset);
    }

    // The open display:table boxes, the closing one included.
    private static int CssTableDepth(List<Frame> stack)
    {
        var depth = 0;
        for (var i = 0; i < stack.Count; i++)
            if (stack[i].BoxStyle.Flex.TablePart == TablePart.Table) depth++;
        return depth;
    }

    // The runs a paragraph element opened just before `start` will hold: one per text token, one
    // per br, img and svg and one per q start or end tag (its quotation mark) until its end tag, or until a block start or end that closes or rejects it. The
    // count is exact for a well-formed paragraph and only sizes the run list, so an input that
    // fails later merely over-counts.
    private static int RunCount(List<HtmlToken> tokens, int start, string name)
    {
        var count = 0;
        for (var i = start; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Kind == HtmlTokenKind.Text) { count++; continue; }
            if (token.Kind == HtmlTokenKind.StyleText) continue;
            var tag = token.Value;
            if (token.Kind == HtmlTokenKind.End && tag == name) break;
            if (ParagraphTag(tag) || Container(tag) || TableMarkup.IsTag(tag) || tag is "hr") break;
            if (token.Kind == HtmlTokenKind.Start && tag is "br" or "img" or "svg" || tag == "q") count++;
        }
        return count;
    }

    // Bounded positive ASCII decimal list ordinals only. Reject signs,
    // zero, overflow and decimal/exponent spellings instead of silently
    // truncating or wrapping generated PDF marker text.
    // Link types that name a related resource or a connection hint. None is fetched or painted when a
    // page renders to paper; stylesheet (and anything unknown) still fails.
    private static readonly SpanStringSet MetadataLinkTypes = new([
        "icon", "shortcut", "apple-touch-icon", "apple-touch-icon-precomposed", "mask-icon", "manifest", "canonical",
        "alternate", "author", "license", "help", "search", "next", "prev", "me", "pingback", "amphtml",
        "preconnect", "dns-prefetch", "prefetch", "preload", "modulepreload",
    ]);

    private static readonly SpanStringSet HyperlinkTypes = new([
        "noopener", "noreferrer", "nofollow", "opener", "external", "sponsored", "ugc", "author", "license",
        "help", "bookmark", "tag", "next", "prev", "alternate", "me", "privacy-policy", "terms-of-service", "search",
    ]);

    // _blank, _self, _parent, _top (any case) or a navigable name, which never starts with an underscore.
    private static void AnchorTarget(string element, string value, int offset)
    {
        if (value.Length == 0 || value[0] == '_' && !(value.Equals("_blank", StringComparison.OrdinalIgnoreCase)
            || value.Equals("_self", StringComparison.OrdinalIgnoreCase) || value.Equals("_parent", StringComparison.OrdinalIgnoreCase)
            || value.Equals("_top", StringComparison.OrdinalIgnoreCase)))
            throw new FactsPdfException("FPDF1103", element + " target must be _blank, _self, _parent, _top or a name.", offset);
    }

    private static void AnchorRelations(string value, int offset)
    {
        var any = false;
        foreach (var range in value.AsSpan().SplitAny(" \t\r\n\f"))
        {
            var type = value.AsSpan()[range];
            if (type.IsEmpty) continue;
            if (!HyperlinkTypes.Contains(type))
                throw new FactsPdfException("FPDF1103", $"a rel '{type.ToString()}' is not supported.", offset);
            any = true;
        }
        if (!any) throw new FactsPdfException("FPDF1103", "a rel must name at least one link type.", offset);
    }

    // Whether the link is a stylesheet link (rel="stylesheet" alone), whose caller-supplied stylesheet
    // CssStylesheets applied; any other combination with stylesheet (alternate stylesheet) still fails.
    private static bool LinkRelations(string value, int offset)
    {
        if (value.AsSpan().Trim(" \t\r\n\f").Equals("stylesheet", StringComparison.OrdinalIgnoreCase)) return true;
        // Any stylesheet token decides the diagnosis, whatever other tokens come first.
        foreach (var range in value.AsSpan().SplitAny(" \t\r\n\f"))
            if (value.AsSpan()[range].Equals("stylesheet", StringComparison.OrdinalIgnoreCase))
                throw new FactsPdfException("FPDF1204", "Only rel=\"stylesheet\" alone is supported; alternate stylesheets and other link types combined with it are not applied.", offset);
        var rest = value.AsSpan();
        var any = false;
        while (true)
        {
            var start = 0;
            while (start < rest.Length && HtmlTokens.Space(rest[start])) start++;
            rest = rest[start..];
            if (rest.IsEmpty) break;
            var end = 0;
            while (end < rest.Length && !HtmlTokens.Space(rest[end])) end++;
            if (!MetadataLinkTypes.Contains(rest[..end]))
                throw new FactsPdfException("FPDF1103",
                    $"link rel '{rest[..end].ToString()}' is not supported; only metadata links (icon, canonical, alternate, preconnect, ...) are accepted.", offset);
            any = true;
            rest = rest[end..];
        }
        if (!any) throw new FactsPdfException("FPDF1103", "link requires a non-empty rel.", offset);
        return false;
    }

    private static int ParseListOrdinal(string value, int offset, CancellationToken cancellation)
    {
        var start = 0;
        var end = value.Length;
        while (start < end && HtmlTokens.Space(value[start])) { cancellation.ThrowIfCancellationRequested(); start++; }
        while (end > start && HtmlTokens.Space(value[end - 1])) { cancellation.ThrowIfCancellationRequested(); end--; }
        // A valid integer (HTML rules for parsing integers): an optional minus or plus sign, then digits.
        // Zero and negative ordinals number like any other (Chrome prints "0." and "-2.").
        var negative = start < end && value[start] == '-';
        if (start < end && value[start] is '-' or '+') start++;
        var ordinal = 0;
        for (var i = start; i < end; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var digit = value[i] - '0';
            if (digit is < 0 or > 9 || ordinal > (ListMarkerTypes.MaxOrdinal - digit) / 10)
                throw new FactsPdfException("FPDF1103",
                    "List ordinals require ASCII decimal integers within -999999..999999.", offset);
            ordinal = ordinal * 10 + digit;
        }
        if (start == end)
            throw new FactsPdfException("FPDF1103",
                "List ordinals require ASCII decimal integers within -999999..999999.", offset);
        return negative ? -ordinal : ordinal;
    }

    // HTML's rules for a rowspan: an integer with any text after it, at most 65534; 0 spans to the end of
    // the row group, and a value that is no non-negative integer counts as 1.
    internal static int ParseRowSpan(string value)
    {
        const int max = 65534;
        var i = 0;
        while (i < value.Length && HtmlTokens.Space(value[i])) i++;
        var negative = i < value.Length && value[i] == '-';
        if (negative || i < value.Length && value[i] == '+') i++;
        var start = i;
        var span = 0;
        for (; i < value.Length && char.IsAsciiDigit(value[i]); i++) span = Math.Min(max, span * 10 + value[i] - '0');
        return i == start || negative && span > 0 ? 1 : span;
    }

    private static int ParseColumnSpan(string value, int columns, int offset, CancellationToken cancellation)
    {
        var start = 0;
        var end = value.Length;
        while (start < end && HtmlTokens.Space(value[start])) { cancellation.ThrowIfCancellationRequested(); start++; }
        while (end > start && HtmlTokens.Space(value[end - 1])) { cancellation.ThrowIfCancellationRequested(); end--; }
        var span = 0;
        for (var i = start; i < end; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var digit = value[i] - '0';
            if (digit is < 0 or > 9 || span > (columns - digit) / 10 || span * 10 + digit > columns)
                throw new FactsPdfException("FPDF1103", "colspan requires ASCII digits representing an explicit positive column count.", offset);
            span = span * 10 + digit;
        }
        if (span == 0)
            throw new FactsPdfException("FPDF1103", "colspan requires ASCII digits representing an explicit positive column count.", offset);
        return span;
    }

}
