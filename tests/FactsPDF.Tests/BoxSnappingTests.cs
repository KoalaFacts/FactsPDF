using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// The whole pixels Chrome paints boxes, images, markers and clips from, checked against Chrome 158's printed
/// vectors for the same markup. Values are CSS pixels from the page's top left.
/// </summary>
[TestFixture]
public sealed class BoxSnappingTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 300, Margin = 0 };

    private static LayoutPage Painted(string html, PdfOptions? options = null)
    {
        var page = TextLayout.Layout(HtmlDocumentReader.ReadTree("<style>body{margin:0}</style>" + html, options ?? Page, default), options ?? Page, default).Single();
        BoxSnapping.Snap(page, Page.PageHeight);
        return page;
    }

    private static (double, double, double, double) Pixels(double x, double top, double width, double height)
        => (Math.Round(x * 4 / 3, 3), Math.Round(top * 4 / 3, 3), Math.Round(width * 4 / 3, 3), Math.Round(height * 4 / 3, 3));

    private static (double, double, double, double)[] Boxes(string html)
        => [.. Painted(html).PaintBoxes.Where(box => box.Style.BackgroundColor is not null).Select(box => Pixels(box.X, box.Top, box.Width, box.Height))];

    [Test]
    public void TouchingBoxesStillTouch()
        => Assert.That(Boxes("<div style='height:10.6px;width:100.4px;background:red'></div><div style='height:10.6px;width:100.6px;background:blue'></div>"),
            Is.EqualTo(new[] { (0d, 0d, 100d, 11d), (0d, 11d, 101d, 10d) }));

    // A hairline paints one pixel however thin it is, down to 4/64px, where Chrome paints nothing.
    [TestCase("0.3px", 1)]
    [TestCase("0.5px", 1)]
    [TestCase("0.05px", 0)]
    public void AHairlineKeepsAPixel(string height, double painted)
        => Assert.That(Boxes($"<div style='height:{height};width:10px;margin-top:3.1px;background:red'></div>").Single().Item4, Is.EqualTo(painted));

    // A page shrunk to fit counts its pixels from the page area, which starts at a fraction of one.
    [Test]
    public void APageShrunkToFitSnapsFromThePageArea()
    {
        using var output = new MemoryStream();
        // 347px of 350pt: the page area starts at 27px, or 36.3112px of the larger page.
        PdfConverter.Convert("<!doctype html><style>@page{size:300pt 400pt;margin:20pt}body{margin:0}div{width:350pt;height:10.6px;background:red}</style><div></div>",
            output, new PdfOptions());
        var text = System.Text.Encoding.Latin1.GetString(output.ToArray());
        var scale = double.Parse(System.Text.RegularExpressions.Regex.Match(text, @"q ([\d.]+) 0 0 ").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        var box = System.Text.RegularExpressions.Regex.Match(text, @"1 0 0 rg ([\d.]+) [\d.]+ [\d.]+ ([\d.]+) re f");
        double Value(int group) => double.Parse(box.Groups[group].Value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.That(Value(1) * scale * 4 / 3, Is.EqualTo(27).Within(0.001));
        Assert.That(Value(2) * 4 / 3, Is.EqualTo(11).Within(0.001));
    }

    [Test]
    public void ABoxOnWholePixelsIsNotCopied()
    {
        var page = TextLayout.Layout(HtmlDocumentReader.ReadTree("<style>body{margin:0}</style><div style='height:10px;background:red'></div>", Page, default), Page, default).Single();
        var before = page.PaintBoxes[0];
        BoxSnapping.Snap(page, Page.PageHeight);
        Assert.That(page.PaintBoxes[0], Is.SameAs(before));
    }

    [Test]
    public void AnOverflowClipIsWholePixels()
    {
        var clip = Painted("<div style='overflow:hidden;margin:2.3px 5.6px;width:50.5px;height:10.7px'><div style='height:40px;background:red'></div></div>").Clips.Single();
        Assert.That(Pixels(clip.X, clip.Top, clip.Width, clip.Height), Is.EqualTo((6d, 2d, 50d, 11d)));
    }

    // The img's edges round; an inline svg keeps its size.
    [Test]
    public void AnImageFillsWholePixelsAndAnInlineSvgKeepsItsSize()
    {
        var options = Page with { Images = new Dictionary<string, PdfImage> { ["logo"] = PdfImage.FromBytes(JpegResourceTests.Bytes("rgb-420")) } };
        const string place = "<div style='padding:0.4px 0 0 1.7px'>";
        const string size = "display:block;width:20.4px;height:20.7px";
        var image = Painted($"{place}<img src='logo' alt='' style='{size}'></div>", options).Images.Single();
        Assert.That(Pixels(image.X, image.Top, image.Width, image.Height), Is.EqualTo((2d, 0d, 20d, 21d)));
        var svg = Painted($"{place}<svg viewBox='0 0 1 1' style='{size}'><rect width='1' height='1'/></svg></div>").Images.Single();
        Assert.That(Pixels(svg.X, svg.Top, svg.Width, svg.Height), Is.EqualTo((2d, 0d, 20.4, 20.7)));
    }

    [Test]
    public void AListMarkerStandsOnWholePixels()
    {
        var disc = Painted("<ul style='margin:1.4px 0;padding-left:40.3px;line-height:16.6px'><li>A</li></ul>").Discs.Single();
        var (left, top, _, _) = Pixels(disc.X - disc.Radius, Page.PageHeight - disc.Y - disc.Radius, 0, 0);
        Assert.That((left % 1, top % 1), Is.EqualTo((0d, 0d)));
    }
}
