using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// How much text a line holds, to the layout unit (1/64 pixel), as measured in Chrome 159: the text of each style is
/// rounded up to whole units, images and box edges down, and the line may be one unit wider than its box. The fixture
/// font has 600-unit A and B and 300-unit spaces.
/// </summary>
[TestFixture]
public sealed class LineBreakLayoutUnitTests
{
    private static readonly PdfOptions Page = new()
    {
        PageWidth = 300, PageHeight = 400, Margin = 20, FontSize = 10, Fonts = [PdfFont.FromBytes(FontFixture.Create())],
    };

    private static int Lines(string style, string content)
        => TextLayout.Layout(HtmlDocumentReader.ReadTree($"<style>body{{margin:0}}</style><div style='{style}'>{content}</div>", Page, default), Page, default)[0]
            .Runs.Select(run => run.Baseline).Distinct().Count();

    // 27pt of text is 2304 units. At 10.1pt each A alone is 517.12 units, counted as 518, and "A B" 1292.8, counted as
    // 1293: 2847 units, though the glyphs add up to 2844.16. A 2.3px edge is 147.2 units, counted as 147.
    [TestCase("10pt", "AB AB", 2304)]
    [TestCase("10.1pt", "A<u>A</u>A<u>A B</u>", 2847)]
    [TestCase("10pt", "AB <span style='padding-right:2.3px'>AB</span>", 2304 + 147)]
    public void ALineHoldsOneLayoutUnitMoreThanItsBox(string size, string content, int units)
    {
        string Style(double width) => FormattableString.Invariant($"font-size:{size};width:{width / 64}px");
        Assert.That(new[] { Lines(Style(units), content), Lines(Style(units - 1), content), Lines(Style(units - 2), content) },
            Is.EqualTo(new[] { 1, 1, 2 }));
    }

    // A box sized by its text counts the same units, so the text never wraps inside it.
    [TestCase("float:left")]
    [TestCase("width:max-content")]
    [TestCase("display:inline-block")]
    public void ABoxSizedByItsTextHoldsItOnOneLine(string style)
        => Assert.That(Lines("font-size:10.1pt", $"<div style='{style}'>A<u>A</u>A<u>A</u>A<u>A</u>A<u>A</u>A<u>A B</u></div>"), Is.EqualTo(1));
}
