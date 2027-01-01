namespace FactsPDF;

/// <summary>The SVG images of one conversion: each is drawn once however often it is used, and sized as Chrome sizes it.</summary>
internal sealed class SvgImages(PdfOptions options, CancellationToken cancellation)
{
    private readonly Dictionary<PdfImage, SvgGraphic> drawings = new(ReferenceEqualityComparer.Instance);
    // No page CSS reaches an image, so its colours are read by a stylesheet of an empty document.
    private readonly CssStylesheets sheets = CssStylesheets.Collect("", options, [], cancellation);

    internal SvgGraphic Draw(PdfImage image, string name, ref BoxStyle box, bool inCell, int offset)
    {
        var file = image.Svg!;
        if (!drawings.TryGetValue(image, out var graphic))
        {
            try { graphic = file.Draw(sheets, options, cancellation); }
            catch (FactsPdfException error)
            {
                var shown = DataUriImages.IsDataUri(name) ? "" : $" '{name}'";
                throw new FactsPdfException(error.Code, $"SVG image{shown}: {error.Message[(error.Code.Length + 2)..]}", offset);
            }
            drawings.Add(image, graphic);
        }
        if (file.Size == SvgFileSize.Natural) return graphic;
        if (box.ObjectPlacement.Fit is ObjectFit.None or ObjectFit.ScaleDown || file.Size == SvgFileSize.Sides && box.ObjectPlacement.Fit != ObjectFit.Fill)
            throw new FactsPdfException("FPDF1201", "This object-fit needs an SVG image with a width and a height.", offset);
        // With only a ratio the image fills its containing block's width; without one each missing side takes
        // the default size of 300 by 150 px on its own.
        if (file.Size == SvgFileSize.Sides)
            box = box with { Width = box.Width ?? new CssLength(file.Width * 0.75), Height = box.Height ?? new CssLength(file.Height * 0.75) };
        else if (box.Width is null && box.Height is null && inCell)
            // Chrome lets a cell sized by its content shrink such an image to nothing.
            throw new FactsPdfException("FPDF1103", "An SVG image without a width and a height needs a CSS width or height in a table cell.", offset);
        else if (box.Width is null && box.Height is null) box = box with { Width = new CssLength(100, IsPercent: true), FillsWidth = true };
        return graphic;
    }
}
