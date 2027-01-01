using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>What overflows a cell of a border-collapse table: blocks paint below the grid lines, flex items above them.</summary>
[TestFixture]
public sealed class CollapsedPaintOrderTests
{
    private const string Style = "<style>table{border-collapse:collapse}td{border:6pt solid green;padding:0;width:40pt;height:20pt}"
        + ".o{width:60pt;height:12pt;background:red}</style>";

    private static LayoutPage Page(string cell)
        => TableLayoutTests.Layout($"{Style}<table><tr><td>{cell}</td><td></td></tr><tr><td></td><td></td></tr></table>").Single();

    private static (int Content, int FirstLine, int LastLine) Orders(string cell)
    {
        var boxes = Page(cell).PaintBoxes;
        var lines = boxes.Where(box => box.IsGridLine).Select(box => box.Order).ToArray();
        return (boxes.Single(box => Math.Abs(box.Width - 60) < 0.01).Order, lines.Min(), lines.Max());
    }

    [TestCase("<div class=o></div>")]
    [TestCase("<div><div class=o></div></div>")]
    public void ABlockPaintsBelowTheLines(string cell)
    {
        var (content, firstLine, _) = Orders(cell);
        Assert.That(content, Is.LessThan(firstLine));
    }

    [Test]
    public void AFlexItemPaintsAboveTheLines()
    {
        var (content, _, lastLine) = Orders("<div style='display:flex'><div class=o style='flex:none'></div></div>");
        Assert.That(content, Is.GreaterThan(lastLine));
    }

    [Test]
    public void APositionedBlockPaintsAboveTheLinesOfItsRow()
    {
        var (content, firstLine, _) = Orders("<div class=o style='position:relative'></div>");
        Assert.That(content, Is.GreaterThan(firstLine));
    }

    [Test]
    public void TheOrderNumbersStayUnique()
        => Assert.That(Page("<div class=o></div>").PaintBoxes.Select(box => box.Order), Is.Unique);

    [TestCase("style='text-align:center'", 0)]
    [TestCase("align=center", 0.5)]
    [TestCase("align=right", 1)]
    public void OnlyTheAlignAttributeMovesABlockImage(string attribute, double share)
    {
        const string Gif = "data:image/gif;base64,R0lGODlhAQABAPAAAP8AAAAAACH5BAAAAAAALAAAAAABAAEAAAICRAEAOw==";
        // On the row, which the cell inherits from.
        LayoutPage Row(string on) => TableLayoutTests.Layout(
            $"<table><tr {on}><td style='padding:0;width:100pt'><img style='display:block;width:20pt;height:10pt' src='{Gif}'></td></tr></table>").Single();
        Assert.That(Row(attribute).Images.Single().X - Row("").Images.Single().X, Is.EqualTo(80 * share).Within(0.01));
    }
}
