using System.Globalization;
using System.Text;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>Actual PDF dash strokes for report boxes (not parser-only CSS support).</summary>
[TestFixture]
public sealed class ReportPatternedBorderTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 240, Margin = 20 };

    // Neutralise the Chrome user-agent defaults (body margin, paragraph and list spacing) so the
    // exact coordinates below stay measured against the page content box.
    private const string Reset = "<style>html,body{margin:0}p{margin:0 0 8pt}ul,ol{margin:0;padding:0}</style>";

    private static string Neutral(string html)
    {
        if (!html.StartsWith("<html", StringComparison.Ordinal))
        {
            return Reset + html;
        }

        var end = html.IndexOf('>') + 1;
        return html[..end] + Reset + html[end..];
    }

    private static byte[] Pdf(string html, PdfOptions? options = null)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(Neutral(html), output, options ?? Page);
        return output.ToArray();
    }

    private static LayoutPage[] Layout(string html)
        => TextLayout.Layout(HtmlDocumentReader.ReadTree(Neutral(html), Page, default), Page, default).ToArray();

    private static (string X1, string Y1, string X2, string Y2) ClippedLine(string pdf)
    {
        var line = pdf.Split('\n').Single(value => value.Contains(" re W n "));
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var move = Array.IndexOf(parts, "m");
        var draw = Array.IndexOf(parts, "l");
        Assert.That(move, Is.GreaterThan(1), "Missing PDF move-to operator.");
        Assert.That(draw, Is.GreaterThan(move + 2), "Missing PDF line-to operator.");
        return (parts[move - 2], parts[move - 1], parts[draw - 2], parts[draw - 1]);
    }

    private static void FailsAndRetains(string html, string code, PdfOptions? options = null)
    {
        using var output = new MemoryStream();
        output.Write("ORIGINAL"u8);
        var error = Assert.Throws<FactsPdfException>(() =>
            PdfConverter.Convert(Neutral(html), output, options ?? Page));
        Assert.That(error!.Code, Is.EqualTo(code));
        Assert.That(output.ToArray(), Is.EqualTo("ORIGINAL"u8.ToArray()));
        Assert.That(Pdf("<p>Recovery</p>").Length, Is.GreaterThan(100));
    }

    [Test]
    public void DottedShorthandPaintsRealPdfStrokesWithIndependentColour()
    {
        // 2pt snaps to 2px (1.5pt), as Chrome computes border widths.
        var html = "<section style='width:120pt;border:2pt dotted red;background:#e5f1f6;padding:5pt'>INVOICE 22</section>";
        var box = Layout(html)[0].PaintBoxes.Single();
        Assert.That(box.CommandCount, Is.EqualTo(5), "One background and four stroke edges.");
        Assert.That(box.Width, Is.EqualTo(133).Within(0.00001));
        var pdf = Encoding.ASCII.GetString(Pdf(html));
        Assert.That(pdf, Does.Contain("1 0 0 RG"));
        Assert.That(pdf, Does.Contain("1 J [0.001 3] 0 d"));
        Assert.That(pdf.Split(" l S Q\n").Length - 1, Is.EqualTo(4));
        Assert.That(pdf, Does.Contain("INVOICE").Or.Contain("Tm <"));
    }

    [Test]
    public void DashedShorthandPaintsFittedDashesClippedToEachSide()
    {
        var html = "<section style='width:120pt;border:2pt dashed red;background:#e5f1f6;padding:5pt'>INVOICE 22</section>";
        var box = Layout(html)[0].PaintBoxes.Single();
        Assert.That(box.CommandCount, Is.EqualTo(5), "One background and one dash path per side.");
        Assert.That(box.Width, Is.EqualTo(133).Within(0.00001));
        var pdf = Encoding.ASCII.GetString(Pdf(html));
        // Four sides, each its dashes (4.5pt, three widths, below 3px) clipped to its mitred polygon.
        Assert.That(pdf.Split(" l h W n ").Length - 1, Is.EqualTo(4));
        Assert.That(pdf, Does.Contain("1 0 0 rg "));
        Assert.That(pdf, Does.Contain(" 4.5 1.5 re "));
        Assert.That(pdf, Does.Not.Contain("] 0 d"));
    }

    [Test]
    public void DifferentSidesAndCascadeKeepComputedGeometryAndLegacySolidOutput()
    {
        var stylesheet = "<style>section.report{border-style:dashed dotted solid none;" +
            "border-width:1pt 2pt 3pt 4pt;border-color:blue!important}</style>";
        var html = stylesheet + "<section class=report style='width:120pt;" +
            "border-left:5pt dashed red;border-top-style:dotted'>TEXT</section>";
        var box = ((BlockNode)HtmlDocumentReader.ReadTree(Neutral(html), Page, default).Children.Single()).BoxStyle;
        Assert.That(box.BorderTop.Pattern, Is.EqualTo(BorderPattern.Dotted));
        Assert.That(box.BorderRight.Pattern, Is.EqualTo(BorderPattern.Dotted));
        Assert.That(box.BorderBottom.Pattern, Is.EqualTo(BorderPattern.Solid));
        Assert.That(box.BorderLeft.Pattern, Is.EqualTo(BorderPattern.Dashed));
        // 5pt is 6.67px, snapped to 6px (4.5pt).
        Assert.That(box.BorderLeft.EffectiveWidth, Is.EqualTo(4.5));
        Assert.That(box.BorderTop.Color, Is.EqualTo(new Rgb(0, 0, 1)));
        Assert.That(Pdf("<div style='border:2pt solid blue'>TEXT</div>"),
            Is.EqualTo(Pdf("<div style='border-width:2pt;border-style:solid;border-color:blue'>TEXT</div>")),
            "Original solid-filled rectangle bytes must stay exactly identical.");
        var dashed = Layout("<div style='width:100pt;border:2pt dashed blue'>TEXT</div>")[0];
        var solid = Layout("<div style='width:100pt;border:2pt solid blue'>TEXT</div>")[0];
        Assert.That(dashed.Runs.Single().X, Is.EqualTo(solid.Runs.Single().X).Within(0.00001));
        Assert.That(dashed.PaintBoxes.Single().Width, Is.EqualTo(solid.PaintBoxes.Single().Width));
    }

    [Test]
    public void CssWideInheritanceAndImportanceApplyToEachBorderSide()
    {
        const string html = "<style>section{border:2pt dashed blue}" +
            "article{border-style:inherit;border-top-style:dotted!important}</style>" +
            "<section><article>INHERITED</article>" +
            "<article style='border-style:solid'>NOTICE</article></section>";
        var root = (BlockNode)HtmlDocumentReader.ReadTree(Neutral(html), Page, default).Children.Single();
        var inherited = (BlockNode)root.Children[0];
        var overridden = (BlockNode)root.Children[1];
        Assert.That(inherited.BoxStyle.BorderTop.Pattern, Is.EqualTo(BorderPattern.Dotted));
        foreach (var edge in new[] { inherited.BoxStyle.BorderRight,
                                     inherited.BoxStyle.BorderBottom,
                                     inherited.BoxStyle.BorderLeft })
        {
            Assert.That(edge.Pattern, Is.EqualTo(BorderPattern.Dashed),
                "The winning inherit must retain the parent's dashed pattern.");
            Assert.That(edge.EffectiveWidth, Is.EqualTo(2.25).Within(0.00001),
                "The border pattern inherits, but its width remains the medium default.");
        }
        Assert.That(overridden.BoxStyle.BorderTop.Pattern, Is.EqualTo(BorderPattern.Dotted),
            "The important top style still wins over the inline shorthand.");
        Assert.That(overridden.BoxStyle.BorderRight.Pattern, Is.EqualTo(BorderPattern.Solid));
        Assert.That(overridden.BoxStyle.BorderRight.EffectiveWidth,
            Is.EqualTo(2.25).Within(0.00001));
        Assert.That(Encoding.ASCII.GetString(Pdf(html)), Does.Contain("[6.75 6.75] 0 d"),
            "Inherited default-width dashed edges must actually paint in the PDF.");
    }

    [Test]
    public void PaginationKeepsTopAndBottomStrokesOnTheirOwnFragments()
    {
        var paragraphs = string.Concat(Enumerable.Range(1, 48).Select(i => "<p>Facility item " +
            i.ToString("D2", CultureInfo.InvariantCulture) + ": inspected</p>"));
        var html = "<section style='border:2pt dashed #23446b;background:#f0f6fa;padding:5pt'>" +
            paragraphs + "</section>";
        var pages = Layout(html);
        Assert.That(pages.Length, Is.GreaterThan(2));
        var first = pages[0].PaintBoxes.Single();
        var last = pages[^1].PaintBoxes.Single();
        Assert.That(first.IsFirstFragment, Is.True);
        Assert.That(first.IsLastFragment, Is.False);
        Assert.That(last.IsFirstFragment, Is.False);
        Assert.That(last.IsLastFragment, Is.True);
        Assert.That(first.TopBorderHeight, Is.EqualTo(1.5));
        Assert.That(first.BottomBorderHeight, Is.Zero);
        Assert.That(last.TopBorderHeight, Is.Zero);
        Assert.That(last.BottomBorderHeight, Is.EqualTo(1.5));
        var pdf = Encoding.ASCII.GetString(Pdf(html));
        Assert.That(pdf.Split(" l h W n ").Length - 1, Is.GreaterThan(pages.Length * 2));
        Assert.That(pdf, Does.Contain("Tm <"));
    }

    [Test]
    public void StandaloneHrUsesPatternedTopStrokeWithoutChangingFollowingText()
    {
        const string dashed = "<hr style='border-top:3pt dashed red'>";
        const string solid = "<hr style='border-top:3pt solid red'>";
        var first = Layout(dashed + "<p style='margin:0'>After</p>")[0];
        var second = Layout(solid + "<p style='margin:0'>After</p>")[0];
        Assert.That(first.Runs.Single().X, Is.EqualTo(second.Runs.Single().X));
        Assert.That(first.Runs.Single().Baseline, Is.EqualTo(second.Runs.Single().Baseline));
        // 3pt (4px) dashes are two widths (6pt) long.
        Assert.That(Encoding.ASCII.GetString(Pdf(dashed)), Does.Contain(" 6 3 re "));
    }

    // 20pt is 26.67px, snapped to 26px (19.5pt).
    [TestCase(1)]
    [TestCase(20)]
    public void ShortAndSquareDottedSideEdgesAreVisibleAndClippedToTheirMeasuredBox(int length)
    {
        var html = "<div style='border-left:20pt dotted red;padding-bottom:" + length + "pt'></div>";
        var box = Layout(html).Single().PaintBoxes.Single();
        Assert.That(box.Height, Is.EqualTo(length).Within(0.00001));
        Assert.That(box.CommandCount, Is.EqualTo(1));
        var pdf = Encoding.ASCII.GetString(Pdf(html));
        Assert.That(pdf, Does.Contain("1 J [0.001 39] 0 d"));
        Assert.That(pdf, Does.Contain(" re W n "),
            "The short or square line and its caps must be clipped to the measured border slice.");
        Assert.That(pdf, Does.Contain(" l S Q"), "A real noncollapsed stroke must be emitted.");
        var (x1, y1, x2, y2) = ClippedLine(pdf);
        Assert.That(x1, Is.EqualTo(x2), "The side stroke must stay vertical.");
        Assert.That(y1, Is.Not.EqualTo(y2),
            "The serialized stroke must have distinct endpoints even at equal thickness and length.");
    }

    // A dashed side shorter than two dashes and a gap is solid, as Chrome paints it (dashed-lengths: the
    // 5px high side of a 3px dashed box).
    [TestCase("<div style='border-left:20pt dashed red;padding-bottom:20pt'></div>")]
    [TestCase("<div style='width:1pt;border-top:20pt dashed red'></div>")]
    public void AShortDashedSideIsSolid(string html)
    {
        var box = Layout(html).Single().PaintBoxes.Single();
        Assert.That(box.CommandCount, Is.EqualTo(1));
        var pdf = Encoding.ASCII.GetString(Pdf(html));
        Assert.That(pdf, Does.Contain("q 1 0 0 rg "));
        Assert.That(pdf, Does.Contain(" l h f Q"));
        Assert.That(pdf, Does.Not.Contain(" W n "));
    }

    [Test]
    public void ShortHorizontalDottedEdgesUseTheSameClippingContract()
    {
        var html = "<div style='width:1pt;border-top:20pt dotted red'></div>";
        var box = Layout(html).Single().PaintBoxes.Single();
        Assert.That(box.Width, Is.EqualTo(1).Within(0.00001));
        var pdf = Encoding.ASCII.GetString(Pdf(html));
        Assert.That(pdf, Does.Contain("1 J [0.001 39] 0 d"));
        Assert.That(pdf, Does.Contain(" re W n "));
        Assert.That(pdf, Does.Contain(" l S Q"));
        var (x1, y1, x2, y2) = ClippedLine(pdf);
        Assert.That(x1, Is.Not.EqualTo(x2), "Short horizontal strokes must have real length.");
        Assert.That(y1, Is.EqualTo(y2), "The horizontal stroke must stay level.");
    }

    [Test]
    public void NearEqualDottedEdgesRetainDistinctSerializedEndpointsAndMeasuredClipping()
    {
        var vertical = "<div style='border-left:20pt dotted red;padding-bottom:20.0001pt'></div>";
        var verticalBox = Layout(vertical).Single().PaintBoxes.Single();
        Assert.That(verticalBox.Height, Is.EqualTo(20.0001).Within(0.000001));
        var v = ClippedLine(Encoding.ASCII.GetString(Pdf(vertical)));
        Assert.That(v.X1, Is.EqualTo(v.X2));
        Assert.That(v.Y1, Is.Not.EqualTo(v.Y2),
            "Rounding 210 and 209.9999 to three PDF decimals must never erase a border.");

        var horizontal = "<div style='width:20.0001pt;border-top:20pt dotted red'></div>";
        var h = ClippedLine(Encoding.ASCII.GetString(Pdf(horizontal)));
        Assert.That(h.X1, Is.Not.EqualTo(h.X2),
            "A near-equal horizontal edge must not collapse after PDF serialization.");
        Assert.That(h.Y1, Is.EqualTo(h.Y2));
    }

    [TestCase(20)]
    [TestCase(36)]
    public void ASubPixelDashedBorderPaintsOnePixelWideIndependentOfPageMargin(int margin)
    {
        // Chrome computes a border width between 0 and 1px as 1px (width-snap-solid), so 0.001pt paints
        // 0.75pt dashes three widths long.
        const string html = "<div style='border-top:0.001pt dashed red'></div>";
        var pdf = Encoding.ASCII.GetString(Pdf(html, Page with { Margin = margin }));
        Assert.That(pdf, Does.Contain(" 2.25 0.75 re "));
    }

    [Test]
    public void ZeroAndNoneDoNotPaintOrConsumeCommands()
    {
        var html = "<div style='border:2pt none red'>EMPTY</div>";
        Assert.That(Pdf(html), Is.EqualTo(Pdf("<div>EMPTY</div>")));
        var zero = Layout("<div style='border:0 dashed blue'>EMPTY</div>");
        Assert.That(zero[0].PaintBoxes, Is.Empty);
    }

    [Test]
    public void UnsupportedStylesResourcesAndCommandLimitsRetainOriginalOutput()
    {
        // A dotted side next to a banded one, and invalid style terms, still fail.
        FailsAndRetains("<div style='border:3px ridge blue;border-top-style:dotted'>X</div>", "FPDF1201");
        FailsAndRetains("<div style='border:2pt dashed dotted'>X</div>", "FPDF1202");
        FailsAndRetains("<div style='border:2pt dashed red'>X</div>", "FPDF1401",
            Page with { MaxDisplayCommands = 2 });
    }
}
