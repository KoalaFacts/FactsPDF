using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// Resets written for every element (*{border-width:0;min-width:0}) print the same page as without them where they
/// change nothing, also on elements that take no other value of the property.
/// </summary>
public sealed class UniversalResetTests
{
    private const string Content = "<p>AB <span>A</span></p><div><svg width='9' height='9'><g><rect width='4' height='4' fill='#123456'/></g></svg></div>"
        + "<ul><li>A</li></ul><hr><table style='width:120pt'><caption>A</caption><colgroup><col style='width:60pt'><col></colgroup>"
        + "<tbody><tr><td>A</td><td><p>B</p></td></tr></tbody></table>";

    private static readonly PdfOptions Page = new() { PageWidth = 200, PageHeight = 400, Margin = 20,
        Fonts = [PdfFont.FromBytes(FontFixture.Create())] };

    private static byte[] Pdf(string css, string content = Content)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(Document(css, content), output, Page);
        return output.ToArray();
    }

    private static string Document(string css, string content) =>
        $"<!doctype html><html><head><style>{css}</style></head><body>{content}</body></html>";

    private static LayoutPage[] Layout(string content) =>
        [.. TextLayout.Layout(HtmlDocumentReader.ReadTree(Document("p,div{margin:0;font-size:10pt;line-height:10pt}", content), Page, default), Page, default)];

    [TestCase("min-width:0")]
    [TestCase("max-width:none")]
    [TestCase("min-height:0;max-height:none")]
    [TestCase("text-indent:0")]
    [TestCase("text-decoration:none")]
    [TestCase("text-transform:none")]
    [TestCase("word-spacing:0;white-space:normal")]
    [TestCase("letter-spacing:0")]
    [TestCase("line-height:normal")]
    [TestCase("font-weight:400")]
    [TestCase("break-inside:auto")]
    [TestCase("--tw-ring-color:red;--tw-shadow:0 0 #0000")]
    [TestCase("color:#000")]
    public void ResetsThatChangeNothingPrintTheSamePage(string css) =>
        Assert.That(Pdf("*{" + css + "}"), Is.EqualTo(Pdf("")));

    // The rule keeps its border, which the reset would remove.
    [TestCase("border-width:0;border-style:solid;border-color:#e5e7eb")]
    [TestCase("border:0")]
    [TestCase("border:none;border-collapse:collapse")]
    public void ResetsOfBordersPrintTheSamePage(string css)
    {
        const string rule = "hr{border:1px solid red}table{border-collapse:collapse}td{padding:1pt}";
        Assert.That(Pdf("*{" + css + "}" + rule), Is.EqualTo(Pdf(rule)));
    }

    [TestCase("html{border:1pt solid red}", "border is not supported on html")]
    [TestCase("td p{border:1pt solid red}", "border is not supported on table cell paragraphs")]
    [TestCase("table{border-collapse:collapse}col{border:1pt solid red}", "border is not supported on the columns")]
    [TestCase("table{border-collapse:collapse}col{border-style:hidden}", "border is not supported on the columns")]
    [TestCase("html{max-width:100pt}", "max-width")]
    [TestCase("body{text-indent:9pt}ul{text-indent:0}", "text-indent")]
    public void ValuesThatWouldShowStillFail(string css, string message)
    {
        var error = Assert.Throws<FactsPdfException>(() => Pdf(css));
        Assert.That(error!.Code, Is.EqualTo("FPDF1201"));
        Assert.That(error.Message, Does.Contain(message));
    }

    [Test]
    public void CustomPropertiesOnSvgContentFailOnlyWhereAPaintReadsOne()
    {
        const string paint = "<svg width='9' height='9'><g><rect width='4' height='4' fill='var(--c)'/></g></svg>";
        Assert.That(Pdf(":root{--c:red}", paint), Is.Not.Empty);
        Assert.That(Assert.Throws<FactsPdfException>(() => Pdf(":root{--c:red}g{--c:blue}", paint))!.Code, Is.EqualTo("FPDF1201"));
    }

    // Chrome: overflow other than visible and clip starts a block formatting context, which keeps the margins inside.
    [TestCase("hidden", 26, 30)]
    [TestCase("auto", 26, 30)]
    [TestCase("clip", 30, 10)]
    [TestCase("visible", 30, 10)]
    public void ScrollContainersKeepTheMarginsOfTheirChildrenInside(string overflow, double top, double height)
    {
        var page = Layout($"<div style='overflow:{overflow};background:red'><p style='margin:10pt 0'>A</p></div><p>B</p>").Single();
        var box = page.PaintBoxes.Single();
        Assert.That(box.Height, Is.EqualTo(height).Within(0.01));
        Assert.That(box.Top, Is.EqualTo(top).Within(0.01));
        Assert.That(page.Runs[0].Baseline - page.Runs[1].Baseline, Is.EqualTo(20).Within(0.01));
    }

    [TestCase("", 20)]
    [TestCase("overflow:visible", 10)]
    public void MarginsDoNotCollapseThroughARuleWithoutABorder(string css, double gap)
    {
        var page = Layout($"<p>A</p><hr style='border:0;margin:10pt 0;{css}'><p>B</p>").Single();
        Assert.That(page.Runs[0].Baseline - page.Runs[1].Baseline, Is.EqualTo(10 + gap).Within(0.01));
    }

    // Only a margin next to the page break is dropped, not one inside the box that moves.
    [TestCase("<p style='margin:10pt 0'>A</p>")]
    [TestCase("<div style='margin:10pt 0'><p>A</p></div>")]
    [TestCase("<svg width='9' height='9' style='display:block;margin:10pt 0'></svg>")]
    public void AScrollContainerThatMovesToTheNextPageKeepsItsInnerMargin(string content)
    {
        var pages = Layout("<div style='height:345pt'>A</div><div style='overflow:hidden;margin-top:5pt;background:red'>" + content + "</div>");
        Assert.That(pages, Has.Length.EqualTo(2));
        var box = pages[1].PaintBoxes.First(b => b.Style.BackgroundColor is not null);
        Assert.That(box.Top, Is.EqualTo(20).Within(0.01));
        Assert.That(box.Height, Is.EqualTo(content.Contains("svg", StringComparison.Ordinal) ? 26.75 : 30).Within(0.01));
    }
}
