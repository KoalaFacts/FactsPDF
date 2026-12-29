using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// The legend of a fieldset, compared with Chrome sample by sample (20 pages): the first legend child lies
/// across the top border. The numbers are Chrome's geometry for a 16px font with 20px lines: the page
/// margin is 15pt, a px is 0.75pt.
/// </summary>
[TestFixture]
public sealed class FieldsetLegendTests
{
    private const string Reset = "<style>html,body{margin:0}body{font-size:16px;line-height:20px}div,p{margin:0}</style>";
    private const string Box = "border:4px solid #c00;padding:10px 20px";
    private static readonly PdfOptions Page = new() { PageWidth = 400, PageHeight = 500, Margin = 15 };

    private static LayoutPage Layout(string html)
        => TextLayout.Layout(HtmlDocumentReader.ReadTree(Reset + html, Page, default), Page, default)[0];

    private static byte[] Pdf(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(Reset + html, output, Page);
        return output.ToArray();
    }

    private static PlacedText Run(LayoutPage page, string text) => page.Runs.First(run => run.Text.Contains(text, StringComparison.Ordinal));

    [Test]
    public void TheBorderBoxStartsAtTheLegendsMiddle()
    {
        var page = Layout($"<fieldset style='{Box}'><legend>Title</legend><div>content</div></fieldset>");
        var box = page.PaintBoxes.OrderBy(painted => painted.Order).First();
        // Side margin 2px. The 20px legend holds the 4px border at its middle: (20 - 4) / 2 = 8px down.
        Assert.That(box.X, Is.EqualTo(15 + 1.5).Within(0.001));
        Assert.That(box.Top, Is.EqualTo(15 + 6).Within(0.001));
        // The content line follows the legend and the top padding: the box ends at 20 + 10 + 20 + 10 + 4 = 64px.
        Assert.That(box.Top + box.Height, Is.EqualTo(15 + 48).Within(0.001));
    }

    [Test]
    public void TheLegendStandsAtTheStartOfTheContentBoxAndTheContentBelowIt()
    {
        var page = Layout($"<fieldset style='{Box}'><legend>Title</legend><div>content</div></fieldset>");
        // 2px margin, 4px border, 20px padding, then the legend's own 2px padding.
        Assert.That(Run(page, "Title").X, Is.EqualTo(15 + 0.75 * 28).Within(0.001));
        Assert.That(Run(page, "content").X, Is.EqualTo(15 + 0.75 * 26).Within(0.001));
        // One line is 15pt: the content's line starts 20px + 10px below the legend's.
        Assert.That(Run(page, "Title").Baseline - Run(page, "content").Baseline, Is.EqualTo(0.75 * 30).Within(0.001));
    }

    [Test]
    public void TheTopBorderIsNotPaintedBehindTheLegend()
    {
        var page = Layout($"<fieldset style='{Box}'><legend>Title</legend><div>content</div></fieldset>");
        var title = Run(page, "Title");
        Assert.That(page.PaintBoxes, Has.Count.EqualTo(3));
        Assert.That(page.PaintBoxes.Count(box => box.Style.BorderTop.Transparent), Is.EqualTo(1));
        Assert.That(page.Clips, Has.Count.EqualTo(2));
        // The cut is the legend's border box: 2px of padding on either side of its text.
        Assert.That(page.Clips[0].X + page.Clips[0].Width, Is.EqualTo(title.X - 1.5).Within(0.001));
        Assert.That(page.Clips[1].X, Is.EqualTo(title.X + title.Width + 1.5).Within(0.001));
    }

    [Test]
    public void AFieldsetWithoutABorderIsNotCut()
    {
        var page = Layout("<fieldset style='border:none;padding:0'><legend>Title</legend><div>content</div></fieldset>");
        Assert.That(page.Clips, Is.Empty);
        Assert.That(Run(page, "Title").Baseline - Run(page, "content").Baseline, Is.EqualTo(15).Within(0.001));
    }

    [Test]
    public void ABorderThickerThanTheLegendHoldsTheLegendAtItsMiddle()
    {
        var page = Layout("<fieldset style='border:30px solid #999;padding:0'><legend>Title</legend><div>content</div></fieldset>");
        var box = page.PaintBoxes.OrderBy(painted => painted.Order).First();
        Assert.That(box.Top, Is.EqualTo(15).Within(0.001));
        // The content follows the 30px border; the legend's line is centred on the border, 5px down.
        Assert.That(Run(page, "Title").Baseline - Run(page, "content").Baseline, Is.EqualTo(0.75 * 25).Within(0.001));
    }

    [Test]
    public void TheLegendsBottomMarginLiesAboveTheContentAndItsTopMarginDoesNothing()
    {
        var plain = Layout($"<fieldset style='{Box}'><legend>Title</legend><div>content</div></fieldset>");
        var spaced = Layout($"<fieldset style='{Box}'><legend style='margin-bottom:20px'>Title</legend><div>content</div></fieldset>");
        Assert.That(Run(plain, "content").Baseline - Run(spaced, "content").Baseline, Is.EqualTo(15).Within(0.001));
        Assert.That(Run(spaced, "Title").Baseline, Is.EqualTo(Run(plain, "Title").Baseline).Within(0.001));
        Assert.That(Pdf($"<fieldset style='{Box}'><legend style='margin-top:30px'>Title</legend><div>content</div></fieldset>"),
            Is.EqualTo(Pdf($"<fieldset style='{Box}'><legend>Title</legend><div>content</div></fieldset>")));
    }

