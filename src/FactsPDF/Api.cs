namespace FactsPDF;

// Engine options. Internal: the public API is the immutable Pdf.Write() builder, which produces these.
internal sealed record PdfOptions
{
    /// <summary>Page width in points, from 72 to 14,400. The default is A4 width (595.28pt).</summary>
    public double PageWidth { get; init; } = 595.28;
    /// <summary>Page height in points, from 72 to 14,400. The default is A4 height (841.89pt).</summary>
    public double PageHeight { get; init; } = 841.89;
    /// <summary>Margin on all four sides in points. Must be nonnegative and less than half the shorter page side. The default is 36pt.</summary>
    public double Margin { get; init; } = 36;
    /// <summary>Per-side margins from a CSS <c>@page</c> rule whose sides differ; null uses <see cref="Margin"/> on every side.</summary>
    internal PageMargins? SideMargins { get; init; }
    /// <summary>Background colour from a base @page rule; null leaves the canvas to the root element.</summary>
    internal Rgb? PageBackground { get; init; }
    /// <summary>Whether @page outline-style:auto paints Chrome's rounded two-tone focus ring around the page area.</summary>
    internal bool PageOutlineAuto { get; init; }
    /// <summary>
    /// How much larger the layout page is than the printed one: content wider than the page is laid
    /// out at a wider page and printed scaled down by this factor, as Chrome does (see PdfConverter).
    /// </summary>
    internal double PrintShrink { get; init; } = 1;
    internal bool HasFurniture => PageFurniture is not null || PageNumbers || HeaderText is not null || FooterText is not null;
    /// <summary>Whether content still passes the right edge of the widest layout page, where Chrome cuts it.</summary>
    internal bool CutRight { get; init; }
    /// <summary>
    /// Where the whole CSS pixels that paint snaps to are counted from: the paper's corner, or the page area's
    /// when the page is shrunk, which leaves its margins at a fraction of the larger layout page.
    /// </summary>
    internal (double X, double Top) PixelOrigin => PrintShrink != 1 ? (MarginLeft, MarginTop) : (RightToLeft ? MarginLeft : 0, 0);
    /// <summary>The root element is right-to-left: the page area is measured from its right edge (see CssPageRules.SnapContentArea).</summary>
    internal bool RightToLeft { get; init; }
    /// <summary>Whether what a page paints moves to whole CSS pixels as in Chrome (LineSnapping, BoxSnapping). Tests that
    /// check paint geometry in points turn it off to see layout positions.</summary>
    internal bool SnapToPixels { get; init; } = true;
    /// <summary>The writer set the paper size or orientation explicitly (<see cref="PdfPageSetup"/>), so a CSS <c>@page</c> size must agree.</summary>
    internal bool PageSizeExplicit { get; init; }
    /// <summary>The writer set the margin explicitly (<see cref="PdfPageSetup.Margin"/>), so CSS <c>@page</c> margins must agree.</summary>
    internal bool MarginExplicit { get; init; }
    internal double MarginTop => SideMargins?.Top ?? Margin;
    internal double MarginRight => SideMargins?.Right ?? Margin;
    internal double MarginBottom => SideMargins?.Bottom ?? Margin;
    internal double MarginLeft => SideMargins?.Left ?? Margin;
    // Uniform margins keep the original single-subtraction expressions, so their output bytes are unchanged.
    internal double ContentWidth => SideMargins is { } sides ? PageWidth - sides.Left - sides.Right : PageWidth - 2 * Margin;
    internal double ContentHeight => SideMargins is { } sides ? PageHeight - sides.Top - sides.Bottom : PageHeight - 2 * Margin;
    /// <summary>
    /// How far the layout area reaches past the area Chrome prints in: layout rounds the page area up to whole
    /// CSS pixels, and paint is cut at the unrounded one (see CssPageRules.SnapContentArea).
    /// </summary>
    internal (double Width, double Height) AreaRounding { get; init; }
    /// <summary>How far the page area starts past the authored left and top margins, which CSS margin boxes are placed by (see CssPageRules.SnapContentArea).</summary>
    internal (double Left, double Top) AreaShift { get; init; }
    /// <summary>The left edge that centres <paramref name="width"/> on the page area, as CSS centre margin boxes are.</summary>
    internal double CenterX(double width) => SideMargins is { } sides ? sides.Left + (ContentWidth - width) / 2 : (PageWidth - width) / 2;
    /// <summary>Write Tagged PDF: a structure tree, marked content and the document language and title (default). Off reproduces the untagged output.</summary>
    public bool Tagged { get; init; } = true;
    /// <summary>Optional PDF Info document title; null omits the field.</summary>
    public string? Title { get; init; }
    /// <summary>Optional PDF Info author (visible to PDF recipients).</summary>
    public string? Author { get; init; }
    /// <summary>Optional PDF Info subject.</summary>
    public string? Subject { get; init; }
    /// <summary>Optional PDF Info keywords.</summary>
    public string? Keywords { get; init; }
    /// <summary>Root font size in points, from 1 to 144. The default is 12pt.</summary>
    public double FontSize { get; init; } = 12;
    /// <summary>Opt in to centered decimal page numbers in the existing bottom margin, using normal 10pt text.</summary>
    public bool PageNumbers { get; init; }
    /// <summary>Optional six-region styled page furniture; mutually exclusive with legacy margin text.</summary>
    public PdfPageFurniture? PageFurniture { get; init; }
    /// <summary>Optional literal single-line header, normal 10pt text in the existing top margin; at most 1024 UTF-16 units.</summary>
    public string? HeaderText { get; init; }
    /// <summary>Optional literal single-line footer; PageNumbers appends " | N". At most 1024 UTF-16 units.</summary>
    public string? FooterText { get; init; }
    /// <summary>Maximum UTF-16 units of HTML plus header, footer, furniture and metadata text (FPDF1001).</summary>
    public int MaxInputCharacters { get; init; } = 1_000_000;
    /// <summary>Maximum number of HTML elements (FPDF1002).</summary>
    public int MaxElements { get; init; } = 50_000;
    /// <summary>Maximum element nesting depth (FPDF1003).</summary>
    public int MaxDepth { get; init; } = 128;
    /// <summary>Maximum number of output pages.</summary>
    public int MaxPages { get; init; } = 1_000;
    /// <summary>Maximum size of the generated PDF in bytes (FPDF1401).</summary>
    public int MaxOutputBytes { get; init; } = 16_777_216;
    /// <summary>Ordered explicit font fallback chain. Empty retains ASCII/Courier.</summary>
    public IReadOnlyList<PdfFont> Fonts { get; init; } = Array.Empty<PdfFont>();
    /// <summary>Ordered explicit fallback for bold text (font-weight above 500). Empty: bold is synthesized from the regular chain, as Chrome fakes it.</summary>
    public IReadOnlyList<PdfFont> BoldFonts { get; init; } = Array.Empty<PdfFont>();
    /// <summary>Ordered explicit fallback for italic and oblique text. Empty: italic is synthesized from the regular chain, as Chrome fakes it.</summary>
    public IReadOnlyList<PdfFont> ItalicFonts { get; init; } = Array.Empty<PdfFont>();
    /// <summary>Ordered explicit fallback for text that is both bold and italic.</summary>
    public IReadOnlyList<PdfFont> BoldItalicFonts { get; init; } = Array.Empty<PdfFont>();
    /// <summary>Caller-registered font faces CSS font-family selects by family name (CSS Fonts 4 font matching).</summary>
    internal IReadOnlyList<RegisteredFontFace> FontFaces { get; init; } = Array.Empty<RegisteredFontFace>();
    /// <summary>Generic family keywords (serif, sans-serif, monospace, ...) mapped to registered family names (ASCII lower case).</summary>
    internal IReadOnlyDictionary<string, string> GenericFamilies { get; init; } = FontResourceDefaults.NoGenerics;
    /// <summary>Fonts an <c>@font-face</c> src url() names, by the exact URL text; nothing is fetched.</summary>
    internal IReadOnlyDictionary<string, PdfFont> FontResources { get; init; } = FontResourceDefaults.Empty;
    /// <summary>The synthesized default chains of this conversion (Chrome's fake bold/italic of a supplied chain), by role and font-synthesis; set by the converter, null computes them each time.</summary>
    internal Dictionary<(FontRoleKind Kind, byte Synthesis), IReadOnlyList<PdfFont>>? SyntheticChains { get; init; }
    /// <summary>The registered default generic serif family when it shares the regular chain's lead font and adds non-normal stretch faces; set by the converter.</summary>
    internal FontFamilyList? DefaultFamily { get; init; }
    /// <summary>Maximum combined size in bytes of all distinct supplied fonts (FPDF1503).</summary>
    public int MaxTotalFontBytes { get; init; } = 67_108_864;
    /// <summary>Explicit ordinal resource names used by standalone and image-only table-cell img elements; no implicit file or network resolution.</summary>
    public IReadOnlyDictionary<string, PdfImage> Images { get; init; } = ImageResources.Empty;
    /// <summary>Maximum number of entries in <see cref="Images"/>.</summary>
    public int MaxImageResources { get; init; } = 16;
    /// <summary>Maximum combined encoded size in bytes of all supplied images.</summary>
    public int MaxTotalImageBytes { get; init; } = 33_554_432;
    /// <summary>Caller-supplied stylesheets by the exact href that <c>link rel="stylesheet"</c> and <c>@import</c> name; nothing is downloaded.</summary>
    public IReadOnlyDictionary<string, string> Stylesheets { get; init; } = StylesheetResources.Empty;
    /// <summary>Maximum number of entries in <see cref="Stylesheets"/>.</summary>
    public int MaxStylesheetResources { get; init; } = 16;
    /// <summary>Opt in to glyph subsetting where the supplied font permits it; otherwise embed fully.</summary>
    public bool SubsetFonts { get; init; }
    /// <summary>The platform whose Chrome line heights and baselines follow. Never read from the machine, so a document prints the same everywhere.</summary>
    public ChromePlatform ChromePlatform { get; init; } = ChromePlatform.Linux;
    /// <summary>Maximum UTF-16 units of CSS across embedded style elements and style attributes.</summary>
    public int MaxCssCharacters { get; init; } = 262_144;
    /// <summary>Maximum number of CSS selectors.</summary>
    public int MaxCssSelectors { get; init; } = 4_096;
    /// <summary>Maximum number of CSS declarations.</summary>
    public int MaxCssDeclarations { get; init; } = 32_768;
    /// <summary>Work budget for matching selectors against elements, cascading values and substituting var().</summary>
    public int MaxCssMatchOperations { get; init; } = 5_000_000;
    /// <summary>Maximum number of CSS syntax nodes (tokens, blocks and components) parsed, and held by any value after var() substitution.</summary>
    public int MaxCssSyntaxNodes { get; init; } = 131_072;
    /// <summary>Maximum nesting depth of CSS blocks and functions, and of chained var() references.</summary>
    public int MaxCssSyntaxDepth { get; init; } = 64;
    /// <summary>Maximum number of distinct custom property names (<c>--name</c>) across embedded and inline CSS.</summary>
    public int MaxCssCustomProperties { get; init; } = 4_096;
    /// <summary>Upper bound of text and primitive box paint operations, all pages.</summary>
    public int MaxDisplayCommands { get; init; } = 200_000;
    /// <summary>Strict (default): every CSS the renderer rejects fails. Non-strict: CSS that is invalid per the specifications is dropped as a browser drops it and reported as a warning.</summary>
    public bool Strict { get; init; } = true;
    /// <summary>Off (default): a CSS declaration or HTML attribute the renderer does not implement fails. On: it is left out and
    /// reported as a warning with <see cref="PdfWarning.Skipped"/> set, and the conversion goes on; the PDF may then differ
    /// from a browser's page. Implies non-strict handling of invalid CSS.</summary>
    public bool SkipUnsupported { get; init; }
    // Browser-recovery mode (Strict=false): a full document without an HTML5 doctype prints in
    // Chrome's quirks mode, where a line of inline boxes does not add the block's parent strut.
    internal bool QuirksMode { get; init; }
    /// <summary>Maximum number of warnings a non-strict conversion records; later ones are only counted.</summary>
    public int MaxCssWarnings { get; init; } = 1_000;
    /// <summary>Receives the warnings of each successful conversion.</summary>
    public Action<PdfWarnings>? WarningHandler { get; init; }
    /// <summary>The warning collector of the conversion in progress: set by the converter on its own copy of the options when <see cref="Strict"/> is false.</summary>
    internal CssWarnings? CssWarnings { get; init; }
}

