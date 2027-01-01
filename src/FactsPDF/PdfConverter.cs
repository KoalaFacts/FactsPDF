namespace FactsPDF;

// The engine entry point behind the public Pdf.Write() builder. Rendering always completes
// in memory before any byte reaches a caller's output, so every output path is atomic up to
// the final copy.
internal static class PdfConverter
{
    internal static PdfWriteResult Convert(string html, Stream output,
        PdfOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (!output.CanWrite) throw new ArgumentException("Output must be writable.", nameof(output));
        using var pdf = Render(html, options, cancellationToken, out var pageCount);
        var data = pdf.WrittenSpan; var length = data.Length;
        for (var offset = 0; offset < length; offset += Math.Min(16_384, length - offset))
        {
            cancellationToken.ThrowIfCancellationRequested();
            output.Write(data.Slice(offset, Math.Min(16_384, length - offset)));
        }
        return new(pageCount, length) { PdfUa = pdf.PdfUa };
    }

    // Returns the complete PDF in a pooled buffer; read it with WrittenSpan/WrittenMemory, then dispose it.
    internal static PdfBuffer Render(string html, PdfOptions? options, CancellationToken cancellationToken, out int pageCount)
    {
        ArgumentNullException.ThrowIfNull(html);
        options ??= new PdfOptions();
        cancellationToken.ThrowIfCancellationRequested();
        Validate(options);
        var metadataCharacters = PdfDocumentMetadata.Validate(options);
        PageFurnitureLayout.Validate(options);
        options = FontRoles.Snapshot(options);
        options = ImageResources.Snapshot(options, cancellationToken);
        options = StylesheetResources.Snapshot(options, cancellationToken);
        if (options.SkipUnsupported) options = options with { Strict = false };
        if (!options.Strict) options = options with { CssWarnings = new CssWarnings(options.MaxCssWarnings) };
        options = options with { QuirksMode = !options.Strict && MissingDocType(html) };
        if ((options.HeaderText?.Length ?? 0) > 1024 || (options.FooterText?.Length ?? 0) > 1024)
            throw new FactsPdfException("FPDF1001", "Each header/footer field is limited to 1024 UTF-16 units.");
        var furnitureCharacters = PageFurnitureLayout.ValidateInput(options);
        if ((long)html.Length + (options.HeaderText?.Length ?? 0) + (options.FooterText?.Length ?? 0) + furnitureCharacters + metadataCharacters > options.MaxInputCharacters)
            throw new FactsPdfException("FPDF1001", "HTML and page text exceed MaxInputCharacters.");

        var document = HtmlDocumentReader.ReadTree(html, options, cancellationToken);
        try { return Render(document, options, cancellationToken, out pageCount); }
        finally { document.Structure?.Release(); }
    }

