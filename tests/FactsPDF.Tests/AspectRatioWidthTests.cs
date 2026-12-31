using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// aspect-ratio on a box with a height and an automatic width: the width comes from the height, as Chrome lays
/// it out (CSS Sizing 4 section 5.1). Each case was compared with Chrome's page.
/// </summary>
[TestFixture]
public sealed class AspectRatioWidthTests
{
    private const string Css = "<style>html,body{margin:0}body{font-size:16px;line-height:20px}div{background:green}</style>";
    private static readonly PdfOptions Page = new() { PageWidth = 400, PageHeight = 500, Margin = 15 };

    private static LayoutPage Layout(string html)
        => TextLayout.Layout(HtmlDocumentReader.ReadTree(Css + html, Page, default), Page, default)[0];

    private static PaintedBox Green(string html) => Layout(html).PaintBoxes.Single(box => box.Width > 0 && box.Height > 0);

    // Heights of 100px are 75pt.
    [TestCase("<div style='height:100px;aspect-ratio:2/1'></div>", 150, 75)]
    [TestCase("<div style='float:left;height:100px;aspect-ratio:2/1'></div>", 150, 75)]
    [TestCase("<section style='position:relative;height:200px'><div style='position:absolute;left:0;right:0;top:0;bottom:0;height:100px;aspect-ratio:1/1'></div></section>", 75, 75)]
    // The ratio is that of the content box, or of the border box with box-sizing:border-box.
    [TestCase("<div style='height:100px;aspect-ratio:2/1;padding:0 10px'></div>", 165, 75)]
    [TestCase("<div style='height:100px;aspect-ratio:2/1;padding:0 10px;box-sizing:border-box'></div>", 150, 75)]
    // max-width still bounds it, and a width of its own or a percentage height leaves the ratio to the height.
    [TestCase("<div style='height:100px;aspect-ratio:2/1;max-width:120px'></div>", 90, 75)]
    [TestCase("<div style='width:100px;height:100px;aspect-ratio:2/1'></div>", 75, 75)]
    [TestCase("<div style='width:100px;aspect-ratio:2/1'></div>", 75, 37.5)]
    public void TheWidthComesFromTheHeight(string html, double width, double height)
    {
        var box = Green(html);
        Assert.That(box.Width, Is.EqualTo(width).Within(0.01));
        Assert.That(box.Height, Is.EqualTo(height).Within(0.01));
    }

    [Test]
    public void AnInlineBlockIsAsWideAsTheRatioMakesIt()
    {
        static double After(string size) => Layout($"<p>x <span style='display:inline-block;height:100px;{size}'></span>y</p>")
            .Runs.First(run => run.Text.Contains('y')).X;
        Assert.That(After("aspect-ratio:2/1"), Is.EqualTo(After("width:200px")).Within(0.01));
        Assert.That(After("aspect-ratio:2/1"), Is.GreaterThan(After("width:100px") + 70));
    }

    [Test]
    public void ARowItemWithAFlexBasisTakesItsWidthFromThat()
    {
        var box = Green("<section style='display:flex;background:none'><div style='height:100px;aspect-ratio:1/2;flex-basis:0'><div style='width:100px;background:none'></div></div></section>");
        Assert.That((box.Width, box.Height), Is.EqualTo((75d, 75d)));
    }

    [TestCase("<section style='display:flex;flex-direction:column'><div style='height:100px;aspect-ratio:2/1;flex-basis:50px'>x</div></section>")]
    [TestCase("<section style='display:flex'><div style='height:100px;aspect-ratio:2/1'>x</div></section>")]
    [TestCase("<section style='display:grid'><div style='height:100px;aspect-ratio:2/1'>x</div></section>")]
    public void OnAFlexOrGridItemItIsRefused(string html)
    {
        using var output = new MemoryStream();
        var error = Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(Css + html, output, Page))!;
        Assert.That(error.Code, Is.EqualTo("FPDF1201"));
        Assert.That(error.Message, Does.Contain("aspect-ratio"));
    }
}
