using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// The outline of an inline element, as Chrome draws it: around the element's own border box on its line,
/// above the text, and without room in the line. What Chrome joins into one contour is refused.
/// </summary>
[TestFixture]
public sealed class InlineOutlineTests
{
    private static LayoutPage Page(string html) => TableLayoutTests.Layout(html).Single();

    private static (double X, double Top, double Width, double Height) Edges(PlacedImage box)
        => (Math.Round(box.X, 2), Math.Round(box.Top, 2), Math.Round(box.Width, 2), Math.Round(box.Height, 2));

    [Test]
    public void TheOutlineSurroundsTheBorderBoxAndTakesNoRoom()
    {
        const string Box = "padding:3pt 6pt;border:3pt solid blue;background:#cde";
        var plain = Page($"<p>A <span style='{Box}'>BA</span> B</p>");
        var outlined = Page($"<p>A <span style='{Box};outline:1.5pt solid red;outline-offset:3pt'>BA</span> B</p>");
        Assert.That(outlined.Runs.Select(run => (run.Text, run.X)), Is.EqualTo(plain.Runs.Select(run => (run.Text, run.X))));
        var (box, outline) = (outlined.Images.Single(image => !image.IsOutline), outlined.Images.Single(image => image.IsOutline));
        Assert.That(Edges(outline), Is.EqualTo(Edges(box)));
        Assert.That(box.Decoration!.Style.Outline.EffectiveWidth, Is.Zero, "The box itself paints no second outline.");
        Assert.That((outline.Decoration!.Style.Outline.EffectiveWidth, outline.Decoration.Style.OutlineOffset), Is.EqualTo((1.5, 3d)));
    }

    [Test]
    public void TheOutlinePaintsAboveTheTextThatFollows()
    {
        using var output = new MemoryStream();
        PdfConverter.Convert("<p>a <span style='outline:3px solid #ff0000'>b</span>c</p>", output, new PdfOptions());
        var content = System.Text.Encoding.Latin1.GetString(output.ToArray());
        Assert.That(content.LastIndexOf("1 0 0 RG", StringComparison.Ordinal), Is.GreaterThan(content.LastIndexOf("Tj", StringComparison.Ordinal)));
    }

    [TestCase("outline:0 solid red")]
    [TestCase("outline:2px none red")]
    public void AnOutlineWithoutInkPaintsNothing(string style)
        => Assert.That(Page($"<p>A <span style='{style}'>B</span></p>").Images.Where(image => image.IsOutline), Is.Empty);

    [TestCase("<p style='width:30pt'>A <span style='outline:1pt solid'>BB AA BB</span></p>", "one line")]
    [TestCase("<p>A <span style='outline:1pt solid'>B <span style='display:inline-block;height:40pt'>A</span></span></p>", "taller image or inline-block")]
    [TestCase("<p>A <span style='outline:1pt solid'></span>B</p>", "empty inline element")]
    [TestCase("<div>A <span style='outline:1pt solid'><div>B</div></span></div>", "holds a block")]
    public void OutlinesChromeDrawsAnotherWayAreRefused(string html, string message)
        => Assert.That(Assert.Throws<FactsPdfException>(() => Page(html))!.Message, Does.Contain(message));
}