    [Test]
    public void AutoMarginsCentreTheLegendOrPushItToTheEnd()
    {
        // The content box: 370pt less 2 * (2 + 4 + 20)px.
        const double Start = 15 + 0.75 * 26, Width = 370 - 0.75 * 52;
        var centred = Run(Layout($"<fieldset style='{Box}'><legend style='margin-left:auto;margin-right:auto'>Title</legend></fieldset>"), "Title");
        var ended = Run(Layout($"<fieldset style='{Box}'><legend style='margin-left:auto'>Title</legend></fieldset>"), "Title");
        Assert.That(centred.X, Is.EqualTo(Start + (Width - centred.Width - 3) / 2 + 1.5).Within(0.001));
        Assert.That(ended.X, Is.EqualTo(Start + Width - ended.Width - 1.5).Within(0.001));
    }

    [Test]
    public void APhysicalTextAlignPlacesTheLegendAndTheOtherKeywordsLeaveItAtTheStart()
    {
        const double Start = 15 + 0.75 * 26, Width = 370 - 0.75 * 52;
        PlacedText Title(string fieldset, string legend) => Run(Layout(
            $"<fieldset style='{Box};{fieldset}'><legend style='{legend}'>Title</legend><div>content</div></fieldset>"), "Title");
        var start = Title("", "");
        // text-align inherits from the fieldset. The border box (the text and 2px padding on either side)
        // is centred in the content box and then moved by the legend's left margin.
        var centred = Title("text-align:center", "margin-left:30px");
        Assert.That(centred.X, Is.EqualTo(Start + (Width - centred.Width - 3) / 2 + 22.5 + 1.5).Within(0.001));
        var right = Title("", "text-align:right;margin-right:30px");
        Assert.That(right.X, Is.EqualTo(Start + Width - 22.5 - right.Width - 1.5).Within(0.001));
        foreach (var keyword in new[] { "left", "start", "end", "justify", "-webkit-center", "-webkit-right" })
            Assert.That(Title("", $"text-align:{keyword}").X, Is.EqualTo(start.X).Within(0.001), keyword);
        // An auto margin wins over text-align.
        Assert.That(Title("text-align:center", "margin-left:auto").X, Is.EqualTo(Start + Width - start.Width - 1.5).Within(0.001));
    }

    [Test]
    public void AsAFlexItemTheFieldsetGrowsLikeAnyOtherItem()
    {
        var page = Layout("<div style='display:flex'><fieldset style='flex:1;margin:0;border:4px solid #c00;padding:10px 20px'>"
            + "<legend>Title</legend><div>content</div></fieldset><div style='flex:1'>side</div></div>");
        // Both items grow from a base of nothing, the fieldset's being its 48px of padding and border:
        // (370 - 36) / 2 + 36.
        Assert.That(page.PaintBoxes.OrderBy(painted => painted.Order).First().Width, Is.EqualTo(203).Within(0.001));
        Assert.That(Run(page, "side").X, Is.EqualTo(15 + 203).Within(0.001));
    }

    [Test]
    public void TheFirstLegendIsDrawnFirstAndASecondOneIsContent()
    {
        var page = Layout($"<fieldset style='{Box}'><div>before</div><legend>Title</legend><legend>Second</legend></fieldset>");
        Assert.That(Run(page, "Title").Baseline, Is.GreaterThan(Run(page, "before").Baseline));
        Assert.That(Run(page, "before").Baseline, Is.GreaterThan(Run(page, "Second").Baseline));
        Assert.That(page.Clips, Has.Count.EqualTo(2));
    }

    [Test]
    public void AListItemWithTextBeforeTheFieldsetKeepsItsMarker()
        => Assert.That(Layout("<ol><li>text<fieldset><legend>Title</legend><div>content</div></fieldset></li></ol>").Runs
            .Any(run => run.Text.Contains("1.", StringComparison.Ordinal)), Is.True);

    [Test]
    public void AFieldsetWithALegendThatDoesNotFitTheRestOfThePageIsRefused()
        => Assert.That(Assert.Throws<FactsPdfException>(() => Pdf("<div style='height:440pt'>filler</div>"
            + "<fieldset><legend>Title</legend><div>one</div><div>two</div><div>three</div></fieldset>"))!.Code, Is.EqualTo("FPDF1302"));

    [Test]
    public void ALegendOutsideAFieldsetIsABlock()
        => Assert.That(Layout("<div><legend>Title</legend><div>content</div></div>").Clips, Is.Empty);

    [TestCase("<fieldset style='width:200px'><legend>L</legend></fieldset>")]
    [TestCase("<fieldset style='border-top:2px dashed #060'><legend>L</legend></fieldset>")]
    [TestCase("<fieldset style='overflow:hidden'><legend>L</legend></fieldset>")]
    [TestCase("<fieldset><legend style='float:left'>L</legend></fieldset>")]
    [TestCase("<table><tr><td><fieldset><legend>L</legend></fieldset></td></tr></table>")]
    [TestCase("<ul><li><fieldset><legend>L</legend></fieldset></li></ul>")]
    [TestCase("<ul><li><div style='display:flex'><div>text</div></div></li></ul>")]
    public void WhatChromeLaysOutAnotherWayIsRefused(string html)
        => Assert.That(Assert.Throws<FactsPdfException>(() => Pdf(html))!.Code, Is.EqualTo("FPDF1201"));
}