    // Chrome parses a document without a doctype in quirks mode, whether or not it has an html
    // element: a template saved as a bare fragment is laid out by the quirks line-box rules too.
    // Comments and processing instructions may stand before the doctype. A document written as XML
    // (an XML declaration, or the XHTML namespace on its html element) has no quirks mode.
    private static bool MissingDocType(string html)
    {
        var start = html.AsSpan().TrimStart();
        var xml = false;
        while (true)
        {
            int end;
            if (start.StartsWith("<!--", StringComparison.Ordinal)) end = start.IndexOf("-->", StringComparison.Ordinal) is var at and >= 0 ? at + 3 : -1;
            else if (start.StartsWith("<?", StringComparison.Ordinal))
            {
                xml |= start.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase);
                end = start.IndexOf('>') + 1;
            }
            else break;
            if (end <= 0) return !xml;
            start = start[end..].TrimStart();
        }
        if (start.StartsWith("<!doctype", StringComparison.OrdinalIgnoreCase))
        {
            // Any white space may stand between the keyword and the name.
            var name = start["<!doctype".Length..];
            return name.Length == name.TrimStart().Length || !name.TrimStart().StartsWith("html", StringComparison.OrdinalIgnoreCase);
        }
        if (xml) return false;
        if (!start.StartsWith("<html", StringComparison.OrdinalIgnoreCase)) return true;
        var close = start.IndexOf('>');
        return close < 0 || !start[..close].Contains("http://www.w3.org/1999/xhtml", StringComparison.Ordinal);
    }

    private static PdfBuffer Render(DocumentRoot document, PdfOptions options, CancellationToken cancellationToken, out int pageCount)
    {
        // The page's title element is the PDF Title, as in a browser's print output, unless the
        // caller set one explicitly.
        if (options.Title is null && document.Title is not null) options = options with { Title = document.Title };
        if (document.Structure is { } structure)
        {
            if (structure.FiguresWithoutAlt > 0)
                options.CssWarnings?.Add("FPDF1105", structure.FiguresWithoutAlt == 1
                    ? "An img or svg has no alt text, so its Figure has no description (use alt=\"\" for decoration); the PDF is not PDF/UA."
                    : $"{structure.FiguresWithoutAlt} img or svg elements have no alt text, so their Figures have no description (use alt=\"\" for decoration); the PDF is not PDF/UA.", -1);
        }
        if (document.RootStyle is { RightToLeft: true })
        {
            options = options with { RightToLeft = true };
            if (document.PageRules?.HasMarginBoxes == true)
                throw new FactsPdfException("FPDF1201", "@page margin boxes on a page with a right-to-left root element are not supported; set the direction on the body.");
        }
        // CSS @page sets the page geometry and margin boxes before any layout reads them.
        if (document.PageRules is { } pageRules)
        {
            options = pageRules.Apply(options, document.RootStyle, document.RootBox);
            if (Problem(options) is { } problem)
                throw new FactsPdfException("FPDF1202", "@page produces invalid page options: " + problem.Message);
        }
        // The media queries that read the page area read the one the @page rules leave with the initial
        // font size (CssStylesheets.Collect); em or rem margins on another root font size leave another.
        if (document.MediaPageArea is { } mediaArea && !CssStylesheets.SameArea(mediaArea, (options.ContentWidth, options.ContentHeight)))
            throw new FactsPdfException("FPDF1204",
                "Media queries read a page area other than the one the page prints on (@page margins in em or rem on a non-initial root font size); not supported.");
        if (document.PageRules is { } printPage)
            options = printPage.SnapContentArea(options);
        var authored = options;
        var grown = options = CssPageRules.GrowRemainingHeight(document.PageRules, options);
        // Page furniture is drawn in fixed black text, which Chrome would draw in the dark scheme's CanvasText.
        if (document.Dark && (options.PageFurniture is not null || options.PageNumbers || options.HeaderText is not null
            || options.FooterText is not null || document.PageRules?.HasMarginBoxes == true))
            throw new FactsPdfException("FPDF1206", "A dark color-scheme cannot be combined with page numbers, header or footer text, page furniture or @page margin boxes.");
        var pages = TextLayout.Layout(document, options, cancellationToken);
        // Opacity, transforms and items that overlap are written after the rest of the page, which is not tagged yet:
        // such a document is written untagged, with a warning, rather than with a broken structure tree.
        if (options.Tagged && document.Structure is not null && pages.Exists(page => page.Effects.Count > 0))
        {
            options.CssWarnings?.Add("FPDF1106", "Opacity, a transform, an absolutely positioned box or flex items that overlap are written untagged: Tagged PDF with paint effects is not supported yet.", -1);
            options = options with { Tagged = false };
        }
        // Content that spills past the right edge of the page area is not clipped by a browser: it prints the
        // page scaled down. Chrome lays the document out again on a page as much wider as the overflow (at
        // most 1.5 times), and prints that page at the original size.
        var overflow = TextLayout.OverflowRight(pages);
        // A right-to-left root scales by what spills to the left instead, which is not modelled.
        if (options.RightToLeft && (Overflows() || TextLayout.OverflowLeft(pages) < options.MarginLeft - 0.01))
            throw new FactsPdfException("FPDF1201", "Content wider than the page with a right-to-left root element is not supported; set the direction on the body.");
        if (Overflows())
        {
            // Chrome shrinks against its print area, which is in whole CSS pixels: 698px instead of 697.71px on A4
            // with half-inch margins. The wider area changes both the overflow and the ratio, so measure again.
            var snapped = CssPageRules.SnapRemainingArea(document.PageRules, authored);
            if (snapped != options)
            {
                options = snapped;
                pages = TextLayout.Layout(document, options, cancellationToken);
                overflow = TextLayout.OverflowRight(pages);
            }
        }
        if (Overflows())
        {
            var shrink = Math.Min((overflow - options.MarginLeft) / options.ContentWidth, MaxPrintShrink);
            // Whether Chrome's media queries see the wider layout page is not modelled.
            if (document.UsesPageAreaMedia)
                throw new FactsPdfException("FPDF1204",
                    "Content wider than the page prints scaled down, which media queries on width, height, aspect-ratio or orientation do not support.");
            if (options.HasFurniture)
                throw new FactsPdfException("FPDF1302",
                    "Content wider than the page prints scaled down, which page headers, footers and numbers do not support.");
            options = options with
            {
                PageWidth = options.PageWidth * shrink, PageHeight = options.PageHeight * shrink,
                Margin = options.Margin * shrink, PrintShrink = shrink,
                AreaRounding = (options.AreaRounding.Width * shrink, options.AreaRounding.Height * shrink),
                SideMargins = options.SideMargins is { } sides
                    ? new PageMargins(sides.Top * shrink, sides.Right * shrink, sides.Bottom * shrink, sides.Left * shrink) : null,
            };
            pages = TextLayout.Layout(document, options, cancellationToken);
            overflow = TextLayout.OverflowRight(pages);
            if (shrink == MaxPrintShrink && Overflows())
            {
                // The clip would also cut what @page paints in the margins.
                if (options.PageBackground is not null || options.PageOutlineAuto || document.PageRules?.HasMarginBoxes == true)
                    throw new FactsPdfException("FPDF1302",
                        "Content more than 1.5 times as wide as the page is cut at the page area, which @page backgrounds, outlines and margin boxes do not support.");
                options = options with { CutRight = true };
            }
        }
        bool Overflows() => overflow > options.PageWidth - options.MarginRight + 0.01;

        foreach (var page in options.SnapToPixels ? pages : [])
        {
            LineSnapping.Snap(page.Runs, options.PageHeight, options.PixelOrigin.Top);
            BoxSnapping.Snap(page, options.PageHeight, options.PixelOrigin);
        }
        // The root background is the canvas: Chrome prints it over the page content area, clipping
        // it at the page margins. Opaque white paints nothing visible on paper, so it adds no command.
        // On the dark scheme the canvas is #121212 unless the root paints its own (even white).
        Rgb? paintedCanvas = document.CanvasColor is { IsInvisible: false } own ? own : document.Dark ? new Rgb(18 / 255d, 18 / 255d, 18 / 255d) : null;
        if (paintedCanvas is { } canvas && (document.Dark || canvas != new Rgb(1, 1, 1)))
        {
            var sheet = BoxStyle.Initial with { BackgroundColor = canvas };
            foreach (var page in pages)
                page.InsertBackdrop(new PaintedBox(options.MarginLeft + (options.RightToLeft
                        ? options.ContentWidth - CanvasSpan(options.ContentWidth, options.AreaRounding.Width) : 0), options.MarginTop, CanvasSpan(options.ContentWidth, options.AreaRounding.Width),
                    CanvasSpan(options.ContentHeight, options.AreaRounding.Height), sheet, canvas, int.MinValue));
        }
        if (options.PageBackground is { IsInvisible: false } pageInk)
        {
            // Inserted after the root canvas so it sits behind it: same-order backdrops paint in list order.
            var pageSheet = BoxStyle.Initial with { BackgroundColor = pageInk };
            foreach (var page in pages)
                page.InsertBackdrop(new PaintedBox(0, 0, options.PageWidth, options.PageHeight, pageSheet, pageInk, int.MinValue));
        }
        if (options.PageOutlineAuto)
        {
            var black = new Rgb(0, 0, 0);
            var outlineStyle = BoxStyle.Initial with
            {
                Outline = new BorderEdge(2.25, true, black) { Pattern = BorderPattern.Auto }
            };
            foreach (var page in pages)
                page.InsertBackdrop(new PaintedBox(options.MarginLeft - 0.75, options.MarginTop - 0.75,
                    options.ContentWidth + 1.5, options.ContentHeight + 2.25,
                    outlineStyle, black, int.MinValue + 1));
        }
        long displayCommands = 0;
        foreach (var page in pages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            displayCommands += (long)page.Runs.Count + page.Runs.Sum(run => TextDecorationCommands.Count(run.Style.Decoration))
                + page.Runs.Count(run => run.Style.LinkUri is not null)
                + page.Discs.Count;
            foreach (var image in page.Images) displayCommands += image.CommandCount;
            foreach (var box in page.PaintBoxes) displayCommands += box.CommandCount;
            if (displayCommands > options.MaxDisplayCommands)
                throw new FactsPdfException("FPDF1401", "PDF display command limit exceeded.");
        }
        // Headers, footers and page numbers stand in the margins the caller asked for, whole pixels or not.
        var furniture = options.SideMargins == grown.SideMargins
            ? options with { SideMargins = authored.SideMargins, AreaRounding = authored.AreaRounding } : options;
        if (options.PageFurniture is not null)
            PageFurnitureLayout.Append(pages, furniture, displayCommands, cancellationToken);
        else if (options.PageNumbers || options.HeaderText is not null || options.FooterText is not null)
            PageMarginLayout.Append(pages, furniture, displayCommands, cancellationToken);
        var pdf = pages.Any(p => p.Runs.Any(r => r.Font is not null))
            ? UnicodePdfSerializer.Build(pages, options, cancellationToken)
            : PdfSerializer.Build(pages, options, cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            options.WarningHandler?.Invoke(options.CssWarnings?.Report() ?? new PdfWarnings([], 0));
        }
        catch { pdf.Dispose(); throw; }
        pageCount = pages.Count;
        return pdf;
    }

    // Chrome's limit on shrinking a page to fit overflowing content (measured: 260pt of content wide prints up to 390pt).
    private const double MaxPrintShrink = 1.5;

    // Layout rounds the page area up to whole CSS pixels; Chrome paints the canvas to the nearest one.
    private static double CanvasSpan(double content, double rounding)
        => rounding > 0 ? Math.Round((content - rounding) / 0.75, MidpointRounding.AwayFromZero) * 0.75 : content;

    // ParamName is always the public "options" parameter; the message names the property.
    private static void Validate(PdfOptions options)
    {
        if (Problem(options) is { } problem)
            throw problem.Value is { } value
                ? new ArgumentOutOfRangeException(nameof(options), value, problem.Message)
                : new ArgumentOutOfRangeException(nameof(options), problem.Message);
    }

    // The same invariants hold for the writer's options and for the options CSS @page derives from them.
    private static (object? Value, string Message)? Problem(PdfOptions o)
    {
        if (!double.IsFinite(o.PageWidth) || o.PageWidth is < 72 or > 14_400)
            return (o.PageWidth, "PageWidth must be from 72 to 14400 points.");
        if (!double.IsFinite(o.PageHeight) || o.PageHeight is < 72 or > 14_400)
            return (o.PageHeight, "PageHeight must be from 72 to 14400 points.");
        if (!double.IsFinite(o.Margin) || o.Margin < 0 || 2 * o.Margin >= Math.Min(o.PageWidth, o.PageHeight))
            return (o.Margin, "Margin must be nonnegative and less than half the shorter page side.");
        if (o.SideMargins is { } sides && (
                !double.IsFinite(sides.Top) || !double.IsFinite(sides.Right) || !double.IsFinite(sides.Bottom) || !double.IsFinite(sides.Left)
                || sides.Top < 0 || sides.Right < 0 || sides.Bottom < 0 || sides.Left < 0
                || sides.Top + sides.Bottom >= o.PageHeight || sides.Left + sides.Right >= o.PageWidth))
            return (null, "Each margin must be nonnegative and the margins must leave a page area.");
        if (!double.IsFinite(o.FontSize) || o.FontSize is < 1 or > 144)
            return (o.FontSize, "FontSize must be from 1 to 144 points.");
        if (o.MaxInputCharacters < 1 || o.MaxElements < 1 || o.MaxDepth < 1 || o.MaxPages < 1 || o.MaxOutputBytes < 1 || o.MaxTotalFontBytes < 1 || o.MaxCssSyntaxNodes < 1 || o.MaxCssSyntaxDepth < 1 || o.MaxCssCustomProperties < 1 || o.MaxDisplayCommands < 1 || o.MaxCssWarnings < 1
            || o.MaxImageResources < 1 || o.MaxTotalImageBytes < 1 || o.MaxStylesheetResources < 1)
            return (null, "All resource limits must be positive.");
        return null;
    }
}