/// <summary>Page margins in points, one per side.</summary>
internal readonly record struct PageMargins(double Top, double Right, double Bottom, double Left);

/// <summary>Outcome of a successful <see cref="PdfWriter"/> write.</summary>
/// <param name="PageCount">Number of pages in the generated PDF.</param>
/// <param name="BytesWritten">Number of bytes written to the output.</param>
public sealed record PdfWriteResult(int PageCount, long BytesWritten)
{
    /// <summary>Whether the PDF identifies itself as PDF/UA-1 (ISO 14289-1): tagged, with every font embedded, a document title and language, and alt text on every figure that is not decorative.</summary>
    public bool PdfUa { get; init; }
}

/// <summary>Input that FactsPDF cannot render exactly, or that exceeds a resource limit.</summary>
/// <remarks>Nothing is written to the output stream when this is thrown. Branch on <see cref="Code"/>,
/// not on the message text, which may change between releases.</remarks>
/// <param name="code">Stable error code, such as <c>FPDF1101</c>.</param>
/// <param name="message">Human-readable explanation.</param>
/// <param name="sourceOffset">Zero-based UTF-16 offset into the HTML, or -1 when not available.</param>
public sealed class FactsPdfException(string code, string message, int sourceOffset = -1)
    : Exception($"{code}: {message}")
{
    /// <summary>Stable error code in the form <c>FPDF####</c>; see the error code table in docs/development.md.</summary>
    public string Code { get; } = code;
    /// <summary>Zero-based UTF-16 offset into the HTML near the cause, or -1 when not available. Inline CSS errors point at their element.</summary>
    public int SourceOffset { get; } = sourceOffset;
}
